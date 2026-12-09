# Eternium 协议抓取 — 成功记录与方法（雷电 LDPlayer9）

**状态：已跑通。原版从 Play 装、授权通过、游戏正常运行，MITM 解密抓到主协议 JSON。全程未重签名、未改客户端、未破解 pairip。**

## 关键结论（踩坑总结，下次直接照做）

### 1. 授权门（BILLING ERROR / 请重试）的真正原因
- pairip 的 `com.pairip.licensecheck.LicenseClient.checkLicense` 走 **Google Play Licensing (LVL)**：`https://play-fe.googleapis.com/fdfe/apps/checkLicenseServerFallback?pkgn=com.makingfun.mageandminions`。
- **不是账号登录问题，是"账号 Play 库里有没有拥有过此 app"**。adb 旁加载（sideload）= 账号没拥有 → 返回 **NOT_LICENSED** → "从 Play 获取此游戏"。
- 之前满屏"请重试/General failure" 还有两个**自己挖的坑**：
  1. 设过的全局代理没删干净：`settings delete global http_proxy` 只删便捷键，`global_http_proxy_host/port` 还在 → Finsky 走死代理 → `net::ERR_PROXY_CONNECTION_FAILED`。**要 `settings put global http_proxy :0` 或全删 + 重启**。
  2. 用 ping 判 Google 可达性是错的（Google 不回 ICMP），要用 TCP/HTTPS 测。
- **解法（不破解）**：在该 Google 账号上**从 Play 正式安装一次**（免费游戏，Play 会装 arm64 包，541MB）→ 账号拥有 → LVL 返回 LICENSED → 游戏正常跑。

### 2. frida 绕授权行不通（记录备查）
- 原版 frida 一 spawn，pairip 原生反调试立刻把进程 SIGSEGV（空脚本也崩，确认是"检测到 frida 存在"）。
- 隐身版 frida：x86_64 现成的找不到（strongR 只有 arm/arm64 且 16.x；Florida 无二进制）；手工改官方 frida 字符串会把 GObject 类型查找改坏（`backend_class == null` abort）。**放弃 frida 路线**。

### 3. 抓包架构（能抓原生栈，且不碰 Google）
Eternium 是 Marmalade/s3e **原生网络栈，不读 Android 全局 http_proxy**（实测开代理游戏直连 makingfun:443 绕过代理）。所以用**内核级重定向 + 主机 mitmproxy 反向+SNI**：

1. 主机装 mitmproxy，生成 CA。用 root 把 CA 以 **tmpfs 覆盖**方式塞进 `/system/etc/security/cacerts/`（`_install_ca_tmpfs.sh`，不 remount `/`，不会卡死）。
   - 注意：本机 `/` 在只读块设备（sda ro=1），`mount -o remount,rw /` 会**挂起卡死整个设备**，别用。
2. 主机 mitmproxy 用 **reverse + SNI 路由**（`sni_route.py` 按 SNI/Host 转到真实 makingfun 服务器），不是 transparent（Windows 不支持）：
   ```
   mitmdump --mode reverse:https://android-mm.makingfun.com@443 \
            --mode reverse:http://android-mm.makingfun.com@80 \
            --listen-host 0.0.0.0 --ssl-insecure \
            --allow-hosts "(^|\.)makingfun\.com" \
            -s sni_route.py -w capture\eternium.flows \
            --set tls_version_client_min=UNBOUNDED --set tls_version_server_min=UNBOUNDED \
            --set keep_host_header=true --set stream_large_bodies=10m
   ```
   - **必须 `tls_version_client_min=UNBOUNDED`**：游戏用老 TLS，默认会报 "cannot agree on a TLS version"。
   - `--allow-hosts makingfun`：只解密 makingfun，Google/Play 直通不碰 → 授权不受影响。
3. 设备用 **iptables DNAT 只重定向游戏 uid** 的 443/80 到主机（`_dnat.sh`，namespace 无关，比改 /etc/hosts 可靠）：
   ```
   iptables -t nat -A OUTPUT -p tcp -m owner --uid-owner <游戏uid> --dport 443 -j DNAT --to 192.168.0.102:443
   iptables -t nat -A OUTPUT -p tcp -m owner --uid-owner <游戏uid> --dport 80  -j DNAT --to 192.168.0.102:80
   ```
   - 游戏 uid 每次重装会变，用 `dumpsys package com.makingfun.mageandminions | grep userId` 查。
   - 只重定向游戏 uid → Google 授权（gms/vending 其它 uid）完全不受影响。

## 协议结构（已解密）

- 主 API：`POST https://android-mm.makingfun.com/api/json/v3`
- 请求头：`userIdentifier: MMID-xxxx`（账号标识）、`checksum: <每请求校验>`、`clientVersion: 1.50.31`、`User-Agent: S3E/ANDROID/<device>/4.40.0`
- Content-Type：`application/x-www-form-urlencoded`（body = `json=<urlencoded JSON>`）或 `application/zlib`（zlib 压缩的 JSON，用于大包如 updateProfile）
- 信封：
  ```json
  {"_t":"mfmessage","body":{"_t":"<方法>","data":{...},"sessionID":"..."},"header":{"_t":"mfheader"}}
  ```
- 响应信封：`{"_t":"mfmessage","header":{"_t":"mfheader","et":<N>},"body":{"_t":"<方法>Res",...}}`

