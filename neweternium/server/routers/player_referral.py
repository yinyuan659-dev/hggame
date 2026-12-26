"""
推广充值奖励 - 玩家 API
文件路径: /root/eternium_server/routers/player_referral.py (宿主机)
         /app/routers/player_referral.py (容器内)
"""

from typing import Optional

from fastapi import APIRouter, Depends, HTTPException, Query, Request

from dependencies import get_db, get_current_player
from services.referral_service import ReferralService

router = APIRouter(prefix="/api/referral", tags=["player-referral"])


@router.get(
    "/my-rewards",
    summary="我的推广收益流水",
    description="获取当前玩家的推广奖励流水列表",
)
async def get_my_rewards(
    page: int = Query(1, ge=1, description="页码"),
    page_size: int = Query(20, ge=1, le=100, description="每页数量"),
    db=Depends(get_db),
    player=Depends(get_current_player),
):
    """
    获取当前登录玩家的推广奖励流水。

    需要玩家登录态（通过 token 认证）。
    """
    svc = ReferralService(db)
    rewards = await svc.get_player_rewards(
        player_id=player["id"],
        page=page,
        page_size=page_size,
    )
    balance = await svc.get_player_balance(player["id"])

    return {
        "success": True,
        "data": {
            "balance": balance,
            "rewards": rewards,
        },
    }


@router.get(
    "/my-referees",
    summary="我邀请的人",
    description="获取当前玩家邀请的所有玩家列表",
)
async def get_my_referees(
    page: int = Query(1, ge=1, description="页码"),
    page_size: int = Query(20, ge=1, le=100, description="每页数量"),
    db=Depends(get_db),
    player=Depends(get_current_player),
):
    """
    获取当前登录玩家邀请的人列表。

    显示每个被邀请人的充值次数和为邀请人带来的总奖励。
    """
    svc = ReferralService(db)
    referees = await svc.get_player_referees(
        player_id=player["id"],
        page=page,
        page_size=page_size,
    )

    return {
        "success": True,
        "data": referees,
    }


@router.get(
    "/my-balance",
    summary="我的推广余额",
    description="获取当前玩家的推广奖励余额汇总",
)
async def get_my_balance(
    db=Depends(get_db),
    player=Depends(get_current_player),
):
    """获取当前玩家的推广余额信息"""
    svc = ReferralService(db)
    balance = await svc.get_player_balance(player["id"])

    # 获取邀请码（从 players 表中）
    invite_code = await db.fetchval(
        "SELECT invite_code FROM players WHERE id = $1",
        player["id"],
    )

    return {
        "success": True,
        "data": {
            **balance,
            "invite_code": invite_code or "",
            "player_name": player.get("name", ""),
        },
    }


@router.get(
    "/config-public",
    summary="当前包的推广比例（公开）",
    description="获取当前玩家所在包/主播的推广奖励比例",
)
async def get_public_config(
    request: Request,
    db=Depends(get_db),
    player=Depends(get_current_player),
):
    """
    获取当前玩家所属主播的推广奖励比例。

    通过玩家的 anchor_id 确定所属主播，返回该主播的推广比例。
    这个接口可以不需要登录，前端用来判断是否显示推广入口。
    """
    # 获取玩家所属的主播
    anchor_id = await db.fetchval(
        "SELECT anchor_id FROM players WHERE id = $1",
        player["id"],
    )

    if not anchor_id:
        return {
            "success": True,
            "data": {
                "enabled": False,
                "referral_reward_rate": "0",
                "referral_reward_percent": 0,
            },
        }

    svc = ReferralService(db)
    config = await svc.get_referral_config(anchor_id)

    return {
        "success": True,
        "data": {
            "enabled": config["enabled"],
            "referral_reward_rate": str(config["referral_reward_rate"]),
            "referral_reward_percent": int(
                config["referral_reward_rate"] * 100
            ),
        },
    }


@router.get(
    "/config-by-anchor",
    summary="按主播ID查推广比例（公开）",
    description="根据主播 ID 获取推广比例，H5 页面用",
)
async def get_config_by_anchor(
    anchor_id: int = Query(..., description="主播 ID"),
    db=Depends(get_db),
):
    """
    根据 anchor_id 获取推广奖励比例。
    H5 推广中心页面用，不需要登录态。
    """
    svc = ReferralService(db)
    config = await svc.get_referral_config(anchor_id)

    return {
        "success": True,
        "data": {
            "enabled": config["enabled"],
            "referral_reward_rate": str(config["referral_reward_rate"]),
            "referral_reward_percent": int(
                config["referral_reward_rate"] * 100
            ),
        },
    }
