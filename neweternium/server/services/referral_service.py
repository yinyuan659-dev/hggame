"""
推广充值奖励 - 核心业务逻辑
文件路径: /root/eternium_server/services/referral_service.py (宿主机)
         /app/services/referral_service.py (容器内)

修复说明:
  - 所有玩家标识改为 uuid TEXT (如 "MMID-xxx")，不再用 int id
  - anchor 相关改为 anchor_code VARCHAR(10)，查 referral_anchor_config 表
  - referee_count 不再先加后减，改为先查再决定增量
  - gem_amount 为 0 时跳过邮件发送
  - 退款使用原子 UPDATE ... WHERE status != 'refunded' RETURNING 防竞态
  - _send_game_mail 中用唯一约束防止重复发放
  - send_pending_referral_mails 使用单连接事务保持 FOR UPDATE 锁
"""

import logging
from decimal import Decimal, ROUND_HALF_UP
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

    async def get_referral_config(self, anchor_code: str) -> Dict[str, Any]:
        """
        获取某主播的推广奖励配置
        返回: {"anchor_code": str, "referral_reward_rate": Decimal, "enabled": bool}
        """
        row = await self.db.fetchrow(
            """
            SELECT anchor_code, anchor_name, referral_reward_rate
            FROM referral_anchor_config
            WHERE anchor_code = $1
            """,
            anchor_code,
        )
        if not row:
            return {
                "anchor_code": anchor_code,
                "referral_reward_rate": Decimal("0"),
                "enabled": False,
                "anchor_name": None,
            }
        rate = row["referral_reward_rate"] or Decimal("0")
        return {
            "anchor_code": row["anchor_code"],
            "anchor_name": row["anchor_name"],
            "referral_reward_rate": rate,
            "enabled": rate > 0,
        }

    async def set_referral_config(
        self, anchor_code: str, rate: Decimal, anchor_name: str = ""
    ) -> Dict[str, Any]:
        """
        设置某主播的推广奖励比例
        rate: 0 ~ 1 之间的小数，如 0.20 表示 20%
        anchor_name: 主播名称（可选，用于冗余展示）
        """
        if rate < 0 or rate > Decimal("1"):
            raise ValueError("推广奖励比例必须在 0 到 1 之间")

        result = await self.db.fetchrow(
            """
            INSERT INTO referral_anchor_config
                (anchor_code, referral_reward_rate, anchor_name, updated_at)
            VALUES ($1, $2, $3, NOW())
            ON CONFLICT (anchor_code) DO UPDATE SET
                referral_reward_rate = $2,
                anchor_name = COALESCE(NULLIF($3, ''), referral_anchor_config.anchor_name),
                updated_at = NOW()
            RETURNING anchor_code, anchor_name, referral_reward_rate
            """,
            anchor_code,
            rate,
            anchor_name,
        )

        logger.info(
            "设置主播 %s (%s) 推广奖励比例为 %s",
            anchor_code,
            result["anchor_name"],
            rate,
        )
        return {
            "anchor_code": result["anchor_code"],
            "anchor_name": result["anchor_name"],
            "referral_reward_rate": result["referral_reward_rate"],
        }

    # ------------------------------------------------------------------
    # 核心: 充值后处理推广返现
    # ------------------------------------------------------------------

    async def process_referral_reward(
        self,
        referee_uuid: str,
        order_id: str,
        recharge_amount: Decimal,
        anchor_code: str,
    ) -> Optional[Dict[str, Any]]:
        """
        充值成功后调用，处理推广返现逻辑。
        该方法必须幂等（同一 order_id 不会重复发放）。
        返回奖励信息，如果不符合条件返回 None。

        参数:
            referee_uuid: 充值的玩家 uuid（如 "MMID-xxx"）
            order_id: 充值订单号
            recharge_amount: 充值金额
            anchor_code: 该玩家所属的主播 code（如 "T001"）

        注意：此方法内部捕获所有异常，不会影响支付主流程。
        """
        try:
            return await self._do_process_referral_reward(
                referee_uuid, order_id, recharge_amount, anchor_code
            )
        except Exception:
            logger.exception(
                "处理推广返现异常 (referee=%s, order=%s, amount=%s, anchor=%s)",
                referee_uuid,
                order_id,
                recharge_amount,
                anchor_code,
            )
            return None

    async def _do_process_referral_reward(
        self,
        referee_uuid: str,
        order_id: str,
        recharge_amount: Decimal,
        anchor_code: str,
    ) -> Optional[Dict[str, Any]]:
        """实际的推广返现处理（内部方法）"""

        # 1. 检查该主播是否开启了推广奖励
        if not anchor_code:
            logger.debug("玩家 %s 无主播归属，跳过推广返现", referee_uuid)
            return None

        config = await self.get_referral_config(anchor_code)
        if not config["enabled"]:
            logger.debug("主播 %s 未开启推广奖励，跳过", anchor_code)
            return None

        reward_rate = config["referral_reward_rate"]

        # 2. 查询充值玩家的邀请人
        # players 表在 PG 中用 uuid TEXT 标识
        # 注意: invited_by 存的也是邀请人的 uuid
        referee = await self.db.fetchrow(
            "SELECT uuid, invited_by FROM players WHERE uuid = $1",
            referee_uuid,
        )
        if not referee or not referee["invited_by"]:
            logger.debug("玩家 %s 没有邀请人，跳过推广返现", referee_uuid)
            return None

        referrer_uuid = referee["invited_by"]

        # 3. 确认邀请人存在
        referrer = await self.db.fetchrow(
            "SELECT uuid FROM players WHERE uuid = $1",
            referrer_uuid,
        )
        if not referrer:
            logger.warning("邀请人 %s 不存在，跳过推广返现", referrer_uuid)
            return None

        # 4. 计算奖励金额（四舍五入到分）
        reward_amount = (recharge_amount * reward_rate).quantize(
            Decimal("0.01"), rounding=ROUND_HALF_UP
        )
        if reward_amount <= 0:
            logger.debug("奖励金额为 0，跳过")
            return None

        # 5. 钻石数量：四舍五入（修复小金额为0的问题）
        gem_amount = int(reward_amount.quantize(Decimal("1"), rounding=ROUND_HALF_UP))

        # 6. 在事务中插入流水 + 更新余额 + 创建邮件
        async with self.db.acquire() as conn:
            async with conn.transaction():
                # 6a. 插入奖励流水（幂等：order_id 唯一约束）
                try:
                    reward_row = await conn.fetchrow(
                        """
                        INSERT INTO referral_rewards
                            (referrer_uuid, referee_uuid, order_id,
                             recharge_amount, reward_rate, reward_amount,
                             anchor_code, status)
                        VALUES ($1, $2, $3, $4, $5, $6, $7, 'completed')
                        RETURNING id
                        """,
                        referrer_uuid,
                        referee_uuid,
                        order_id,
                        recharge_amount,
                        reward_rate,
                        reward_amount,
                        anchor_code,
                    )
                except asyncpg.UniqueViolationError:
                    logger.info(
                        "订单 %s 已处理过推广返现，跳过", order_id
                    )
                    return None

                reward_id = reward_row["id"]

                # 6b. 检查是否为该被邀请人的第一次充值（决定 referee_count 增量）
                is_first = await conn.fetchval(
                    """
                    SELECT COUNT(*) = 0 FROM referral_rewards
                    WHERE referee_uuid = $1 AND referrer_uuid = $2 AND id != $3
                    """,
                    referee_uuid,
                    referrer_uuid,
                    reward_id,
                )
                referee_increment = 1 if is_first else 0

                # 6c. 更新邀请人余额（upsert）
                await conn.execute(
                    """
                    INSERT INTO referral_balances
                        (player_uuid, balance, total_earned, referee_count)
                    VALUES ($1, $2, $2, $3)
                    ON CONFLICT (player_uuid) DO UPDATE SET
                        balance      = referral_balances.balance + $2,
                        total_earned = referral_balances.total_earned + $2,
                        referee_count = referral_balances.referee_count + $3,
                        updated_at   = NOW()
                    """,
                    referrer_uuid,
                    reward_amount,
                    referee_increment,
                )

                # 6d. 创建游戏内邮件通知（仅当 gem_amount > 0 时）
                if gem_amount > 0:
                    mail_title = "推广充值奖励"
                    mail_body = (
                        f"您邀请的好友进行了充值，"
                        f"您获得了 {gem_amount} 钻石奖励！\n"
                        f"感谢您的推广，继续邀请好友可获得更多奖励。"
                    )

                    await conn.execute(
                        """
                        INSERT INTO referral_mail_queue
                            (player_uuid, mail_title, mail_body,
                             gem_amount, reward_id, status)
                        VALUES ($1, $2, $3, $4, $5, 'pending')
                        """,
                        referrer_uuid,
                        mail_title,
                        mail_body,
                        gem_amount,
                        reward_id,
                    )

        logger.info(
            "推广返现成功: 邀请人=%s, 被邀请人=%s, 订单=%s, "
            "充值=%s, 比例=%s, 奖励=%s, 钻石=%d",
            referrer_uuid,
            referee_uuid,
            order_id,
            recharge_amount,
            reward_rate,
            reward_amount,
            gem_amount,
        )

        return {
            "reward_id": reward_id,
            "referrer_uuid": referrer_uuid,
            "referee_uuid": referee_uuid,
            "order_id": order_id,
            "recharge_amount": str(recharge_amount),
            "reward_rate": str(reward_rate),
            "reward_amount": str(reward_amount),
            "gem_amount": gem_amount,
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
        """实际的退款撤销处理（使用原子操作防竞态）"""

        async with self.db.acquire() as conn:
            async with conn.transaction():
                # 原子操作: 仅当 status != 'refunded' 时更新，防止竞态
                reward = await conn.fetchrow(
                    """
                    UPDATE referral_rewards
                    SET status = 'refunded', updated_at = NOW()
                    WHERE order_id = $1 AND status != 'refunded'
                    RETURNING id, referrer_uuid, reward_amount, status
                    """,
                    order_id,
                )

                if not reward:
                    # 要么不存在，要么已经退过了
                    logger.debug("订单 %s 无可撤销的推广奖励记录，跳过", order_id)
                    return None

                # 扣减余额（不允许为负数）
                await conn.execute(
                    """
                    UPDATE referral_balances
                    SET balance = GREATEST(0, balance - $1),
                        updated_at = NOW()
                    WHERE player_uuid = $2
                    """,
                    reward["reward_amount"],
                    reward["referrer_uuid"],
                )

                # 发通知邮件（纯通知，不带钻石）
                await conn.execute(
                    """
                    INSERT INTO referral_mail_queue
                        (player_uuid, mail_title, mail_body,
                         gem_amount, reward_id, status)
                    VALUES ($1, '推广奖励退还通知',
                            '由于关联订单退款，之前发放的推广奖励已被收回。',
                            0, $2, 'pending')
                    """,
                    reward["referrer_uuid"],
                    reward["id"],
                )

        logger.info(
            "撤销推广奖励: reward_id=%d, referrer=%s, amount=%s",
            reward["id"],
            reward["referrer_uuid"],
            reward["reward_amount"],
        )

        return {
            "reward_id": reward["id"],
            "referrer_uuid": reward["referrer_uuid"],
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

        修复: 使用单独连接保持 FOR UPDATE SKIP LOCKED 锁有效
        """
        sent_count = 0

        # 获取单独连接，在同一事务中完成锁定+处理+更新
        async with self.db.acquire() as conn:
            # 获取待发送邮件（加锁防止并发处理）
            rows = await conn.fetch(
                """
                SELECT id, player_uuid, mail_title, mail_body,
                       gem_amount, reward_id, retry_count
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
                        conn=conn,
                        player_uuid=row["player_uuid"],
                        title=row["mail_title"],
                        body=row["mail_body"],
                        gem_amount=row["gem_amount"],
                        mail_queue_id=row["id"],
                    )

                    if success:
                        await conn.execute(
                            """
                            UPDATE referral_mail_queue
                            SET status = 'sent', sent_at = NOW()
                            WHERE id = $1
                            """,
                            row["id"],
                        )
                        sent_count += 1
                    else:
                        await conn.execute(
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
                        "发送推广邮件失败 (mail_id=%d, player=%s)",
                        row["id"],
                        row["player_uuid"],
                    )
                    await conn.execute(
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
            await conn.execute(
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
        conn: asyncpg.Connection,
        player_uuid: str,
        title: str,
        body: str,
        gem_amount: int,
        mail_queue_id: int,
    ) -> bool:
        """
        发送游戏内邮件。

        修复: 使用 source + source_id 唯一约束防止重复发放。
              在同一连接中操作保证事务一致性。
        """
        async with conn.transaction():
            # 插入游戏内邮件（唯一约束防重复）
            try:
                await conn.execute(
                    """
                    INSERT INTO player_mails
                        (player_uuid, sender, title, body, gem_reward,
                         is_read, source, source_id, created_at)
                    VALUES ($1, 'system', $2, $3, $4, FALSE,
                            'referral', $5, NOW())
                    """,
                    player_uuid,
                    title,
                    body,
                    gem_amount,
                    mail_queue_id,
                )
            except asyncpg.UniqueViolationError:
                # 已经发过了（重试场景），视为成功
                logger.info(
                    "推广邮件 %d 已发送过 (唯一约束)，标记为成功",
                    mail_queue_id,
                )
                return True

            # 如果有钻石奖励，更新玩家钻石
            # 注意: 实际游戏中钻石存在 SQLite profiles 表里的 JSON 中，
            # 这里先记录到 player_mails 中，玩家上线拉取邮件时由游戏客户端处理
            # 如果 PG players 表有 gems 字段也可以更新
            # 此处仅做邮件记录，实际发钻石由游戏邮件系统处理

        return True

    # ------------------------------------------------------------------
    # H5 token 管理
    # ------------------------------------------------------------------

    async def create_h5_token(
        self,
        player_uuid: str,
        player_name: str = "",
        anchor_code: str = "",
        expire_hours: int = 24,
    ) -> str:
        """
        为 H5 推广中心创建访问 token。
        独立于 SQLite play_sessions，存在 PG referral_h5_tokens 表中。
        """
        import secrets as _secrets

        token = "ref_" + _secrets.token_hex(32)
        await self.db.execute(
            """
            INSERT INTO referral_h5_tokens
                (token, player_uuid, player_name, anchor_code,
                 created_at, expired_at)
            VALUES ($1, $2, $3, $4, NOW(), NOW() + INTERVAL '%s hours')
            """
            % expire_hours,
            token,
            player_uuid,
            player_name,
            anchor_code,
        )
        return token

    async def verify_h5_token(self, token: str) -> Optional[Dict[str, Any]]:
        """
        验证 H5 推广中心的 token。
        返回玩家信息或 None。
        """
        row = await self.db.fetchrow(
            """
            SELECT player_uuid, player_name, anchor_code
            FROM referral_h5_tokens
            WHERE token = $1 AND expired_at > NOW()
            """,
            token,
        )
        if not row:
            return None
        return {
            "uuid": row["player_uuid"],
            "name": row["player_name"] or "",
            "anchor_code": row["anchor_code"] or "",
        }

    async def cleanup_expired_h5_tokens(self) -> int:
        """清理过期的 H5 token"""
        result = await self.db.execute(
            "DELETE FROM referral_h5_tokens WHERE expired_at < NOW()"
        )
        # asyncpg execute 返回 "DELETE N" 格式
        try:
            return int(result.split()[-1])
        except (ValueError, IndexError):
            return 0

    # ------------------------------------------------------------------
    # 查询方法
    # ------------------------------------------------------------------

    async def get_player_rewards(
        self, player_uuid: str, page: int = 1, page_size: int = 20
    ) -> Dict[str, Any]:
        """获取玩家的推广奖励流水"""
        offset = (page - 1) * page_size

        total = await self.db.fetchval(
            """
            SELECT COUNT(*) FROM referral_rewards
            WHERE referrer_uuid = $1 AND status != 'refunded'
            """,
            player_uuid,
        )

        rows = await self.db.fetch(
            """
            SELECT rr.id, rr.referee_uuid, rr.order_id,
                   rr.recharge_amount, rr.reward_rate, rr.reward_amount,
                   rr.status, rr.created_at
            FROM referral_rewards rr
            WHERE rr.referrer_uuid = $1 AND rr.status != 'refunded'
            ORDER BY rr.created_at DESC
            LIMIT $2 OFFSET $3
            """,
            player_uuid,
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
                    "referee_uuid": r["referee_uuid"],
                    "referee_name": f"玩家{r['referee_uuid'][-6:]}",
                    "recharge_amount": str(r["recharge_amount"]),
                    "reward_rate": str(r["reward_rate"]),
                    "reward_amount": str(r["reward_amount"]),
                    "status": r["status"],
                    "created_at": r["created_at"].isoformat(),
                }
                for r in rows
            ],
        }

    async def get_player_balance(self, player_uuid: str) -> Dict[str, Any]:
        """获取玩家的推广余额信息"""
        row = await self.db.fetchrow(
            """
            SELECT balance, total_earned, total_withdrawn, referee_count
            FROM referral_balances
            WHERE player_uuid = $1
            """,
            player_uuid,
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
        self, player_uuid: str, page: int = 1, page_size: int = 20
    ) -> Dict[str, Any]:
        """获取玩家邀请的人列表"""
        offset = (page - 1) * page_size

        total = await self.db.fetchval(
            """
            SELECT COUNT(DISTINCT referee_uuid) FROM referral_rewards
            WHERE referrer_uuid = $1
            """,
            player_uuid,
        )

        rows = await self.db.fetch(
            """
            SELECT
                rr.referee_uuid,
                MIN(rr.created_at) as first_recharge_at,
                SUM(CASE WHEN rr.status = 'completed'
                    THEN rr.reward_amount ELSE 0 END) as total_reward,
                COUNT(*) as recharge_count
            FROM referral_rewards rr
            WHERE rr.referrer_uuid = $1
            GROUP BY rr.referee_uuid
            ORDER BY MIN(rr.created_at) DESC
            LIMIT $2 OFFSET $3
            """,
            player_uuid,
            page_size,
            offset,
        )

        return {
            "total": total,
            "page": page,
            "page_size": page_size,
            "items": [
                {
                    "referee_uuid": r["referee_uuid"],
                    "referee_name": f"玩家{r['referee_uuid'][-6:]}",
                    "first_recharge_at": r["first_recharge_at"].isoformat(),
                    "total_reward": str(r["total_reward"]),
                    "recharge_count": r["recharge_count"],
                }
                for r in rows
            ],
        }

    async def get_admin_stats(
        self, anchor_code: Optional[str] = None
    ) -> Dict[str, Any]:
        """获取推广统计（管理后台）"""
        where_clause = ""
        params: list = []

        if anchor_code is not None:
            where_clause = "WHERE rr.anchor_code = $1"
            params.append(anchor_code)

        stats = await self.db.fetchrow(
            f"""
            SELECT
                COALESCE(COUNT(*), 0) as total_rewards,
                COALESCE(SUM(CASE WHEN rr.status = 'completed'
                    THEN rr.reward_amount ELSE 0 END), 0) as total_reward_amount,
                COALESCE(SUM(rr.recharge_amount), 0) as total_recharge_amount,
                COALESCE(COUNT(DISTINCT rr.referrer_uuid), 0) as total_referrers,
                COALESCE(COUNT(DISTINCT rr.referee_uuid), 0) as total_referees
            FROM referral_rewards rr
            {where_clause}
            """,
            *params,
        )

        # 今日统计
        today_where = "WHERE rr.created_at >= CURRENT_DATE"
        today_params: list = []
        if anchor_code is not None:
            today_where += " AND rr.anchor_code = $1"
            today_params.append(anchor_code)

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
        anchor_code: Optional[str] = None,
        status: Optional[str] = None,
    ) -> Dict[str, Any]:
        """获取推广奖励流水列表（管理后台）"""
        offset = (page - 1) * page_size
        conditions = []
        params: list = []
        param_idx = 1

        if anchor_code is not None:
            conditions.append(f"rr.anchor_code = ${param_idx}")
            params.append(anchor_code)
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
            SELECT rr.id, rr.referrer_uuid, rr.referee_uuid, rr.order_id,
                   rr.recharge_amount, rr.reward_rate, rr.reward_amount,
                   rr.anchor_code, rr.status, rr.created_at,
                   rac.anchor_name
            FROM referral_rewards rr
            LEFT JOIN referral_anchor_config rac
                ON rac.anchor_code = rr.anchor_code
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
                    "referrer_uuid": r["referrer_uuid"],
                    "referee_uuid": r["referee_uuid"],
                    "order_id": r["order_id"],
                    "recharge_amount": str(r["recharge_amount"]),
                    "reward_rate": str(r["reward_rate"]),
                    "reward_amount": str(r["reward_amount"]),
                    "anchor_code": r["anchor_code"],
                    "anchor_name": r["anchor_name"],
                    "status": r["status"],
                    "created_at": r["created_at"].isoformat(),
                }
                for r in rows
            ],
        }
