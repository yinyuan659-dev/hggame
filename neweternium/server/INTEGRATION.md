# 推广充值奖励 - 集成部署指南

## 一、文件部署位置

```
/root/eternium_server/
  sql/001_referral_reward.sql          # SQL 迁移
  services/referral_service.py         # 核心业务逻辑
  services/referral_mail_task.py       # 邮件定时任务
  routers/admin_referral.py            # Admin API
  routers/player_referral.py           # 玩家 API
  routers/h5_referral.py               # H5 页面路由
  templates/referral_center.html       # H5 页面模板
```

## 二、数据库迁移

```bash
# 执行 SQL 迁移
docker exec -i eternium-pg psql -U eternium eternium < /root/eternium_server/sql/001_referral_reward.sql

# 验证
docker exec eternium-pg psql -U eternium eternium -c "\d referral_rewards"
docker exec eternium-pg psql -U eternium eternium -c "\d referral_balances"
docker exec eternium-pg psql -U eternium eternium -c "\d referral_mail_queue"
docker exec eternium-pg psql -U eternium eternium -c "SELECT column_name, data_type, column_default FROM information_schema.columns WHERE table_name='anchors' AND column_name='referral_reward_rate';"
```

## 三、注册路由 (main.py)

在 `/root/eternium_server/main.py` 中添加:

```python
# === 推广充值奖励 ===
from routers.admin_referral import router as admin_referral_router
from routers.player_referral import router as player_referral_router
from routers.h5_referral import router as h5_referral_router

app.include_router(admin_referral_router)
app.include_router(player_referral_router)
app.include_router(h5_referral_router)
```

## 四、注册邮件定时任务 (main.py)

在 `main.py` 的 app 创建之后、路由注册之后添加:

```python
# === 推广奖励邮件定时任务 ===
from services.referral_mail_task import setup_referral_mail_task
setup_referral_mail_task(app, db_pool)
```

其中 `db_pool` 是你现有的 asyncpg 连接池实例。

## 五、在支付回调中集成推广返现

在现有的支付成功回调函数中（通常在 `routers/payment.py` 或 `services/payment_service.py`），
在充值到账逻辑执行完成后，添加推广返现调用:

```python
# 在支付成功处理函数中，充值到账之后添加:

from services.referral_service import ReferralService
from decimal import Decimal

# ... 现有的充值到账逻辑 ...

# === 推广返现（不影响主流程） ===
try:
    referral_svc = ReferralService(db)  # db 是当前的 asyncpg 连接池
    await referral_svc.process_referral_reward(
        referee_player_id=player_id,      # 充值的玩家 ID
        order_id=order_id,                # 充值订单号
        recharge_amount=Decimal(str(amount)),  # 充值金额
        anchor_id=anchor_id,              # 该玩家所属的主播 ID
    )
except Exception:
    # 推广返现失败不影响支付主流程
    import logging
    logging.getLogger("payment").exception("推广返现处理异常（不影响支付）")
```

**关键注意**: `process_referral_reward` 内部已经有完整的异常处理，
不会抛出异常，但外层再包一次 try/except 双重保险。

## 六、在退款中集成撤销

如果有退款逻辑，在退款成功后添加:

```python
# 退款成功后
try:
    referral_svc = ReferralService(db)
    await referral_svc.handle_referral_refund(order_id=order_id)
except Exception:
    import logging
    logging.getLogger("payment").exception("撤销推广奖励异常（不影响退款）")
```

## 七、创建 templates 目录

```bash
mkdir -p /root/eternium_server/templates
cp referral_center.html /root/eternium_server/templates/
```

## 八、确保 player_mails 表存在

推广邮件通过 `player_mails` 表发送游戏内邮件。
如果该表不存在，需要先创建:

```sql
CREATE TABLE IF NOT EXISTS player_mails (
    id          BIGSERIAL PRIMARY KEY,
    player_id   BIGINT NOT NULL,
    sender      VARCHAR(50) NOT NULL DEFAULT 'system',
    title       VARCHAR(200) NOT NULL,
    body        TEXT NOT NULL,
    gem_reward  INTEGER NOT NULL DEFAULT 0,
    is_read     BOOLEAN NOT NULL DEFAULT FALSE,
    created_at  TIMESTAMP WITH TIME ZONE NOT NULL DEFAULT NOW()
);
CREATE INDEX IF NOT EXISTS idx_player_mails_player
    ON player_mails (player_id, is_read, created_at DESC);
```

## 九、重启服务

```bash
# 方式 1: 重启容器
docker restart eternium-web

# 方式 2: 在容器内重载
docker exec eternium-web kill -HUP 1
```

## 十、验证 API

```bash
# 1. 查看所有主播的推广配置
curl -s https://gamemm.scddcx.com/admin/referral/anchors \
  -H "Authorization: Bearer <admin_token>" | python3 -m json.tool

# 2. 设置主播 1 的推广奖励比例为 20%
curl -s -X POST https://gamemm.scddcx.com/admin/referral/config/1 \
  -H "Authorization: Bearer <admin_token>" \
  -H "Content-Type: application/json" \
  -d '{"referral_reward_rate": "0.20"}' | python3 -m json.tool

# 3. 查看推广统计
curl -s https://gamemm.scddcx.com/admin/referral/stats \
  -H "Authorization: Bearer <admin_token>" | python3 -m json.tool

# 4. 查看推广流水
curl -s https://gamemm.scddcx.com/admin/referral/rewards \
  -H "Authorization: Bearer <admin_token>" | python3 -m json.tool

# 5. 测试 H5 页面
# 在浏览器中打开: https://gamemm.scddcx.com/h5/referral-center?token=<player_token>
```

## 十一、APK 注入（Smali）

```bash
# 1. 反编译 APK
apktool d Eternium_T001.apk -o Eternium_T001

# 2. 执行推广中心注入
python3 patch_referral_button.py ./Eternium_T001/

# 3. 重新打包
apktool b Eternium_T001 -o Eternium_T001_referral.apk

# 4. 签名
jarsigner -verbose -sigalg SHA1withRSA -digestalg SHA1 \
  -keystore your.keystore Eternium_T001_referral.apk alias_name
```

## 十二、业务逻辑总结

```
玩家 A 邀请玩家 B（游戏内邀请码，invited_by 字段）
     |
     v
玩家 B 在主播 X 的包下充值 100 元
     |
     v
支付回调 -> process_referral_reward()
     |
     v
检查: 主播 X 的 referral_reward_rate = 0.20 (20%)
     |
     v
计算: 奖励 = 100 * 0.20 = 20 钻石
     |
     v
事务内:
  1. 插入 referral_rewards 流水
  2. 更新 referral_balances 余额
  3. 插入 referral_mail_queue 邮件
     |
     v
定时任务(30秒间隔):
  1. 读取 pending 邮件
  2. 插入 player_mails 游戏内邮件
  3. 给玩家 A 加 20 钻石
  4. 标记邮件为 sent

主播分成不变（如30元），平台少赚20元（从70变50）
如果 referral_reward_rate = 0，不返现（默认）
```

## 十三、admin 后台前端集成

在现有的 admin 后台页面中，主播管理表格添加一列 "推广奖励比例"：
- 显示当前比例（如 "20%"）
- 点击可编辑，输入 0~100 的整数
- 保存时调用 POST /admin/referral/config/{anchor_id}
- 值转换: 前端输入 20 -> 后端存 0.20

在 admin 侧边栏添加 "推广管理" 菜单：
- 推广统计: 调用 GET /admin/referral/stats
- 推广流水: 调用 GET /admin/referral/rewards
