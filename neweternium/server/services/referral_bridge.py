"""
推广充值奖励 - 同步/异步桥接模块
文件路径: /root/eternium_server/services/referral_bridge.py (宿主机)
         /app/services/referral_bridge.py (容器内)

说明:
  add_xpay.py 中的 _xp_confirm 是同步函数（跑在 run_in_threadpool 的线程池里），
  无法直接 await 调用 async 的 referral_service。

  这个桥接模块提供同步入口函数 referral_on_paid()，
  它使用 asyncio.run_coroutine_threadsafe() 将异步推广处理提交到
  FastAPI 的 event loop 中执行。

  使用方式: 在 add_xpay.py 的 XPAY_PAID_HOOKS 列表中注册此函数。

用法:
  1. 在 server.py 启动时初始化:
     from services.referral_bridge import referral_bridge_init
     referral_bridge_init(pg_pool)

  2. 在 add_xpay.py 的 _xp_confirm 中 pay_mark_paid 成功后调用 XPAY_PAID_HOOKS
"""

import asyncio
import logging
import sqlite3
from decimal import Decimal
from typing import Optional

logger = logging.getLogger("referral_bridge")

# 模块级变量，在 server 启动时初始化
_PG_POOL = None
_EVENT_LOOP = None


def referral_bridge_init(pg_pool):
    """
    初始化桥接模块。在 FastAPI startup 时调用。

    参数:
        pg_pool: asyncpg 连接池
    """
    global _PG_POOL, _EVENT_LOOP
    _PG_POOL = pg_pool
    try:
        _EVENT_LOOP = asyncio.get_running_loop()
    except RuntimeError:
        _EVENT_LOOP = asyncio.get_event_loop()
    logger.info("推广返现桥接模块已初始化")


def referral_on_paid(order_id: str, db_path: str):
    """
    支付确认后的同步入口。在 _xp_confirm 中 pay_mark_paid 成功后调用。

    从 SQLite pay_orders 表读取订单信息（order_id, uuid, amount, anchor），
    然后通过 asyncio.run_coroutine_threadsafe 提交到 event loop 执行异步推广处理。

    参数:
        order_id: 订单号
        db_path: SQLite 数据库路径（server.py 中的 DB 变量）

    注意: 此函数在线程池中运行，不能 await，不能阻塞 event loop。
    """
    if not _PG_POOL or not _EVENT_LOOP:
        logger.warning("推广桥接未初始化，跳过 order=%s", order_id)
        return

    try:
        # 从 SQLite pay_orders 表读取订单信息
        c = sqlite3.connect(db_path, timeout=5)
        c.row_factory = sqlite3.Row
        try:
            row = c.execute(
                "SELECT order_id, uuid, amount, anchor, anchor_pkg, test "
                "FROM pay_orders WHERE order_id=?",
                (order_id,),
            ).fetchone()
        finally:
            c.close()

        if not row:
            logger.warning("推广桥接: 订单 %s 不存在", order_id)
            return

        uuid = row["uuid"] or ""
        amount = row["amount"]
        anchor = row["anchor"] or ""
        is_test = row["test"]

        # 跳过测试订单
        if is_test:
            logger.debug("推广桥接: 订单 %s 是测试订单，跳过", order_id)
            return

        if not uuid or uuid == "MMID-UNKNOWN":
            logger.debug("推广桥接: 订单 %s 无有效 uuid，跳过", order_id)
            return

        if not anchor:
            logger.debug("推广桥接: 订单 %s 无主播归属，跳过", order_id)
            return

        if not amount or float(amount) <= 0:
            logger.debug("推广桥接: 订单 %s 金额无效，跳过", order_id)
            return

        # 提交异步任务到 event loop
        future = asyncio.run_coroutine_threadsafe(
            _process_referral_async(
                referee_uuid=uuid,
                order_id=order_id,
                recharge_amount=Decimal(str(amount)),
                anchor_code=anchor,
            ),
            _EVENT_LOOP,
        )

        # 不等待结果（fire and forget），推广返现不影响支付主流程
        # 添加回调记录异常
        future.add_done_callback(_on_referral_done)

        logger.info(
            "推广桥接: 已提交异步处理 order=%s uuid=%s amount=%s anchor=%s",
            order_id,
            uuid,
            amount,
            anchor,
        )

    except Exception:
        # 任何异常都不影响支付主流程
        logger.exception("推广桥接异常 order=%s", order_id)


async def _process_referral_async(
    referee_uuid: str,
    order_id: str,
    recharge_amount: Decimal,
    anchor_code: str,
):
    """在 event loop 中执行的异步推广处理"""
    from services.referral_service import ReferralService

    svc = ReferralService(_PG_POOL)
    result = await svc.process_referral_reward(
        referee_uuid=referee_uuid,
        order_id=order_id,
        recharge_amount=recharge_amount,
        anchor_code=anchor_code,
    )
    if result:
        logger.info(
            "推广桥接: 异步处理完成 order=%s reward_id=%s amount=%s",
            order_id,
            result.get("reward_id"),
            result.get("reward_amount"),
        )
    return result


def _on_referral_done(future):
    """异步任务完成回调（记录异常）"""
    try:
        exc = future.exception()
        if exc:
            logger.error("推广桥接异步任务异常: %s", exc)
    except asyncio.CancelledError:
        pass
    except Exception:
        pass
