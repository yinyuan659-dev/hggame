"""
推广奖励邮件定时任务
文件路径: /root/eternium_server/services/referral_mail_task.py (宿主机)
         /app/services/referral_mail_task.py (容器内)

说明：
  这个模块提供定时发送推广奖励邮件的后台任务。
  可以通过 FastAPI 的 on_event("startup") 注册，
  或者作为独立的 worker 运行。
"""

import asyncio
import logging

import asyncpg

from services.referral_service import ReferralService

logger = logging.getLogger("referral_mail_task")


async def referral_mail_worker(db_pool: asyncpg.Pool, interval: int = 30):
    """
    推广奖励邮件发送 worker。
    每隔 interval 秒检查一次邮件队列并发送。

    参数:
        db_pool: 数据库连接池
        interval: 检查间隔（秒），默认 30 秒
    """
    logger.info("推广奖励邮件 worker 已启动，检查间隔 %d 秒", interval)
    svc = ReferralService(db_pool)

    while True:
        try:
            sent = await svc.send_pending_referral_mails(batch_size=50)
            if sent > 0:
                logger.info("本轮发送了 %d 封推广奖励邮件", sent)
        except asyncio.CancelledError:
            logger.info("推广奖励邮件 worker 已停止")
            break
        except Exception:
            logger.exception("推广奖励邮件 worker 异常")

        await asyncio.sleep(interval)


def setup_referral_mail_task(app, db_pool: asyncpg.Pool):
    """
    在 FastAPI app 上注册推广邮件定时任务。

    在 main.py 中调用:
        from services.referral_mail_task import setup_referral_mail_task
        setup_referral_mail_task(app, db_pool)
    """
    task = None

    @app.on_event("startup")
    async def start_referral_mail_worker():
        nonlocal task
        task = asyncio.create_task(
            referral_mail_worker(db_pool, interval=30)
        )
        logger.info("推广邮件定时任务已注册")

    @app.on_event("shutdown")
    async def stop_referral_mail_worker():
        nonlocal task
        if task:
            task.cancel()
            try:
                await task
            except asyncio.CancelledError:
                pass
            logger.info("推广邮件定时任务已停止")
