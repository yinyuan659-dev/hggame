# 推广充值奖励 - 集成部署指南

## 一、文件部署位置

```
/root/eternium_server/
  sql/001_referral_reward.sql          # SQL 迁移
  services/referral_service.py         # 核心业务逻辑
  services/referral_mail_task.py       # 邮件定时任务
  services/referral_bridge.py          # 同步/异步桥接（支付回调用）
  dependencies.py                     # 依赖注入（get_db, require_admin 等）
  routers/admin_referral.py            # Admin API
  routers/player_referral.py           # 玩家 API
  routers/h5_referral.py               # H5 页面路由
  templates/referral_center.html       # H5 页面模板
```

## 二、前置依赖

### 2.1 安装 asyncpg

在 Dockerfile 或容器中安装 asyncpg:

```bash
pip install asyncpg
```

### 2.2 创建 PG 数据库连接池

在 server.py 中添加 asyncpg 连接池（如果还没有的话）:

```python
# 在 server.py 顶部导入区添加:
import asyncpg

# 在 app 创建之后添加:
PG_POOL = None
PG_DSN = os.environ.get("PG_DSN", "postgresql://eternium:eternium@eternium-pg:5432/eternium")

@app.on_event("startup")
async def _init_pg_pool():
    global PG_POOL
    PG_POOL = await asyncpg.create_pool(PG_DSN, min_size=2, max_size=10)
    log.info("PG pool created")

    # 初始化推广返现依赖
    from dependencies import set_pg_pool
    set_pg_pool(PG_POOL)

    # 初始化推广返现桥接
    from services.referral_bridge import referral_bridge_init
    referral_bridge_init(PG_POOL)

@app.on_event("shutdown")
async def _close_pg_pool():
    global PG_POOL
    if PG_POOL:
        await PG_POOL.close()
```

## 三、数据库迁移

```bash
# 执行 SQL 迁移（在 PG 中创建表）
docker exec -i eternium-pg psql -U eternium eternium < /root/eternium_server/sql/001_referral_reward.sql

# 验证
docker exec eternium-pg psql -U eternium eternium -c "\d referral_anchor_config"
docker exec eternium-pg psql -U eternium eternium -c "\d referral_rewards"
docker exec eternium-pg psql -U eternium eternium -c "\d referral_balances"
docker exec eternium-pg psql -U eternium eternium -c "\d referral_mail_queue"
docker exec eternium-pg psql -U eternium eternium -c "\d player_mails"
docker exec eternium-pg psql -U eternium eternium -c "\d referral_h5_tokens"
```

**注意**: 此迁移不会修改 SQLite 中的 anchors 表，完全独立。

## 四、注册路由 (server.py)

在 server.py 中添加路由注册（放在 app 创建之后）:

```python
# === 推广充值奖励 ===
from routers.admin_referral import router as admin_referral_router
from routers.player_referral import router as player_referral_router
from routers.h5_referral import router as h5_referral_router

app.include_router(admin_referral_router)
app.include_router(player_referral_router)
app.include_router(h5_referral_router)
```

## 五、注册邮件定时任务 (server.py)

在 server.py 的 `_init_pg_pool` startup 事件中添加:

```python
# === 推广奖励邮件定时任务 ===
from services.referral_mail_task import setup_referral_mail_task
setup_referral_mail_task(app, PG_POOL)
```

## 六、在 add_xpay.py 中集成推广返现 (重要)

### 6.1 添加 XPAY_PAID_HOOKS 机制

**位置**: add_xpay.py 的 BLOCK 变量中

在 `XPAY_ORDER_HOOKS = []` 那行的附近（约 BLOCK 中的 xpay_new_order 函数上方），添加:

```python
XPAY_PAID_HOOKS = []   # fn(order_id, db_path) after pay_mark_paid succeeds
```

### 6.2 在 _xp_confirm 中调用 PAID_HOOKS

**位置**: add_xpay.py 的 BLOCK 变量中，`_xp_confirm` 函数

找到 `_xp_confirm` 函数中这段代码:

```python
    if not pay_mark_paid(order_id, ptype or row["pay_type"] or ch["provider"], trade_no or row["trade_no"] or ""):
        return "mark_paid failed", False
    now = int(time.time())
```

在 `pay_mark_paid` 成功后、`return "paid via %s" % how, True` 之前，添加:

```python
    # === 推广返现 hook ===
    for _hook in XPAY_PAID_HOOKS:
        try:
            _hook(order_id, DB)
        except Exception as _ex:
            log.warning("XPAY paid hook %s failed: %s", getattr(_hook, "__name__", _hook), _ex)
```

完整修改后的 `_xp_confirm` 函数关键部分应该是:

