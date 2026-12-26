"""
推广充值奖励 - H5 推广中心页面
文件路径: /root/eternium_server/routers/h5_referral.py (宿主机)
         /app/routers/h5_referral.py (容器内)

修复:
  - XSS 漏洞: PLAYER_NAME 做 HTML 转义，TOKEN 用 json.dumps 转义
  - token 验证改为用 PG referral_h5_tokens 表（referral_service 自己管理）
  - 不再查 PG 中不存在的 player_sessions 表
  - anchor_id 改为 anchor_code
"""

import html
import json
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
    使用 PG referral_h5_tokens 表（referral_service 自己管理的 token）。
    不依赖 SQLite play_sessions 表。
    """
    if not token:
        raise HTTPException(status_code=401, detail="缺少 token 参数")

    svc = ReferralService(db)
    player = await svc.verify_h5_token(token)

    if not player:
        raise HTTPException(status_code=401, detail="token 无效或已过期")

    return player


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
    balance = await svc.get_player_balance(player["uuid"])

    # 获取推广配置
    config_data = {"enabled": False, "referral_reward_percent": 0}
    anchor_code = player.get("anchor_code", "")
    if anchor_code:
        config = await svc.get_referral_config(anchor_code)
        config_data = {
            "enabled": config["enabled"],
            "referral_reward_percent": int(
                config["referral_reward_rate"] * 100
            ),
        }

    # 获取最近奖励流水
    rewards = await svc.get_player_rewards(
        player["uuid"], page=1, page_size=20
    )

    # 获取被邀请人列表
    referees = await svc.get_player_referees(
        player["uuid"], page=1, page_size=10
    )

    # 读取 HTML 模板
    template_path = TEMPLATE_DIR / "referral_center.html"
    if not template_path.exists():
        raise HTTPException(
            status_code=500, detail="推广中心页面模板不存在"
        )

    html_content = template_path.read_text(encoding="utf-8")

    # 安全替换模板变量（XSS 防护）
    # 文本内容: html.escape 防止 HTML 注入
    # JS 中的值: _js_safe() 用 json.dumps + 替换 </ 防止 script 标签闭合注入
    player_name = player.get("name") or f"玩家{player['uuid'][-6:]}"

    def _js_safe(val):
        """将值转为安全的 JS 字面量（防 HTML 注入 + JS 注入）"""
        s = json.dumps(val, ensure_ascii=False)
        # 防止 </script> 闭合注入: 将 </ 替换为 <\/
        return s.replace("</", r"<\/")

    replacements = {
        # 文本内容 — HTML 转义
        "{{PLAYER_NAME}}": html.escape(player_name),
        "{{INVITE_CODE}}": html.escape(player.get("invite_code", "") or "暂无"),
        "{{BALANCE}}": html.escape(balance["balance"]),
        "{{TOTAL_EARNED}}": html.escape(balance["total_earned"]),
        "{{REFEREE_COUNT}}": html.escape(str(balance["referee_count"])),
        "{{REWARD_PERCENT}}": html.escape(
            str(config_data["referral_reward_percent"])
        ),
        # JS 中的值 — json.dumps + </ 转义
        "{{REWARD_ENABLED}}": _js_safe(config_data["enabled"]),
        "{{REWARDS_DATA}}": _js_safe(rewards["items"]),
        "{{REFEREES_DATA}}": _js_safe(referees["items"]),
        # Token 在 JS 字符串中 — json.dumps 会加引号并转义
        '"{{TOKEN}}"': _js_safe(token),
        # API 基础地址
        '"{{API_BASE}}"': _js_safe(
            str(request.base_url).rstrip("/")
        ),
    }

    for key, value in replacements.items():
        html_content = html_content.replace(key, str(value))

    return HTMLResponse(content=html_content)


@router.get(
    "/referral-token",
    summary="获取 H5 推广中心 token",
    description="游戏客户端调用，为玩家生成 H5 页面访问 token",
)
async def get_referral_token(
    uuid: str = Query(..., description="玩家 UUID"),
    name: str = Query("", description="玩家名称"),
    anchor: str = Query("", description="主播 code"),
    db=Depends(get_db),
):
    """
    为玩家生成 H5 推广中心的访问 token。

    游戏客户端（Java 层）在打开推广中心 WebView 前调用此接口获取 token，
    然后拼接 URL: /h5/referral-center?token=xxx

    参数来自游戏客户端已知的玩家信息。
    """
    if not uuid or uuid == "MMID-UNKNOWN":
        raise HTTPException(status_code=400, detail="无效的玩家 UUID")

    svc = ReferralService(db)
    token = await svc.create_h5_token(
        player_uuid=uuid,
        player_name=name,
        anchor_code=anchor.strip().upper() if anchor else "",
        expire_hours=24,
    )

    return {
        "success": True,
        "token": token,
        "url": f"/h5/referral-center?token={token}",
    }
