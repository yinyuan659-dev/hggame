# 09 - 私服游戏内支付对接

> 状态（2026-12-17）：**已打通**。模拟器上端到端验证通过：点购买 → 弹出我们的支付页 → 付款 → 服务器校验订单 → 宝石进 Vault。
> 价格由服务器统一管理，admin 后台可改。真机请用最新包复测一次。
> 待办：接入真实支付宝/微信，上线前关闭模拟支付（见第 9 节）。

---

## 1. 完整流程

```
玩家点购买
  │
  ├─ 引擎 → s3eAndroidGooglePlayBillingRequestProductInformation(skus)
  │     PrivSrvCatalogTask（后台线程）GET https://gamemm.scddcx.com/pay/api/catalog.txt
  │     → 拿不到就用包内置价目表 → LIST_PRODUCTS_CALLBACK（商店显示 ¥ 价格）
  │
  ├─ 引擎 → s3eAndroidGooglePlayBillingRequestPurchase(sku, flag, payload)
  │     启动 PaymentActivity（全屏 WebView）
  │     https://gamemm.scddcx.com/pay?sku=<sku>&payload=<开发者载荷，含玩家 UUID>
  │
  ├─ 支付页 pay_page.html
  │     GET  /pay/api/catalog          显示名称/价格
  │     POST /pay/api/create           服务器建单（状态 created，金额取服务器价目表）
  │     付款成功后：
  │       测试：POST /pay/api/simulate  → 标记 paid
  │       正式：支付宝/微信异步通知验签 → pay_mark_paid(订单号, 渠道, 交易号)
  │     JS: PrivSrvBridge.onPaymentSuccess(sku, 订单号)
  │
  ├─ PaymentActivity.completePurchase → 构造 S3eBillingPurchase
  │     （OrderID=订单号，PurchaseToken="pstoken-"+订单号，JSON/DeveloperPayload 等）
  │     → PURCHASE_CALLBACK(0, "OK", purchase)（投递到主线程）
  │
  ├─ 引擎：收据界面（ValidationStateWidget）→ ConsumeItem → Server::validateReceipt
  │     POST /api/json/v3  method=createOrder
  │
  ├─ 服务器 h_createOrder：在请求所有字段里找订单号（PS + 10 位时间戳 + 8 位十六进制）
  │     订单存在 + 已付款 + SKU 一致 + 玩家一致 + 未发过货 → is_valid=true，标记 delivered
  │     否则 is_valid=false（日志写明原因）
  │
  └─ 客户端收到 createOrderRes{is_valid:true} → 商品进 PurchaseVault → 玩家在 Vault 领取
       （发多少宝石由客户端按商品 ID 从游戏数据决定，服务器不参与）
```

取消支付（返回键 / 取消按钮）：PaymentActivity.onDestroy 回 `PURCHASE_CALLBACK(1, "User canceled", null)`，游戏不会卡在购买中。

---

## 2. 关键结论与踩过的坑（改代码前必读）

1. **计费 Java 类必须和原版契约完全一致。** `libs3eAndroidGooglePlayBilling.so` 用 JNI 按名字和签名查找，有一个对不上，整个计费模块就判定不可用，游戏提示 `IwBilling not available`，商品不显示。
   - 全部是**实例方法**（不是 static）：
     - `<init>()V`
     - `s3eAndroidGooglePlayBillingStart(Ljava/lang/String;)I`（返回 0）
     - `s3eAndroidGooglePlayBillingStop()V`
     - `s3eAndroidGooglePlayBillingIsSupported()I`（**0 = 支持**）
     - `s3eAndroidGooglePlayBillingRequestProductInformation([Ljava/lang/String;[Ljava/lang/String;)V`
     - `s3eAndroidGooglePlayBillingRequestPurchase(Ljava/lang/String;ZLjava/lang/String;)V`
     - `s3eAndroidGooglePlayBillingRequestPurchaseWithoutType(Ljava/lang/String;Ljava/lang/String;)V`
     - `s3eAndroidGooglePlayBillingConsumeItem(Ljava/lang/String;)V`
     - `s3eAndroidGooglePlayBillingRestoreTransactions()V`
   - `S3eBillingItemInfo` 字段（全部 String）：`m_ProductID`（**大写 D**）、`m_Title`、`m_Description`、`m_Price`、`m_PriceMicros`（**String，不是 long**）、`m_Type`、`m_CurrencyCode`
   - `S3eBillingPurchase` 字段：`m_ProductId`（**小写 d**）、`m_OrderID`、`m_PackageID`、`m_PurchaseToken`、`m_PurchaseState`(I，0=已购买)、`m_PurchaseTime`(J)、`m_DeveloperPayload`、`m_JSON`、`m_Signature`
   - native 回调签名：
     ```
     native_LIST_PRODUCTS_CALLBACK (ILjava/lang/String;[L...$S3eBillingItemInfo;)V
     native_PURCHASE_CALLBACK      (ILjava/lang/String;L...$S3eBillingPurchase;)V   单个对象，不是数组
     native_CONSUME_CALLBACK       (ILjava/lang/String;)V
     native_RESTORE_CALLBACK       (ILjava/lang/String;[L...$S3eBillingPurchase;)V
     ```
   - 回调一律投递到主线程，`msg` 不要传 null（传 "OK"）。

