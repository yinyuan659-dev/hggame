"""
推广充值奖励 - 核心业务逻辑
文件路径: /root/eternium_server/services/referral_service.py (宿主机)
         /app/services/referral_service.py (容器内)
"""

import logging
from decimal import Decimal, ROUND_DOWN
from datetime import datetime, timezone
from typing import Optional, Dict, Any, List

import asyncpg

logger = logging.getLogger("referral_service")


class ReferralService:
    """推广充值奖励服务"""

    def __init__(self, db_pool: asyncpg.Pool):
        self.db = db_pool

    # ------------------------------------------------------------------
    # 配置相关
    # ------------------------------------------------------------------

    async def get_referral_config(self, anchor_id: int) -> Dict[str, Any]:
        """
        获取某主播的推广奖励配置
        返回: {"anchor_id": int, "referral_reward_rate": Decimal, "enabled": bool}
        """
        row = await self.db.fetchrow(
            "SELECT id, name, referral_reward_rate FROM anchors WHERE id = $1",
            anchor_id,
        )
        if not row:
            return {
                "anchor_id": anchor_id,
                "referral_reward_rate": Decimal("0"),
                "enabled": False,
                "anchor_name": None,
            }
        rate = row["referral_reward_rate"] or Decimal("0")
        return {
            "anchor_id": row["id"],
            "anchor_name": row["name"],
            "referral_reward_rate": rate,
            "enabled": rate > 0,
        }

    async def set_referral_config(
        self, anchor_id: int, rate: Decimal
    ) -> Dict[str, Any]:
        """
        设置某主播的推广奖励比例
        rate: 0 ~ 1 之间的小数，如 0.20 表示 20%
        """
        if rate < 0 or rate > Decimal("1"):
            raise ValueError("推广奖励比例必须在 0 到 1 之间")

        result = await self.db.fetchrow(
            """
            UPDATE anchors
            SET referral_reward_rate = $1
            WHERE id = $2
            RETURNING id, name, referral_reward_rate
            """,
            rate,
            anchor_id,
        )
        if not result:
            raise ValueError(f"主播 ID {anchor_id} 不存在")

        logger.info(
            "设置主播 %d (%s) 推广奖励比例为 %s",
            anchor_id,
            result["name"],
            rate,
        )
        return {
            "anchor_id": result["id"],
            "anchor_name": result["name"],
            "referral_reward_rate": result["referral_reward_rate"],
        }

    # ------------------------------------------------------------------
    # 核心: 充值后处理推广返现
    # ------------------------------------------------------------------

    async def process_referral_reward(
        self,
        referee_player_id: int,
        order_id: str,
        recharge_amount: Decimal,
        anchor_id: int,
    ) -> Optional[Dict[str, Any]]:
        """
        充值成功后调用，处理推广返现逻辑。
        该方法必须幂等（同一 order_id 不会重复发放）。
        返回奖励信息，如果不符合条件返回 None。

        注意：此方法内部捕获所有异常，不会影响支付主流程。
        """
        try:
            return await self._do_process_referral_reward(
                referee_player_id, order_id, recharge_amount, anchor_id
            )
        except Exception:
            logger.exception(
                "处理推广返现异常 (referee=%d, order=%s, amount=%s, anchor=%d)",
                referee_player_id,
                order_id,
                recharge_amount,
                anchor_id,
            )
            return None

    async def _do_process_referral_reward(
        self,
        referee_player_id: int,
        order_id: str,
        recharge_amount: Decimal,
        anchor_id: int,
    ) -> Optional[Dict[str, Any]]:
        """实际的推广返现处理（内部方法）"""

        # 1. 检查该主播是否开启了推广奖励
        config = await self.get_referral_config(anchor_id)
        if not config["enabled"]:
            logger.debug("主播 %d 未开启推广奖励，跳过", anchor_id)
            return None

        reward_rate = config["referral_reward_rate"]

        # 2. 查询充值玩家的邀请人
        referee = await self.db.fetchrow(
            "SELECT id, invited_by FROM players WHERE id = $1",
            referee_player_id,
        )
        if not referee or not referee["invited_by"]:
            logger.debug("玩家 %d 没有邀请人，跳过推广返现", referee_player_id)
            return None

        referrer_id = referee["invited_by"]

        # 3. 确认邀请人存在
        referrer = await self.db.fetchrow(
            "SELECT id FROM players WHERE id = $1",
            referrer_id,
        )
        if not referrer:
            logger.warning("邀请人 %d 不存在，跳过推广返现", referrer_id)
            return None

        # 4. 计算奖励金额（向下取整到分）
        reward_amount = (recharge_amount * reward_rate).quantize(
            Decimal("0.01"), rounding=ROUND_DOWN
        )
        if reward_amount <= 0:
            logger.debug("奖励金额为 0，跳过")
            return None

        # 5. 在事务中插入流水 + 更新余额 + 创建邮件
        async with self.db.acquire() as conn:
            async with conn.transaction():
                # 5a. 插入奖励流水（幂等：order_id 唯一约束）
                try:
                    reward_row = await conn.fetchrow(
                        """
                        INSERT INTO referral_rewards
                            (referrer_id, referee_id, order_id,
                             recharge_amount, reward_rate, reward_amount,
                             anchor_id, status)
                        VALUES ($1, $2, $3, $4, $5, $6, $7, 'completed')
                        RETURNING id
                        """,
                        referrer_id,
                        referee_player_id,
                        order_id,
                        recharge_amount,
                        reward_rate,
                        reward_amount,
                        anchor_id,
                    )
                except asyncpg.UniqueViolationError:
                    logger.info(
                        "订单 %s 已处理过推广返现，跳过", order_id
                    )
                    return None

                reward_id = reward_row["id"]

                # 5b. 更新邀请人余额（upsert）
                await conn.execute(
                    """
                    INSERT INTO referral_balances
                        (player_id, balance, total_earned, referee_count)
                    VALUES ($1, $2, $2, 1)
                    ON CONFLICT (player_id) DO UPDATE SET
                        balance      = referral_balances.balance + $2,
                        total_earned = referral_balances.total_earned + $2,
                        updated_at   = NOW()
                    """,
                    referrer_id,
                    reward_amount,
                )

                # 5c. 更新邀请人数（如果这是该被邀请人的第一次充值）
                first_recharge = await conn.fetchval(
                    """
                    SELECT COUNT(*) FROM referral_rewards
                    WHERE referee_id = $1 AND referrer_id = $2 AND id != $3
                    """,
                    referee_player_id,
                    referrer_id,
                    reward_id,
                )
                # referee_count 只在第一次充值时 +1，后续充值不再增加
                # 上面的 upsert 已经加了 1，如果不是第一次充值需要减回来
                if first_recharge > 0:
                    await conn.execute(
                        """
                        UPDATE referral_balances
                        SET referee_count = referee_count - 1,
                            updated_at = NOW()
                        WHERE player_id = $1
                        """,
                        referrer_id,
                    )

                # 5d. 创建游戏内邮件通知
                gem_amount = int(reward_amount)  # 钻石数量取整数部分
                mail_title = "推广充值奖励"
                mail_body = (
                    f"您邀请的好友进行了充值，"
                    f"您获得了 {gem_amount} 钻石奖励！\n"
                    f"感谢您的推广，继续邀请好友可获得更多奖励。"
                )

                await conn.execute(
                    """
                    INSERT INTO referral_mail_queue
                        (player_id, mail_title, mail_body,
                         gem_amount, reward_id, status)
                    VALUES ($1, $2, $3, $4, $5, 'pending')
                    """,
                    referrer_id,
                    mail_title,
                    mail_body,
                    gem_amount,
                    reward_id,
                )

        logger.info(
            "推广返现成功: 邀请人=%d, 被邀请人=%d, 订单=%s, "
            "充值=%s, 比例=%s, 奖励=%s",
            referrer_id,
            referee_player_id,
            order_id,
            recharge_amount,
            reward_rate,
            reward_amount,
        )

        return {
            "reward_id": reward_id,
            "referrer_id": referrer_id,
            "referee_id": referee_player_id,
            "order_id": order_id,
            "recharge_amount": str(recharge_amount),
            "reward_rate": str(reward_rate),
            "reward_amount": str(reward_amount),
        }

    # ------------------------------------------------------------------
    # 退款撤销
    # ------------------------------------------------------------------

    async def handle_referral_refund(self, order_id: str) -> Optional[Dict[str, Any]]:
        """
        退款时撤销推广奖励。
        同样不影响退款主流程。
        """
        try:
            return await self._do_handle_referral_refund(order_id)
        except Exception:
            logger.exception("撤销推广奖励异常 (order=%s)", order_id)
            return None

    async def _do_handle_referral_refund(
        self, order_id: str
    ) -> Optional[Dict[str, Any]]:
        """实际的退款撤销处理"""

        # 查找该订单的奖励记录
        reward = await self.db.fetchrow(
            """
            SELECT id, referrer_id, reward_amount, status
            FROM referral_rewards
            WHERE order_id = $1
            """,
            order_id,
        )

        if not reward:
            logger.debug("订单 %s 无推广奖励记录，跳过撤销", order_id)
            return None

        if reward["status"] == "refunded":
            logger.info("订单 %s 推广奖励已撤销过，跳过", order_id)
            return None

        async with self.db.acquire() as conn:
            async with conn.transaction():
                # 标记为已退款
                await conn.execute(
                    """
                    UPDATE referral_rewards
                    SET status = 'refunded', updated_at = NOW()
                    WHERE id = $1
                    """,
                    reward["id"],
                )

                # 扣减余额（不允许为负数）
                await conn.execute(
                    """
                    UPDATE referral_balances
                    SET balance = GREATEST(0, balance - $1),
                        updated_at = NOW()
                    WHERE player_id = $2
                    """,
                    reward["reward_amount"],
                    reward["referrer_id"],
                )

                # 发通知邮件
                await conn.execute(
                    """
                    INSERT INTO referral_mail_queue
                        (player_id, mail_title, mail_body,
                         gem_amount, reward_id, status)
                    VALUES ($1, '推广奖励退还通知',
                            '由于关联订单退款，之前发放的推广奖励已被收回。',
                            0, $2, 'pending')
                    """,
                    reward["referrer_id"],
                    reward["id"],
                )

        logger.info(
            "撤销推广奖励: reward_id=%d, referrer=%d, amount=%s",
            reward["id"],
            reward["referrer_id"],
            reward["reward_amount"],
        )

        return {
            "reward_id": reward["id"],
            "referrer_id": reward["referrer_id"],
            "refunded_amount": str(reward["reward_amount"]),
        }

    # ------------------------------------------------------------------
    # 邮件队列处理（定时任务调用）
    # ------------------------------------------------------------------

    async def send_pending_referral_mails(self, batch_size: int = 50) -> int:
        """
        处理待发送的推广奖励邮件队列。
        由定时任务定期调用。
        返回本次处理的邮件数量。

        注意：游戏内邮件通过 gamemail API 或直接插入游戏邮件表实现。
        这里需要根据实际的游戏邮件接口适配。
        """
        sent_count = 0

        # 获取待发送邮件（加锁防止并发处理）
        rows = await self.db.fetch(
            """
            SELECT id, player_id, mail_title, mail_body, gem_amount, retry_count
            FROM referral_mail_queue
            WHERE status = 'pending' AND retry_count < 3
            ORDER BY created_at ASC
            LIMIT $1
            FOR UPDATE SKIP LOCKED
            """,
            batch_size,
        )

        for row in rows:
            try:
                # 调用游戏内邮件发送接口
                success = await self._send_game_mail(
                    player_id=row["player_id"],
                    title=row["mail_title"],
                    body=row["mail_body"],
                    gem_amount=row["gem_amount"],
                )

                if success:
                    await self.db.execute(
                        """
                        UPDATE referral_mail_queue
                        SET status = 'sent', sent_at = NOW()
                        WHERE id = $1
                        """,
                        row["id"],
                    )
                    sent_count += 1
                else:
                    await self.db.execute(
                        """
                        UPDATE referral_mail_queue
                        SET retry_count = retry_count + 1,
                            error_message = '发送失败'
                        WHERE id = $1
                        """,
                        row["id"],
                    )

            except Exception as e:
                logger.exception(
                    "发送推广邮件失败 (mail_id=%d, player=%d)",
                    row["id"],
                    row["player_id"],
                )
                await self.db.execute(
                    """
                    UPDATE referral_mail_queue
                    SET retry_count = retry_count + 1,
                        error_message = $1
                    WHERE id = $2
                    """,
                    str(e)[:500],
                    row["id"],
                )

        # 将重试超限的标记为失败
        await self.db.execute(
            """
            UPDATE referral_mail_queue
            SET status = 'failed'
            WHERE status = 'pending' AND retry_count >= 3
            """
        )

        if sent_count > 0:
            logger.info("本批次发送推广邮件 %d 封", sent_count)

        return sent_count

    async def _send_game_mail(
        self,
        player_id: int,
        title: str,
        body: str,
        gem_amount: int,
    ) -> bool:
        """
        发送游戏内邮件。

        实现方式：直接插入游戏邮件表。
        根据 Eternium 的邮件系统，邮件存储在 player_mails 表中，
        玩家登录时会拉取未读邮件。

        如果有钻石奖励（gem_amount > 0），需要同时更新玩家钻石余额。
        """
        async with self.db.acquire() as conn:
            async with conn.transaction():
                # 插入游戏内邮件
                await conn.execute(
                    """
                    INSERT INTO player_mails
                        (player_id, sender, title, body, gem_reward,
                         is_read, created_at)
                    VALUES ($1, 'system', $2, $3, $4, FALSE, NOW())
                    """,
                    player_id,
                    title,
                    body,
                    gem_amount,
                )

                # 如果有钻石奖励，更新玩家钻石
                if gem_amount > 0:
                    await conn.execute(
                        """
                        UPDATE players
                        SET gems = COALESCE(gems, 0) + $1
                        WHERE id = $2
                        """,
                        gem_amount,
                        player_id,
                    )

        return True

    # ------------------------------------------------------------------
    # 查询方法
    # ------------------------------------------------------------------

    async def get_player_rewards(
        self, player_id: int, page: int = 1, page_size: int = 20
    ) -> Dict[str, Any]:
        """获取玩家的推广奖励流水"""
        offset = (page - 1) * page_size

        total = await self.db.fetchval(
            """
            SELECT COUNT(*) FROM referral_rewards
            WHERE referrer_id = $1 AND status != 'refunded'
            """,
            player_id,
        )

        rows = await self.db.fetch(
            """
            SELECT rr.id, rr.referee_id, rr.order_id,
                   rr.recharge_amount, rr.reward_rate, rr.reward_amount,
                   rr.status, rr.created_at,
                   p.name as referee_name
            FROM referral_rewards rr
            LEFT JOIN players p ON p.id = rr.referee_id
            WHERE rr.referrer_id = $1 AND rr.status != 'refunded'
            ORDER BY rr.created_at DESC
            LIMIT $2 OFFSET $3
            """,
            player_id,
            page_size,
            offset,
        )

        return {
            "total": total,
            "page": page,
            "page_size": page_size,
            "items": [
                {
                    "id": r["id"],
                    "referee_id": r["referee_id"],
                    "referee_name": r["referee_name"] or f"玩家{r['referee_id']}",
                    "recharge_amount": str(r["recharge_amount"]),
                    "reward_rate": str(r["reward_rate"]),
                    "reward_amount": str(r["reward_amount"]),
                    "status": r["status"],
                    "created_at": r["created_at"].isoformat(),
                }
                for r in rows
            ],
        }

    async def get_player_balance(self, player_id: int) -> Dict[str, Any]:
        """获取玩家的推广余额信息"""
        row = await self.db.fetchrow(
            """
            SELECT balance, total_earned, total_withdrawn, referee_count
            FROM referral_balances
            WHERE player_id = $1
            """,
            player_id,
        )

        if not row:
            return {
                "balance": "0.00",
                "total_earned": "0.00",
                "total_withdrawn": "0.00",
                "referee_count": 0,
            }

        return {
            "balance": str(row["balance"]),
            "total_earned": str(row["total_earned"]),
            "total_withdrawn": str(row["total_withdrawn"]),
            "referee_count": row["referee_count"],
        }

    async def get_player_referees(
        self, player_id: int, page: int = 1, page_size: int = 20
    ) -> Dict[str, Any]:
        """获取玩家邀请的人列表"""
        offset = (page - 1) * page_size

        total = await self.db.fetchval(
            """
            SELECT COUNT(DISTINCT referee_id) FROM referral_rewards
            WHERE referrer_id = $1
            """,
            player_id,
        )

        rows = await self.db.fetch(
            """
            SELECT
                rr.referee_id,
                p.name as referee_name,
                MIN(rr.created_at) as first_recharge_at,
                SUM(CASE WHEN rr.status = 'completed'
                    THEN rr.reward_amount ELSE 0 END) as total_reward,
                COUNT(*) as recharge_count
            FROM referral_rewards rr
            LEFT JOIN players p ON p.id = rr.referee_id
            WHERE rr.referrer_id = $1
            GROUP BY rr.referee_id, p.name
            ORDER BY MIN(rr.created_at) DESC
            LIMIT $2 OFFSET $3
            """,
            player_id,
            page_size,
            offset,
        )

        return {
            "total": total,
            "page": page,
            "page_size": page_size,
            "items": [
                {
                    "referee_id": r["referee_id"],
                    "referee_name": r["referee_name"] or f"玩家{r['referee_id']}",
                    "first_recharge_at": r["first_recharge_at"].isoformat(),
                    "total_reward": str(r["total_reward"]),
                    "recharge_count": r["recharge_count"],
                }
                for r in rows
            ],
        }

    async def get_admin_stats(
        self, anchor_id: Optional[int] = None
    ) -> Dict[str, Any]:
        """获取推广统计（管理后台）"""
        where_clause = ""
        params: list = []

        if anchor_id is not None:
            where_clause = "WHERE rr.anchor_id = $1"
            params.append(anchor_id)

        stats = await self.db.fetchrow(
            f"""
            SELECT
                COALESCE(COUNT(*), 0) as total_rewards,
                COALESCE(SUM(CASE WHEN rr.status = 'completed'
                    THEN rr.reward_amount ELSE 0 END), 0) as total_reward_amount,
                COALESCE(SUM(rr.recharge_amount), 0) as total_recharge_amount,
                COALESCE(COUNT(DISTINCT rr.referrer_id), 0) as total_referrers,
                COALESCE(COUNT(DISTINCT rr.referee_id), 0) as total_referees
            FROM referral_rewards rr
            {where_clause}
            """,
            *params,
        )

        # 今日统计
        today_where = "WHERE rr.created_at >= CURRENT_DATE"
        today_params: list = []
        if anchor_id is not None:
            today_where += " AND rr.anchor_id = $1"
            today_params.append(anchor_id)

        today_stats = await self.db.fetchrow(
            f"""
            SELECT
                COALESCE(COUNT(*), 0) as today_rewards,
                COALESCE(SUM(CASE WHEN rr.status = 'completed'
                    THEN rr.reward_amount ELSE 0 END), 0) as today_reward_amount,
                COALESCE(SUM(rr.recharge_amount), 0) as today_recharge_amount
            FROM referral_rewards rr
            {today_where}
            """,
            *today_params,
        )

        return {
            "total_rewards": stats["total_rewards"],
            "total_reward_amount": str(stats["total_reward_amount"]),
            "total_recharge_amount": str(stats["total_recharge_amount"]),
            "total_referrers": stats["total_referrers"],
            "total_referees": stats["total_referees"],
            "today_rewards": today_stats["today_rewards"],
            "today_reward_amount": str(today_stats["today_reward_amount"]),
            "today_recharge_amount": str(today_stats["today_recharge_amount"]),
        }

    async def get_admin_rewards_list(
        self,
        page: int = 1,
        page_size: int = 50,
        anchor_id: Optional[int] = None,
        status: Optional[str] = None,
    ) -> Dict[str, Any]:
        """获取推广奖励流水列表（管理后台）"""
        offset = (page - 1) * page_size
        conditions = []
        params: list = []
        param_idx = 1

        if anchor_id is not None:
            conditions.append(f"rr.anchor_id = ${param_idx}")
            params.append(anchor_id)
            param_idx += 1

        if status is not None:
            conditions.append(f"rr.status = ${param_idx}")
            params.append(status)
            param_idx += 1

        where_clause = ""
        if conditions:
            where_clause = "WHERE " + " AND ".join(conditions)

        total = await self.db.fetchval(
            f"SELECT COUNT(*) FROM referral_rewards rr {where_clause}",
            *params,
        )

        rows = await self.db.fetch(
            f"""
            SELECT rr.id, rr.referrer_id, rr.referee_id, rr.order_id,
                   rr.recharge_amount, rr.reward_rate, rr.reward_amount,
                   rr.anchor_id, rr.status, rr.created_at,
                   p1.name as referrer_name,
                   p2.name as referee_name,
                   a.name as anchor_name
            FROM referral_rewards rr
            LEFT JOIN players p1 ON p1.id = rr.referrer_id
            LEFT JOIN players p2 ON p2.id = rr.referee_id
            LEFT JOIN anchors a ON a.id = rr.anchor_id
            {where_clause}
            ORDER BY rr.created_at DESC
            LIMIT ${param_idx} OFFSET ${param_idx + 1}
            """,
            *params,
            page_size,
            offset,
        )

        return {
            "total": total,
            "page": page,
            "page_size": page_size,
            "items": [
                {
                    "id": r["id"],
                    "referrer_id": r["referrer_id"],
                    "referrer_name": r["referrer_name"],
                    "referee_id": r["referee_id"],
                    "referee_name": r["referee_name"],
                    "order_id": r["order_id"],
                    "recharge_amount": str(r["recharge_amount"]),
                    "reward_rate": str(r["reward_rate"]),
                    "reward_amount": str(r["reward_amount"]),
                    "anchor_id": r["anchor_id"],
                    "anchor_name": r["anchor_name"],
                    "status": r["status"],
                    "created_at": r["created_at"].isoformat(),
                }
                for r in rows
            ],
        }