```python
def _xp_confirm(c, ch, order_id, money, ptype, trade_no, api_trade_no, how):
    """Checks shared by notify and query. Returns (verdict, acked)."""
    row = _xp_one(c, "SELECT * FROM pay_orders WHERE order_id=?", (order_id,))
    if not row:
        return "order not found", False
    try:
        if _xp_cents(money) != _xp_cents(row["amount"]):
            xpay_alert("error", "amount_mismatch", ch["id"], "订单 %s 金额不一致:平台 %s,订单 %s(%s)"
                       % (order_id, money, row["amount"], how), c)
            return "amount mismatch %s != %s" % (money, row["amount"]), False
    except (TypeError, ValueError):
        return "bad money %r" % money, False
    if row["status"] in ("paid", "delivered"):
        return "already %s" % row["status"], True
    if row["status"] != "created":
        return "status %s" % row["status"], False
    if row["channel_id"] and int(row["channel_id"]) != int(ch["id"]):
        log.warning("XPAY order=%s paid on channel %s but created on %s", order_id, ch["id"], row["channel_id"])
    if not pay_mark_paid(order_id, ptype or row["pay_type"] or ch["provider"], trade_no or row["trade_no"] or ""):
        return "mark_paid failed", False
    # === 推广返现 hook (在 pay_mark_paid 成功后调用) ===
    for _hook in XPAY_PAID_HOOKS:
        try:
            _hook(order_id, DB)
        except Exception as _ex:
            log.warning("XPAY paid hook %s failed: %s", getattr(_hook, "__name__", _hook), _ex)
    now = int(time.time())
    c.execute("UPDATE pay_orders SET channel_id=?, api_trade_no=?, paid_amount=?, notify_at=COALESCE(notify_at, ?) "
              "WHERE order_id=?", (ch["id"], api_trade_no or "", float(money), now if how != "query" else None, order_id))
    c.execute("UPDATE pay_channels SET last_ok_at=? WHERE id=?", (now, ch["id"]))
    c.commit()
    log.info("XPAY paid order=%s ch=%s money=%s trade_no=%s via %s", order_id, ch["id"], money, trade_no, how)
    return "paid via %s" % how, True
```

### 6.3 注册推广返现 hook

**位置**: 在 add_xpay.py BLOCK 末尾（`xpay_start_bg()` 之前），或者在 server.py 的 startup 中

方式 A - 在 add_xpay.py BLOCK 末尾添加:

```python
# === 推广返现桥接 ===
try:
    from services.referral_bridge import referral_on_paid
    if referral_on_paid not in XPAY_PAID_HOOKS:
        XPAY_PAID_HOOKS.append(referral_on_paid)
    log.info("XPAY referral paid hook registered")
except ImportError:
    log.info("XPAY referral_bridge not found, skipping")
```

方式 B - 在 server.py startup 事件中添加:

```python
# === 注册推广返现 hook ===
from services.referral_bridge import referral_on_paid
if referral_on_paid not in XPAY_PAID_HOOKS:
    XPAY_PAID_HOOKS.append(referral_on_paid)
```

**推荐方式 A**，因为它跟 XPAY_ORDER_HOOKS 的注册方式一致。

### 6.4 也要处理 simulate 支付

**位置**: add_xpay.py BLOCK 中的 `xpay_api_simulate` 函数

在 `pay_mark_paid` 成功后添加同样的 hook 调用:

```python
async def xpay_api_simulate(request: Request):
    if not xpay_simulate_on():
        return JSONResponse({"ok": False, "error": "simulate disabled"}, status_code=403)
    body = await _pay_json(request)
    order_id = str(body.get("order_id") or "")
    if not pay_mark_paid(order_id, "simulate"):
        return JSONResponse({"ok": False, "error": "order not payable"}, status_code=400)
    # === 推广返现 hook ===
    for _hook in XPAY_PAID_HOOKS:
        try:
            _hook(order_id, DB)
        except Exception as _ex:
            log.warning("XPAY paid hook %s failed: %s", getattr(_hook, "__name__", _hook), _ex)
    return JSONResponse({"ok": True})
```

## 七、创建 templates 目录

```bash
mkdir -p /root/eternium_server/templates
cp referral_center.html /root/eternium_server/templates/
```

## 八、确保 PG 中有 players 表

推广返现需要查询 PG `players` 表中的 `invited_by` 字段。
如果该表不存在，需要先创建:

```sql
-- 在 PG 中创建 players 表（如果不存在）
CREATE TABLE IF NOT EXISTS players (
    uuid        VARCHAR(128) PRIMARY KEY,
    name        VARCHAR(200),
    invited_by  VARCHAR(128),
    created_at  TIMESTAMP WITH TIME ZONE NOT NULL DEFAULT NOW()
);

CREATE INDEX IF NOT EXISTS idx_players_invited_by
    ON players (invited_by)
    WHERE invited_by IS NOT NULL;
```

**注意**: 如果 players 表已存在但没有 `invited_by` 字段:

```sql
ALTER TABLE players ADD COLUMN IF NOT EXISTS invited_by VARCHAR(128);
```

## 九、重启服务

```bash
# 1. 重新 patch server.py（如果修改了 add_xpay.py）
python3 add_xpay.py --upgrade

# 2. 重启容器
rm -rf __pycache__ && docker restart eternium

# 或者只重启 web 容器（如果是分开部署）
docker restart eternium-web
```