2. **不能删 `s3eAndroidGooglePlayBilling/util/` 目录。** 里面的 `util/HCL/*` 是混淆后的公共类，`LoaderGL`、Firebase、androidx、kotlin 等 33 个类都会用到。删了启动即 `NoClassDefFoundError util/HCL/fEXdq` → SIGSEGV 闪退。

3. **状态服务器地址必须改成私服（最隐蔽的坑）。** 游戏启动时先请求状态服务器（`getSystemStatus`），并用响应里 `config.server_URL` **覆盖**游戏服务器地址（`MFClient::onSystemStatusReceived`，`libAPP+0x404860`）。旧包里 `https://status.mm.makingfun.com/fun/api/json/v2` 没改，官方状态服务器下发 `android-mm.makingfun.com`，游戏把 createOrder 等请求切到官方 → 我们服务器收不到 → 游戏提示"无法连接验证服务器"。
   - 现在 `patch_billing.py` 第 [5b] 步会把 arm64 和 v7a 两份 `libAPPmageandminions.so` 里的这个地址改成 `https://gamemm.scddcx.com/fun/api/json/v2`（就地替换、空字节补齐，文件大小不变）。
   - 服务器 `/fun/api/json/v2` 已返回 `systemStatusRes`，`server_URL = https://gamemm.scddcx.com/api/json/v3`。
   - 排查方法：用 frida 挂 `trace_net.js`，看是否还有 `android-mm.makingfun.com` 的 DNS 查询。

4. **"无法连接验证服务器"的含义。** 收据界面是个状态机（`ValidationStateWidget`，状态字段 `+0x3e8`）：1=等待 → 3=验证中 → 6=无法连接。createOrder 的响应 `_t` 不等于 `createOrderRes`（包括请求根本没到服务器、网络错误）时就进状态 6。

5. **pairip 在我们的包里已经失效。** 没有 `libpairipcore.so`，Manifest 的 `<application>` 也没挂 `com.pairip.application.Application`，签名校验、许可证检查都不会执行。重打包、模拟器、frida 都不受影响。

6. **服务器路由顺序。** `server.py` 里有 `@app.get("/{path:path}")` 兜底路由，`/pay` 必须注册在它前面，否则 404。admin 路由也有 `/admin/{path}` 兜底，价格管理的 `/admin/prices`、`/admin/api/prices` 由补丁挪到路由表最前面。

7. **createOrder 实际请求字段**（抓包确认）：`UUID`、`OS`、`orgData{DeveloperPayload, JSON, OrderID, PackageID, PurchaseState, PurchaseTime, PurchaseToken, Signature}`、`payload`、`priceUSDCents`（游戏自带美元价，只用于统计）、`product_id`、`product_name`、`product_description`、`purchase_token`、`receipt_data`（订单号的 base64）、`store="Android"`。

---

## 3. 文件清单

| 文件 | 作用 |
|---|---|
| `scripts/patch_billing.py` | 打包脚本：反编译 → 替换计费 smali（7 个文件）→ 注册 PaymentActivity → 改 .so 里的状态服务器地址 → 重打包签名 |
| `scripts/dz.py` | 解包游戏数据 `assets/MageAndMinions.dz`（DTRZ 格式 + LZMA + kdata 解密） |
| `server/pay_page.html` | 支付页（WebView 加载），目前只有"模拟支付成功"按钮 |
| `server/add_pay_route.py` | 服务器补丁 1：`/pay` 支付页路由 |
| `server/add_create_order.py` | 服务器补丁 2：订单表 `pay_orders`、`/pay/api/*`、`createOrder` 订单校验 |
| `server/add_pricing.py` | 服务器补丁 3：商品价格表 `pay_products`、价目表接口、`/admin/prices` 价格管理页 |
| `server/catalog_seed.json` | 价格表初始数据（44 个商品，来自游戏数据） |
| `server/server.py` | 线上正在跑的版本（已打完上述三个补丁） |