### 已抓到的方法（样本见 `capture/decoded/method_*.txt`）
- `getTimeUTC` → 服务器时间 `{"body":{"time":<ms>}}`
- `startup` → **完整存档/档案**（heroes、技能、装备、等级、任务进度；196KB 响应）；请求 data 含 UUID(MMID)、device_info（architecture/client_build/distribution_channel="Google Play Store"/...）、fresh_install
- `updateProfile` → **存档上传**（`Content-Type: application/zlib`，zlib 压缩 JSON），返回 `{"body":{"_t":"updateProfileRes","id":{"$oid":...}}}`
- `popMessages` → 弹窗消息（心跳轮询，很频繁）
- `getSystemStatus` → 系统状态
- `getGameEvents` → **Offers/Event 服务器下发**。请求 `data.events={事件ID:版本号}`（如 gone_rogue_46/season_of_the_apex_conqueror/war_supplies_2026_12_07）+ `data.token=MMID`；响应 `{"body":{"_t":"events","events":[...],"token":MMID}}`（新号空）

### 排行榜 + PvP（已抓，二者同一套系统）
PvP 是**赛季制排行榜**，不是实时对战：
- `GET eternium.makingfun.com/api/pvp/seasons/current` → `{"id":"<赛季id>","leaderboardId":"<榜id>"}`（当前赛季指向一个榜）
- `GET mfp.makingfun.com/api/leaderboards/{id}` → 榜元信息 `{id,name,scoreTypes:["MAX"],sort:"HIGH_SCORE",description,gameId,entriesCount}`（如 `season_of_the_apex_conqueror_trial_mage`）
- `GET mfp.makingfun.com/api/leaderboards/{id}/rankings?page=1&pageSize=N&payload=*` → 排名数组 `[{leaderboardId,ranking,scores[],payload:{trialStats,damageMeter[],hero{...},flags{initialResources{gems,gold}},trialBoss}}]`
- `GET mfp.makingfun.com/api/leaderboards/{id}/rankings/{MMID}$HERO-{heroId}` → 玩家自己的排名（未上榜返回 404）

### 商店/内购模型（已摸清）
- **商品列表+价格**：客户端走 **Google Play Billing**（`queryProductDetails`，向 Google 要价），宝石包/礼包(Offers,如"风暴之刃"$4.99)/Cosmetics 都是 Play SKU，**不经过 makingfun 服务器**，也非本地硬编码。
- **哪些礼包/活动上架**：由服务器 `getGameEvents` 控制。
- **鉴权令牌**：这版直接用 `MMID-...` 当 token（各请求 `userIdentifier` 头 / `getGameEvents` 的 token 字段），未见单独 `authenticationTokens` 调用（可能仅账号绑定时触发）。

### 任务/技能/等级 = 全在存档里（客户端算，服务器只存）
- 做任务**不发单独 RPC**，进度写在 profile 的 `dlgProgress`（如 `"quest:welcome_home:talk":{}`），靠 `updateProfile` 整包上传同步。
- 技能解锁/等级 = `abilityLevel{技能:等级}`；额外升级槽 = `abilityUpgradeSetup[{ability,startTime,state:empty/locked}]`；还有 `currentLevel/challengeLevel/championPoints/class/equipped(带 upgrades)/collection` 等，全在 profile。
- 结论：**胖客户端 / 瘦服务器**——战斗/等级/任务/掉落/装备全客户端算，服务器就是存档仓库。

### 还需补抓（仅剩 1 个）
- **购买校验**：⚠️ 只有**真买成功一单**才会发——Play 付款成功 → 客户端拿 purchaseToken POST 给 `/api/json/v3`（purchase/validate 类方法）→ 服务器验真发货。光看列表/不付款抓不到。私服放行/接国内支付的关键结构就在这一个包里。
- 分析上报（非目标，可忽略）：`android-mm/api/ddna/forward`(204)、`collect.analytics.unity3d.com`、`firebaselogging.googleapis.com`

## 私服最小实现清单（照此可搭）
1. **账号/鉴权**：用 `MMID-...` 当令牌，校验请求头 `userIdentifier`（`checksum` 头需逆算法或服务端放宽）。
2. **存档读写**（核心）：`startup` 返回 profile JSON；`updateProfile` 接收 zlib 压缩的 profile 存库，回 `{"_t":"updateProfileRes","id":{"$oid":...}}`。
3. **轻量 RPC**：`getTimeUTC`（回服务器时间）、`popMessages`（回 `{messages:[]}`）、`getSystemStatus`、`getGameEvents`（回 `{events:[...],token}`，控制活动/Offers 上架）。
4. **排行榜/PvP**（可选）：`/api/pvp/seasons/current`、`/api/leaderboards/{id}`、`/{id}/rankings`、`/{id}/rankings/{MMID}$HERO`。
5. **购买校验**：实现 purchase 方法，私服直接放行发货（接国内支付时在此对接）。
6. 协议封装：`application/x-www-form-urlencoded` 的 `json=<urlencoded>` 或 `application/zlib`；信封 `mfmessage`/`mfheader`。

## 私服要点
- 实现 `/api/json/v3` 的 `mfmessage` 信封 + 各方法；`checksum` 头是每请求完整性校验，需逆向其算法（或服务端放宽校验）。
- `updateProfile` 用 zlib，存档结构见 `startup` 响应。
- 购买校验：抓到 purchase 方法后，私服对收据直接放行 / 替换成国内支付回调。
