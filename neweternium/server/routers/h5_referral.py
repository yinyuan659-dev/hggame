"""
推广充值奖励 - H5 推广中心页面
文件路径: /root/eternium_server/routers/h5_referral.py (宿主机)
         /app/routers/h5_referral.py (容器内)

说明：
  这个路由负责渲染 H5 推广中心页面。
  页面通过 token 参数认证玩家身份。
  在游戏内通过 WebView 打开该页面。
"""

import logging
from pathlib import Path

from fastapi import APIRouter, Depends, HTTPException, Query, Request
from fastapi.responses import HTMLResponse

from dependencies import get_db
from services.referral_service import ReferralService

logger = logging.getLogger("h5_referral")

router = APIRouter(prefix="/h5", tags=["h5-referral"])

# H5 模板路径
TEMPLATE_DIR = Path(__file__).parent.parent / "templates"


async def _verify_player_token(token: str, db) -> dict:
    """
    验证玩家 token，返回玩家信息。
    这里使用与现有系统一致的 token 验证逻辑。
    """
    if not token:
        raise HTTPException(status_code=401, detail="缺少 token 参数")

    # 从 Redis 或数据库验证 token
    player = await db.fetchrow(
        """
        SELECT p.id, p.name, p.invite_code, p.anchor_id, p.invited_by
        FROM player_sessions ps
        JOIN players p ON p.id = ps.player_id
        WHERE ps.token = $1 AND ps.expired_at > NOW()
        """,
        token,
    )

    if not player:
        raise HTTPException(status_code=401, detail="token 无效或已过期")

    return dict(player)


@router.get(
    "/referral-center",
    response_class=HTMLResponse,
    summary="推广中心 H5 页面",
    description="通过 WebView 在游戏内打开的推广中心页面",
)
async def referral_center(
    request: Request,
    token: str = Query(..., description="玩家 token"),
    db=Depends(get_db),
):
    """
    推广中心 H5 页面。

    在游戏内通过 WebView 打开：
    https://gamemm.scddcx.com/h5/referral-center?token=xxx

    页面内容：
    - 我的收益（余额、累计、邀请人数）
    - 我的邀请码
    - 最近收益流水
    - 关闭按钮
    """
    # 验证玩家身份
    player = await _verify_player_token(token, db)

    svc = ReferralService(db)

    # 获取余额信息
    balance = await svc.get_player_balance(player["id"])

    # 获取推广配置
    config_data = {"enabled": False, "referral_reward_percent": 0}
    if player.get("anchor_id"):
        config = await svc.get_referral_config(player["anchor_id"])
        config_data = {
            "enabled": config["enabled"],
            "referral_reward_percent": int(
                config["referral_reward_rate"] * 100
            ),
        }

    # 获取最近奖励流水
    rewards = await svc.get_player_rewards(player["id"], page=1, page_size=20)

    # 获取被邀请人列表
    referees = await svc.get_player_referees(player["id"], page=1, page_size=10)

    # 读取 HTML 模板
    template_path = TEMPLATE_DIR / "referral_center.html"
    if not template_path.exists():
        raise HTTPException(
            status_code=500, detail="推广中心页面模板不存在"
        )

    html_content = template_path.read_text(encoding="utf-8")

    # 替换模板变量
    import json

    replacements = {
        "{{PLAYER_NAME}}": player.get("name") or f"玩家{player['id']}",
        "{{INVITE_CODE}}": player.get("invite_code") or "暂无",
        "{{BALANCE}}": balance["balance"],
        "{{TOTAL_EARNED}}": balance["total_earned"],
        "{{REFEREE_COUNT}}": str(balance["referee_count"]),
        "{{REWARD_PERCENT}}": str(config_data["referral_reward_percent"]),
        "{{REWARD_ENABLED}}": json.dumps(config_data["enabled"]),
        "{{REWARDS_DATA}}": json.dumps(rewards["items"], ensure_ascii=False),
        "{{REFEREES_DATA}}": json.dumps(referees["items"], ensure_ascii=False),
        "{{TOKEN}}": token,
        "{{API_BASE}}": str(request.base_url).rstrip("/"),
    }

    for key, value in replacements.items():
        html_content = html_content.replace(key, str(value))

    return HTMLResponse(content=html_content)