生成的 smali（在 `com/ideaworks3d/marmalade/s3eAndroidGooglePlayBilling/` 下）：

- `s3eAndroidGooglePlayBilling.smali`：主类
- `$S3eBillingItemInfo.smali` / `$S3eBillingPurchase.smali`：数据类
- `PaymentActivity.smali` / `PaymentBridge.smali`：支付 WebView 和 JS 桥（JS 对象名 `PrivSrvBridge`）
- `PrivSrvCallbackTask.smali`：主线程回调投递
- `PrivSrvCatalogTask.smali`：后台拉价目表

日志 tag：`PrivSrvBilling`。

---

## 4. 服务器接口与数据

| 接口 | 说明 |
|---|---|
| `GET /pay?sku=&payload=` | 支付页 |
| `GET /pay/api/catalog` | 价目表 JSON（支付页用） |
| `GET /pay/api/catalog.txt` | 价目表，每行 `sku\t名称\t说明\t¥30\t30000000\tCNY`（游戏客户端用） |
| `POST /pay/api/create {sku, payload}` | 建单，返回 `order_id`、`amount` |
| `POST /pay/api/simulate {order_id}` | **测试用**，把订单标为已付款 |
| `GET /pay/api/status?order_id=` | 查订单状态 |
| `POST /api/json/v3` `createOrder` | 游戏校验收据 |
| `POST /fun/api/json/v2` `getSystemStatus` | 状态服务器，下发 `server_URL` |
| `GET /admin/prices` | 价格管理页（先在 `/admin` 登录） |
| `GET/POST /admin/api/prices` | 价格列表 / 修改 `{sku, price_cny, enabled, title}` |

SQLite（`eternium.db`）：

- `pay_orders`：`order_id, sku, uuid, payload_id, amount, status(created→paid→delivered), channel, trade_no, created_at, paid_at, delivered_at`
- `pay_products`：`sku, title, title_en, description, price_usd, price_cny, enabled, sort, updated_at`

容器环境变量：

- `PAY_ALLOW_SIMULATE=1`（默认）：允许模拟支付。**上线前必须设为 0。**
- `PAY_VERIFY=strict`（默认）：严格查订单；`off` 时所有 createOrder 都放行，只用于调试。

日志（`requests.log`）：`PAY create` / `PAY mark_paid` / `createOrder VALID|REJECTED (原因)` / `PAY admin price update`。`raw.log` 里有 `STATUS v2 method='getSystemStatus'`。

---

## 5. 价格管理

- 唯一来源：服务器 `pay_products` 表。游戏商店、支付页、实际扣款都读它。
- 改价：登录 `https://gamemm.scddcx.com/admin` → 打开 `https://gamemm.scddcx.com/admin/prices`，可改售价、名称、上下架。
- 生效：下一笔订单立即按新价收费；游戏商店显示的价格在下次进商店 / 重启游戏后更新。
- 客户端拉价目表失败时，使用打包时内置的价目表（`catalog_seed.json` 的内容）。改了默认价想同步到内置表，需要重新打包。
- 默认价按苹果中国区价格档：$0.99→¥6、$1.99→¥12、$2.99→¥18、$3.99→¥25、$4.99→¥30、$9.99→¥68、$12.99→¥88、$14.99→¥98、$19.99→¥128、$24.99→¥168、$29.99→¥198、$49.99→¥328、$69.99→¥448、$99.99→¥648。

---

## 6. 商品数据（来自游戏本体）

数据来源：`assets/MageAndMinions.dz` 里的 `store/store.json`（商品）、`metagame/offers.json`（礼包触发规则）、`langs/zh-s/store.lang`（中文名）。

```bash
cd ~/aiqipai/otc/hhgame
python3 neweternium/scripts/dz.py list _billing_patch_work/decompiled/assets/MageAndMinions.dz "store|offer"
python3 neweternium/scripts/dz.py extract _billing_patch_work/decompiled/assets/MageAndMinions.dz "^store/store\.json$" game_data
```

