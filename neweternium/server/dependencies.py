"""
推广充值奖励 - 依赖注入
文件路径: /root/eternium_server/dependencies.py (宿主机)
         /app/dependencies.py (容器内)

说明:
  提供 FastAPI 路由中常用的依赖注入函数。
  - get_db: 返回 asyncpg 连接池
  - require_admin: 验证管理员身份
  - get_current_player: 获取当前登录玩家信息
"""

import os
import logging
from typing import Optional

import asyncpg
from fastapi import Request, HTTPException, Depends

logger = logging.getLogger("dependencies")

# ------------------------------------------------------------------
# 数据库连接池（模块级变量，在 server 启动时初始化）
# ------------------------------------------------------------------

_PG_POOL: Optional[asyncpg.Pool] = None


def set_pg_pool(pool: asyncpg.Pool):
    """在 server 启动时调用，设置全局 PG 连接池"""
    global _PG_POOL
    _PG_POOL = pool
    logger.info("PG 连接池已设置")


async def get_db() -> asyncpg.Pool:
    """
    FastAPI 依赖: 返回 asyncpg 连接池。

    用法:
        @router.get("/xxx")
        async def handler(db=Depends(get_db)):
            row = await db.fetchrow("SELECT ...")
    """
    if _PG_POOL is None:
        raise HTTPException(
            status_code=503,
            detail="数据库连接池未初始化",
        )
    return _PG_POOL


# ------------------------------------------------------------------
# 管理员认证
# ------------------------------------------------------------------

async def require_admin(request: Request):
    """
    FastAPI 依赖: 验证管理员身份。
    与现有 server.py 中的 _admin_ok 保持一致。

    现有系统通过 admin 模块的 _authed 函数检查 cookie。
    """
    try:
        from admin import _authed
        if _authed(request):
            return True
    except ImportError:
        # admin 模块不存在，尝试其他认证方式
        pass
    except Exception:
        pass

    # 备用: 检查请求中的 admin cookie（与 _admin_ok 一致的逻辑）
    # 如果 admin 模块无法导入，检查 Authorization header
    auth = request.headers.get("authorization", "")
    if auth.startswith("Bearer "):
        token = auth[7:]
        # 这里可以实现 token 验证逻辑
        # 目前先用简单的环境变量方式
        admin_token = os.environ.get("ADMIN_API_TOKEN", "")
        if admin_token and token == admin_token:
            return True

    raise HTTPException(
        status_code=401,
        detail="未登录或无管理员权限",
    )


# ------------------------------------------------------------------
# 玩家认证
# ------------------------------------------------------------------

async def get_current_player(request: Request, db=Depends(get_db)):
    """
    FastAPI 依赖: 获取当前登录玩家信息。

    验证方式:
    1. 从 Authorization header 获取 token
    2. 从 PG referral_h5_tokens 表验证 token
    3. 返回玩家信息 dict

    注意: 这个依赖主要用于推广相关的 API，
    不影响现有的游戏 session 系统（SQLite play_sessions）。
    """
    # 从 header 或 query 获取 token
    token = ""
    auth = request.headers.get("authorization", "")
    if auth.startswith("Bearer "):
        token = auth[7:]

    if not token:
        token = request.query_params.get("token", "")

    if not token:
        raise HTTPException(
            status_code=401,
            detail="缺少认证 token",
        )

    # 从 referral_h5_tokens 表验证
    from services.referral_service import ReferralService

    svc = ReferralService(db)
    player = await svc.verify_h5_token(token)

    if not player:
        raise HTTPException(
            status_code=401,
            detail="token 无效或已过期",
        )

    return player