## 十、验证 API

```bash
# 1. 设置主播 T001 的推广奖励比例为 20%
curl -s -X POST https://gamemm.scddcx.com/admin/referral/config/T001 \
  -H "Content-Type: application/json" \
  -b "admin_session=xxx" \
  -d '{"referral_reward_rate": "0.20", "anchor_name": "测试主播"}' | python3 -m json.tool

# 2. 查看主播推广配置
curl -s https://gamemm.scddcx.com/admin/referral/config/T001 \
  -b "admin_session=xxx" | python3 -m json.tool

# 3. 查看所有已配置的主播
curl -s https://gamemm.scddcx.com/admin/referral/anchors \
  -b "admin_session=xxx" | python3 -m json.tool

# 4. 查看推广统计
curl -s https://gamemm.scddcx.com/admin/referral/stats \
  -b "admin_session=xxx" | python3 -m json.tool

# 5. 查看推广流水
curl -s https://gamemm.scddcx.com/admin/referral/rewards \
  -b "admin_session=xxx" | python3 -m json.tool

# 6. 获取 H5 token
curl -s "https://gamemm.scddcx.com/h5/referral-token?uuid=MMID-xxx&name=test&anchor=T001" \
  | python3 -m json.tool

# 7. 测试 H5 页面（用上一步返回的 token）
# 在浏览器中打开: https://gamemm.scddcx.com/h5/referral-center?token=ref_xxx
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

## 十二、架构说明

### 数据流

```
支付回调 (_xp_confirm, 同步, 线程池中)
    |
    v
pay_mark_paid() 成功
    |
    v
XPAY_PAID_HOOKS -> referral_on_paid() (同步入口)
    |
    v
从 SQLite pay_orders 读取: order_id, uuid, amount, anchor
    |
    v
asyncio.run_coroutine_threadsafe() -> event loop
    |
    v
referral_service.process_referral_reward() (异步, PG)
    |
    v
事务内:
  1. 检查 referral_anchor_config 中主播是否开启推广奖励
  2. 查 PG players.invited_by 获取邀请人 uuid
  3. 计算奖励金额 = 充值金额 * 推广比例
  4. 插入 referral_rewards 流水（order_id 唯一约束保证幂等）
  5. 更新 referral_balances 余额
  6. 插入 referral_mail_queue 邮件队列
    |
    v
定时任务 (30秒间隔):
  1. SELECT FOR UPDATE SKIP LOCKED 获取待发送邮件
  2. 插入 player_mails（唯一约束防重复发放）
  3. 标记 referral_mail_queue 为 sent
```

### 数据库分布

```
SQLite (eternium.db):
  - profiles     玩家存档
  - pay_orders   支付订单
  - anchors      主播信息
  - play_sessions 游戏 session
  - player_anchor 玩家-主播绑定

PostgreSQL (eternium):
  - players                 玩家基础信息 (uuid, invited_by)
  - referral_anchor_config  推广奖励主播配置 (anchor_code -> rate)
  - referral_rewards        推广奖励流水
  - referral_balances       推广奖励余额
  - referral_mail_queue     推广邮件队列
  - player_mails            游戏内邮件
  - referral_h5_tokens      H5 页面访问 token
```

### 关键设计

1. **SQLite/PG 分离**: 支付系统 (pay_orders, anchors) 在 SQLite，推广奖励系统在 PG。
   通过 referral_bridge.py 从 SQLite 读订单信息，然后在 PG 中处理推广逻辑。

2. **anchor_code 关联**: 不直接查 SQLite anchors 表，而是在 PG 中创建
   referral_anchor_config 表，用 anchor_code (如 "T001") 作为主键。
   管理员通过 admin API 设置各主播的推广比例。

3. **同步/异步桥接**: _xp_confirm 是同步函数（在线程池中），通过
   asyncio.run_coroutine_threadsafe() 将推广处理提交到 event loop。
   fire-and-forget 模式，不阻塞支付流程。

4. **H5 token 独立管理**: 不依赖 SQLite play_sessions，在 PG 中有独立的
   referral_h5_tokens 表。游戏客户端在打开推广中心前调用 /h5/referral-token 获取 token。

5. **幂等与防重复**: order_id 唯一约束保证不重复发放奖励；
   player_mails 的 source+source_id 唯一约束防止邮件重复发送。

## 十三、admin 后台前端集成

在现有的 admin 后台页面中，主播管理表格添加一列 "推广奖励比例":
- 显示当前比例（如 "20%"）
- 点击可编辑，输入 0~100 的整数
- 保存时调用 POST /admin/referral/config/{anchor_code}
- 值转换: 前端输入 20 -> 后端存 0.20

在 admin 侧边栏添加 "推广管理" 菜单:
- 推广统计: 调用 GET /admin/referral/stats
- 推广流水: 调用 GET /admin/referral/rewards