格式备忘：DTRZ 归档；文件条目 = u16 目录号 + 块号列表（0xFFFF 结尾）；数据块是 LZMA-alone（`5d 00 00 ...`）；解压后是 `kdata1002` 加密：跳过 10 字节头，`out[i] = in[i] ^ KEY[i % 134] ^ ((i + 13) % 255)`，KEY 在 `libAPPmageandminions.so` 的 `0xc7ac30`（`dz.py` 里已内置）。

主要真钱商品（`rmStore=true`）：

| SKU | 内容 | 原价 | 默认售价 |
|---|---|---|---|
| gempack_5 | 500 宝石 | $4.99 | ¥30 |
| gempack_10 | 1,200 宝石 | $9.99 | ¥68 |
| gempack_20 | 2,600 宝石 | $19.99 | ¥128 |
| gempack_50 | 7,500 宝石 | $49.99 | ¥328 |
| gempack_100 | 17,000 宝石 | $99.99 | ¥648 |
| monthly_gems / shrine_of_the_oracle | 每天 100 宝石 × 30 天 | $4.99 | ¥30 |
| cosmetic_points_pack_1~4 | 500 / 1,100 / 2,300 / 6,000 装扮点数 | $4.99 / 9.99 / 19.99 / 49.99 | ¥30 / 68 / 128 / 328 |

另有 33 个礼包类商品（`event_pack_*`、`stormblade`、`stormgun`、`nbp2`、`mastercraftersbounty` 等），完整列表见 `catalog_seed.json` 或 `/admin/prices`。

**注意：每档实际发多少宝石由游戏数据决定，我们只能改价格和显示名。**

---

## 7. offers（礼包弹出）

- 本地 `offers.json` 的礼包按条件触发，主要是英雄等级区间（如 5-7 级新手礼包、每 5 级一档成长礼包），已确认和等级有关，私服里正常。
- 官方还会通过 `getGameEvents` 下发在线活动（如 `war_supplies_*`、赛季活动）及其礼包。私服 `getGameEvents` 返回空，**决定不接入**，保持简单。

---

## 8. 打包与部署

### 打包客户端

```bash
cd ~/aiqipai/otc/hhgame/neweternium/scripts
python3 patch_billing.py ~/aiqipai/otc/hhgame/Eternium_1.50.31_privsrv_universal.apk
# 产出 ~/aiqipai/otc/hhgame/Eternium_1.50.31_privsrv_universal_billing.apk（约 540MB）
```

- 输入必须是**原始的私服底包** `Eternium_1.50.31_privsrv_universal.apk`，不要拿已打过补丁的包再打。
- 输出里应看到 `[5b] ... status.mm.makingfun.com/fun/api/json/v2 -> https://gamemm.scddcx.com/fun/api/json/v2`（两行，arm64 + v7a）。
- 签名：`neweternium/android/debug.keystore`（密码 `android`，别名 `androiddebugkey`）。
- 安装：`adb install -r --no-incremental <apk>`（不加 `--no-incremental` 时，文件没传完就启动可能崩溃）。

### 部署服务器

服务器 `~/eternium_server` 不是 git 仓库，用 `scp` + 重启。线上 `server.py` 已打完三个补丁，仓库里的 `neweternium/server/server.py` 与线上一致。

新服务器从头部署的补丁顺序：

```bash
# 把 pay_page.html、catalog_seed.json、add_pay_route.py、add_create_order.py、add_pricing.py 放到 server.py 同目录
python3 add_pay_route.py
python3 add_create_order.py
python3 add_pricing.py
docker restart eternium
curl -sk https://gamemm.scddcx.com/pay/api/catalog.txt | head -3
```

- 三个脚本都会先备份 `server.py`，重复运行会跳过。
- 重启要用 `docker restart eternium`。不要在宿主机上手动跑 `run_server.py`：容器有自动重启，会抢 443 端口。
- 以后改服务器代码：在 Mac 仓库里改 → 提交 → `scp` 到服务器 → `docker restart eternium`。

---

## 9. 待办

