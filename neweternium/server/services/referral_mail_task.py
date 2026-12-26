"""
推广奖励邮件定时任务
文件路径: /root/eternium_server/services/referral_mail_task.py (宿主机)
         /app/services/referral_mail_task.py (容器内)

说明：
  这个模块提供定时发送推广奖励邮件的后台任务。
  通过 FastAPI 的 on_event("startup") 注册。
  同时负责清理过期的 H5 token。

修复:
  - 保持 on_event 方式（兼容性好，FastAPI 仍支持）
  - send_pending_referral_mails 中的事务问题已在 referral_service.py 中修复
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
    同时每 10 分钟清理一次过期的 H5 token。

    参数:
        db_pool: 数据库连接池
        interval: 检查间隔（秒），默认 30 秒
    """
    logger.info("推广奖励邮件 worker 已启动，检查间隔 %d 秒", interval)
    svc = ReferralService(db_pool)
    cleanup_counter = 0

    while True:
        try:
            sent = await svc.send_pending_referral_mails(batch_size=50)
            if sent > 0:
                logger.info("本轮发送了 %d 封推广奖励邮件", sent)

            # 每 20 轮（约 10 分钟）清理一次过期 token
            cleanup_counter += 1
            if cleanup_counter >= 20:
                cleanup_counter = 0
                try:
                    cleaned = await svc.cleanup_expired_h5_tokens()
                    if cleaned > 0:
                        logger.info("清理了 %d 个过期的 H5 token", cleaned)
                except Exception:
                    logger.exception("清理过期 H5 token 异常")

        except asyncio.CancelledError:
            logger.info("推广奖励邮件 worker 已停止")
            break
        except Exception:
            logger.exception("推广奖励邮件 worker 异常")

        await asyncio.sleep(interval)


def setup_referral_mail_task(app, db_pool: asyncpg.Pool):
    """
    在 FastAPI app 上注册推广邮件定时任务。

    在 server.py 中调用:
        from services.referral_mail_task import setup_referral_mail_task
        setup_referral_mail_task(app, db_pool)

    注意: 使用 on_event 而非 lifespan，因为：
      1. FastAPI 仍然支持 on_event（标记为 deprecated 但不影响功能）
      2. 现有 server.py 可能已有 lifespan，on_event 可以叠加不冲突
      3. 迁移到 lifespan 需要改 app 创建方式，改动较大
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
