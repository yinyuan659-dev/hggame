"""
推广充值奖励 - Admin API
文件路径: /root/eternium_server/routers/admin_referral.py (宿主机)
         /app/routers/admin_referral.py (容器内)

修复:
  - anchor_id (int) 全部改为 anchor_code (str)
  - 配置存储改为 referral_anchor_config 表（PG）
  - 主播列表从 referral_anchor_config 读取，不查 SQLite anchors
"""

from decimal import Decimal, InvalidOperation
from typing import Optional

from fastapi import APIRouter, Depends, HTTPException, Query
from pydantic import BaseModel, Field

from dependencies import get_db, require_admin
from services.referral_service import ReferralService

router = APIRouter(prefix="/admin/referral", tags=["admin-referral"])


# ------------------------------------------------------------------
# 请求/响应模型
# ------------------------------------------------------------------

class SetReferralConfigRequest(BaseModel):
    """设置推广奖励比例请求"""
    referral_reward_rate: str = Field(
        ...,
        description="推广奖励比例，0~1之间，如 0.20 表示 20%",
        examples=["0.20", "0.15", "0"],
    )
    anchor_name: str = Field(
        "",
        description="主播名称（可选，仅首次设置时需要）",
    )


class SetReferralConfigResponse(BaseModel):
    """设置推广奖励比例响应"""
    success: bool
    anchor_code: str
    anchor_name: Optional[str] = None
    referral_reward_rate: str


# ------------------------------------------------------------------
# API 路由
# ------------------------------------------------------------------

@router.post(
    "/config/{anchor_code}",
    response_model=SetReferralConfigResponse,
    summary="设置主播推广奖励比例",
    description="设置某个主播的推广充值奖励比例，0 表示不启用",
)
async def set_referral_config(
    anchor_code: str,
    req: SetReferralConfigRequest,
    db=Depends(get_db),
    _admin=Depends(require_admin),
):
    """
    设置某个主播的推广奖励比例。

    - anchor_code: 主播 code（如 "T001"）
    - referral_reward_rate: 比例值，0 表示不启用，0.20 表示 20%
    """
    # 验证 anchor_code 格式
    anchor_code = anchor_code.strip().upper()
    if not anchor_code or len(anchor_code) > 10:
        raise HTTPException(
            status_code=400,
            detail="无效的主播 code",
        )

    try:
        rate = Decimal(req.referral_reward_rate)
    except (InvalidOperation, ValueError):
        raise HTTPException(
            status_code=400,
            detail="无效的比例值，必须是 0~1 之间的数字",
        )

    if rate < 0 or rate > Decimal("1"):
        raise HTTPException(
            status_code=400,
            detail="推广奖励比例必须在 0 到 1 之间",
        )

    svc = ReferralService(db)
    try:
        result = await svc.set_referral_config(
            anchor_code, rate, anchor_name=req.anchor_name
        )
    except ValueError as e:
        raise HTTPException(status_code=404, detail=str(e))

    return SetReferralConfigResponse(
        success=True,
        anchor_code=result["anchor_code"],
        anchor_name=result["anchor_name"],
        referral_reward_rate=str(result["referral_reward_rate"]),
    )


@router.get(
    "/config/{anchor_code}",
    summary="获取主播推广奖励配置",
)
async def get_referral_config(
    anchor_code: str,
    db=Depends(get_db),
    _admin=Depends(require_admin),
):
    """获取某个主播的推广奖励配置"""
    svc = ReferralService(db)
    config = await svc.get_referral_config(anchor_code.strip().upper())
    return {
        "success": True,
        "data": config,
    }


@router.get(
    "/stats",
    summary="推广统计概览",
    description="获取推广奖励的全局统计数据",
)
async def get_referral_stats(
    anchor_code: Optional[str] = Query(None, description="按主播 code 筛选"),
    db=Depends(get_db),
    _admin=Depends(require_admin),
):
    """
    获取推广统计数据。

    可选按 anchor_code 筛选特定主播的统计。
    """
    svc = ReferralService(db)
    ac = anchor_code.strip().upper() if anchor_code else None
    stats = await svc.get_admin_stats(anchor_code=ac)
    return {
        "success": True,
        "data": stats,
    }


@router.get(
    "/rewards",
    summary="推广奖励流水列表",
    description="分页查看所有推广奖励流水",
)
async def get_referral_rewards(
    page: int = Query(1, ge=1, description="页码"),
    page_size: int = Query(50, ge=1, le=200, description="每页数量"),
    anchor_code: Optional[str] = Query(None, description="按主播 code 筛选"),
    status: Optional[str] = Query(
        None,
        description="按状态筛选: pending/completed/refunded",
        pattern="^(pending|completed|refunded)$",
    ),
    db=Depends(get_db),
    _admin=Depends(require_admin),
):
    """
    获取推广奖励流水列表。

    支持按主播和状态筛选，分页展示。
    """
    svc = ReferralService(db)
    ac = anchor_code.strip().upper() if anchor_code else None
    result = await svc.get_admin_rewards_list(
        page=page,
        page_size=page_size,
        anchor_code=ac,
        status=status,
    )
    return {
        "success": True,
        "data": result,
    }


@router.get(
    "/anchors",
    summary="获取所有主播的推广配置列表",
)
async def get_all_anchor_referral_configs(
    db=Depends(get_db),
    _admin=Depends(require_admin),
):
    """获取所有已配置推广奖励的主播列表"""
    rows = await db.fetch(
        """
        SELECT
            rac.anchor_code,
            rac.anchor_name,
            rac.referral_reward_rate,
            (SELECT COUNT(DISTINCT rr.referrer_uuid)
             FROM referral_rewards rr
             WHERE rr.anchor_code = rac.anchor_code)
                AS referrer_count,
            (SELECT COALESCE(SUM(rr.reward_amount), 0)
             FROM referral_rewards rr
             WHERE rr.anchor_code = rac.anchor_code
               AND rr.status = 'completed')
                AS total_reward_amount
        FROM referral_anchor_config rac
        ORDER BY rac.anchor_code
        """
    )
    return {
        "success": True,
        "data": [
            {
                "anchor_code": r["anchor_code"],
                "anchor_name": r["anchor_name"],
                "referral_reward_rate": str(r["referral_reward_rate"]),
                "referrer_count": r["referrer_count"],
                "total_reward_amount": str(r["total_reward_amount"]),
            }
            for r in rows
        ],
    }