1. **接入支付宝/微信。** 在支付页加真实支付按钮；在服务器的支付异步通知里**验签通过后**调用 `pay_mark_paid(order_id, "alipay"/"wechat", trade_no)`，后面的校验和发货流程都不用改。金额以 `pay_orders.amount` 为准（来自 `pay_products`）。
2. **上线前在容器上设置 `PAY_ALLOW_SIMULATE=0`。** 否则任何人都能调 `/pay/api/simulate` 把订单标成已付款。同时去掉支付页的"模拟支付成功"按钮。
3. 礼包类商品（`event_pack_*`、风暴礼包、精灵的交易等）付款后的发货还没测过，需要用对应等级的角色各买一次验证。
4. 用最新包在真机上复测一次完整流程。
5. `neweternium/server/probe_real_game.py` 里有官方账号的明文密码，已被 git 跟踪。如果仓库是公开的，需要改密码。

---

## 10. 调试方法

- 客户端日志：`adb logcat | grep PrivSrvBilling`。正常顺序：`BillingStart` → `RequestProductInformation` → `catalog loaded from server` → `RequestPurchase sku=…` → `PaymentActivity loading: …` → `Purchase OK …` → `ConsumeItem`。
- 服务器：`grep -E "STATUS v2|PAY |createOrder" ~/eternium_server/requests.log ~/eternium_server/raw.log | tail`
- 动态调试（模拟器，Apple 芯片 Mac）：
  - AVD `eter`（Android 14 google_apis arm64）：`~/Library/Android/sdk/emulator/emulator -avd eter -no-snapshot -gpu host`（`swiftshader_indirect` 会在 EGL 初始化时崩溃）
  - `adb -e root`，推 `frida-server-17.13.0-android-arm64` 到 `/data/local/tmp/` 后台运行
  - 游戏用 `adb -e shell am start -n com.makingfun.mageandminions/com.makingfun.mageandminions.Main` 启动（monkey 会误报 -5）
  - `frida -U -n Eternium -l trace_purchase.js`（hook 收据→createOrder 链路）、`trace_net.js`（看连了哪些域名）。两个脚本在 `hhgame/` 根目录
  - **不要在 hook 里用 `Thread.backtrace`**：这个 .so 开了 PAC 又有混淆，回溯会把进程搞崩
  - 真机没 root，frida 只能 attach 列进程，不能 spawn/注入
- 关键 native 地址（arm64 `libAPPmageandminions.so`，文件偏移 = 虚拟地址）：

  | 地址 | 函数 |
  |---|---|
  | `0x619e28` | 收据可用（Receipt available） |
  | `0x1eb698` | 收据界面发起校验 |
  | `0x62723c` | `Server::validateReceipt`（组装并发送 createOrder） |
  | `0x1eab34` | createOrder 响应处理（设置界面状态） |
  | `0x1ec04c` | 收据界面状态机（每帧） |
  | `0x404860` | `MFClient::onSystemStatusReceived`（读 `server_URL`） |
  | `0x6244e0` | 通用 RPC 发送 |

---

## 11. 单设备登录（顶号）

`server/add_single_session.py`（在 `add_create_order.py`、`add_pricing.py` 之后执行）。同一账号同时只有一台设备有效，后登录的设备顶掉先登录的。

- `startup`：服务器生成新的 `sessionID` 写进 `startupRes`，并记为该账号当前会话（表 `play_sessions`）。客户端会存下来，之后每个请求的 `body.sessionID` 都带它。
- 旧设备 `updateProfile`：回 `{"_t":"updateIgnored"}`，**不保存**。客户端弹"NEWER PROFILE FOUND：There is a newer version of your profile on the server. Please restart the game..."，按钮为 Log Out / Exit Game。
- 旧设备 `popMessages`：回空列表，邮件不出队（GM 发的宝石不会被旧设备领走后丢掉）。
- 旧设备 `createOrder`：回 `is_valid=false`，订单保持 `paid` 不发货，日志 `createOrder REJECTED ... stale session`，需要人工补发。
- 客户端自带的 `keepAlive` / `loggedOnAnotherDevice` 顶号弹窗在 1.50.31 里是死代码（没有任何地方调用），所以用 `updateIgnored` 通知旧设备。
- 环境变量 `SINGLE_SESSION=0` 时只记日志不拦截。日志关键字：`SESSION new`、`SESSION stale`。

---

## 附：已废弃的旧方案

本文档早期版本描述的 free/credits 两种模式、`/shop` H5 积分商店、"点购买直接成功"的补丁，都没有部署到线上，已被本方案取代。
