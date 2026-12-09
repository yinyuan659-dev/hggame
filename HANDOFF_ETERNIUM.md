# Eternium 私服/分发 可行性分析（2026-12-07）

目标：评估并实现 Eternium 原版客户端连私服 + 国内无 root 分发 + 国内支付。候选三款里（Star Sailors / Mongil / Eternium），**Eternium 最软，优先推进**。

## 目标游戏
- 包名：`com.makingfun.mageandminions`（Eternium / Mage and Minions，Making Fun 出品）
- 安装包：`Eternium_1.50.31_APKPure.xapk`（当前文件夹）；version 1.50.31 / versionCode 1100031
- 分包：base(`com.makingfun.mageandminions.apk` 76MB) + `assets.apk`(475MB) + `config.armeabi_v7a.apk` + `config.en.apk` + `config.mdpi.apk`
- min_sdk 25，target_sdk 36
- 解包目录：`/tmp/eternium/`；base 反编译：`/tmp/eternium_dec/`

## 引擎 / 架构
- **Marmalade (s3e) 引擎**，游戏逻辑在原生 `libAPPmageandminions.so`（C++）
- **仅 32 位（armeabi-v7a），无 arm64** —— 老游戏，新机靠 32 位兼容层跑，部分设备/模拟器需注意
- so 列表：libAPPmageandminions.so、libpairipcore.so、libdpNotifications.so、libmfGoogleAssets.so、libs3e*.so（Marmalade）、libs3eAndroidGooglePlayBilling/SamsungInAppPurchasing/AmazonInAppPurchasing.so
- 玩法大量**本地单机**，服务器主要管账号/存档/PvP/排行/购买校验 → 服务器轻

## 加固 = pairip（唯一的坎）
- 入口 `com.pairip.application.Application` + `com.pairip.licensecheck.LicenseActivity` + `libpairipcore.so`(583KB 字节码 VM)
- = **Google 官方 Play App Integrity Protection (pairip)**：签名校验 + 向 Play 授权校验 + 部分 Java 方法虚拟化进 VM
- **重签名会触发授权校验失败**（LicenseActivity）
- 但：pairip 是公开、研究透彻的套路，社区有成熟去除方法（stub LicenseActivity、绕 libpairipcore 校验）；且 **Marmalade 游戏逻辑在原生 so、未被虚拟化**，VM 只包 Java 入口+授权壳 → 比 Star Sailors 的 INCA 好搞太多
- **无** INCA/AppGuard、Netmarble nmss、腾讯 ACE、爱加密 —— 无硬核反作弊、无 DEX 加固壳

## 协议 = HTTP/JSON（可逆，有明文）
生产：
- `https://android-mm.makingfun.com/api/json/v3`（主游戏 API）
- `https://mfp.makingfun.com/api/`、`https://mfp.makingfun.com/api/authenticationTokens`（账号/鉴权）
- `https://eternium.makingfun.com/api/pvp/`（PvP）
- `https://mfp.makingfun.com/api/leaderboards/`（排行）
- `https://account.makingfun.com` / `https://myaccount.makingfun.com`（账号）
- `http://analytics.prod.mm.makingfun.com/dpGsLogger/`（分析）

**明文 HTTP 的 dev 接口（重要，可能可直接重定向/切服）：**
- `http://app01-dev-mm.makingfun.com/fun/api/json/v2`
- `http://eternium-dev1.makingfun.com/fun_api_dev/api/json/v3`

## 支付
- Google Play Billing + 三星 IAP + 亚马逊 IAP（libs3eAndroidGooglePlayBilling/Samsung/Amazon）
- 购买走**服务端 JSON 校验** → 私服控制校验 → 发货 / 接国内支付（与既定模型吻合）

## 三款对比
| 维度 | Star Sailors | Mongil | **Eternium** |
|---|---|---|---|
| 反作弊 | ❌ INCA 秒杀 | ⚠️ nmss 软拦 | ✅ 仅 pairip（无反作弊） |
| 重签名 | ❌ 直接杀 | ⚠️ 弹"安全验证失败" | ⚠️ pairip 授权失败（可去除） |
| 协议 | HTTPS-only | HTTP/JSON | ✅ HTTP/JSON，有明文 dev 口 |
| 玩法 | 强联网 | 强联网 | ✅ 大量单机，服务器轻 |
| 私服工作量 | 大 | 大 | 🟡 中 |

## 待办（下一步）
### 第一步：验证（root 环境，不碰重签名）
1. 起 root 模拟器/设备（注意需支持 **32 位 abi**）+ 装系统 CA + sideload 原版 Eternium
2. 先确认原版 sideload 能不能跑（pairip 对非 Play 安装的授权容忍度）
3. MITM 抓 `*.makingfun.com` 的 JSON 协议：
   - 看有没有**证书固定**（估计没有，Marmalade 老栈）
   - 看 **dev/prod 能不能切**（有没有配置项/开关指向 `eternium-dev1`/`app01-dev-mm` 明文口）
   - 摸清：鉴权(authenticationTokens)、存档同步、购买校验、PvP/排行 的请求/响应结构

### 第二步：私服
- 用抓到的 JSON 协议搭服：账号/鉴权 → 存档 → 购买校验（放行/接国内支付）→ PvP/排行
- 大量单机逻辑在客户端，服务器只需兜住上面几类请求

### 第三步：无 root 分发（解 pairip）
- stub `com.pairip.licensecheck.LicenseActivity` + 处理 libpairipcore 授权校验
- 加 network_security_config 信任自定义 CA（若要让玩家无 root 连私服）
- 重签名 + 5 分包同 key 签 + install-multiple
- 注意 32 位分发面

## 工具 / 路径
- apktool：`/tmp/apktool.jar`（2.10.0）
- build-tools：`~/Library/Android/sdk/build-tools/35.0.0`（apksigner/zipalign）
- 签名：`~/.android/debug.keystore`（alias androiddebugkey，pass android）
- 抓包工具（之前写的，可复用）：`tools/relay.py`、`dns_redirect.py`、`capture_net*`、`anti_detect.js`、`mitm_log.py`、mitmproxy、`sailor_certs/`
- 前两款游戏的全部结论：`HANDOFF_CAPTURE_APPGUARD.md`（§6 Mongil）

## 生产服务器（谨慎，勿破坏）
`103.146.124.205:22` root / 密码 `RTjKddwTz0`。实践：勿动真实 `starsailors` 库，用临时库。

---

# 第二轮实测（2026-12-07，决定性：pairip 比预想硬 + 环境墙）

> 执行 §待办 第一步。结论：**arm64 模拟器跑不了 32 位、32 位 ARM 模拟器被新版 emulator 砍掉、pairip 用原生 VM 字符串加密导致"跳过 VM"必崩**。核心任务收敛为"**破 libpairipcore 原生防篡改**"，这需要 root+frida 动态分析。协议抓取(私服+支付)与无 root 分发(破 pairip)是两条独立线,建议先 root 抓协议。

## A. 32 位运行环境 = 只能真机(全部实测)
| 环境 | 能跑 32 位 Eternium? | 证据 |
|---|---|---|
| **arm64 模拟器**(StarSailors_ARM64, android-34 arm64) | ❌ | `ro.product.cpu.abilist=arm64-v8a` 只此一个,无 armeabi-v7a |
| **纯 32 位 ARM 系统镜像**(下载了 `system-images;android-25;google_apis;armeabi-v7a`,手建 AVD `Eternium32`) | ❌ | 启动即 **PANIC: "CPU Architecture 'arm' is not supported by the QEMU2 emulator, (the classic engine is deprecated!)"**。emulator 35.4.9 砍了 classic 引擎,`qemu-system-armel` 二进制在但调不起来 |
| **荣耀 FNE-AN00**(Android 14, 真机) | ✅ 能装能跑 | `abilist=arm64-v8a,armeabi-v7a,armeabi`;原版 dex2oat `abi=armeabi-v7a` |
| **vivo V2002A**(Android 10, 真机) | ✅ 能装能跑 | `abilist` 含 armeabi-v7a;装了 GMS 但**没登 Google 账号** |

→ **Mac(Apple Silicon)做不了 32 位 rooted 模拟器**。雷电/夜神是 x86+Windows,ARM Mac 跑不了。要 root 环境只能:① Windows PC 装雷电开 root(x86+ARM 翻译层);② 好 root 的 32 位真机(旧红米最省事)。

## B. 荣耀真机 = 两头不通(实测)
1. **原版(MF 签名)**:能跑,进到 `com.pairip.licensecheck.LicenseActivity`,但弹 **"Something went wrong — Check that Google Play is enabled on your device"** → pairip 的 Play 授权校验在**无可用 GMS/Google 账号**的国行机上失败。截图 `/tmp/eternium_real_1.png`。
2. **重签名包(debug key)**:一启动就弹 MagicOS **`DeprecatedAbiDialog`**("此应用与最新版 Android 不兼容"),进程退出,点确定也起不来。
3. **关键隔离实验**:把**完全没改动的原版**只用 debug key **重签名**后安装 → **一样被 DeprecatedAbiDialog 拦死**。→ **荣耀/华为 MagicOS 对 32 位 App 有"签名白名单"闸门**:MF 原签名在云端兼容名单→放行;任何重签名(内容一字没改也算)→不在名单→按"32 位已弃用"默认拦截。`primaryCpuAbi=armeabi-v7a` 分类正确,纯策略拦截。
   → **荣耀上:原版过不了 pairip(没 Play),重签名过不了 MagicOS ABI 闸门。** 废。

## C. pairip 结构(完整逆向,base 反编译 `/tmp/eternium_full` 或 `/tmp/eternium_dexonly`)
入口链:
- `com.pairip.application.Application.<clinit>` → `StartupLauncher.launch()` → `VMRunner.invoke("USCK2VRTkFyhqUf5", null)` → 读 `assets/USCK2VRTkFyhqUf5`,`VmDecryptor.decrypt([B, versionCode=0x10c8ff, debug)` 解密 → `executeVM([B,args)`(native,导出名 `ExecuteProgram` @0x64074)。**这是原生 VM 启动程序。**
- `Application.attachBaseContext`: `VMRunner.setContext` → `SignatureCheck.verifyIntegrity`(Java SHA-256 签名校验,期望 `zNUExd3Y+ourOEMMTunhlvBwwjund++XtykIOhL4/xA=`,重签名抛 `SignatureTamperedException`) → `LicenseClient.checkLicense`(Play LVL,就是那个弹窗) → super。
- `libpairipcore.so`(armeabi-v7a,583KB,**stripped + 字符串全加密**;导出仅 `ExecuteProgram`/`JNI_OnLoad`/`JNI_OnUnload`)。
- **15 处方法被虚拟化**(都在外围:Firebase/GMS/Amazon&Google billing receiver、Marmalade Loader、dpNotifications 的 BroadcastReceiver `onReceive`),**核心游戏逻辑在原生 `libAPPmageandminions.so`,未虚拟化**。

## D. 为什么"只 stub Java + 重签名"不行(两次实测)
试法1:stub `SignatureCheck.verifyIntegrity`→return-void + `LicenseClient.checkLicense`→return-void + 重签名 → vivo 上 **SIGSEGV in `libpairipcore.so` + 0x3f278**(fault addr 0xb7e80000)。→ **原生 VM 启动程序检测到重签名篡改,主动崩**(不是 Java 层的坎)。

试法2:再 stub `StartupLauncher.launch()`→return-void(跳过 VM 启动)→ 不崩了,但换成 Java NPE:`FirebaseOptions.fromResource` → `StringResourceValueReader.getString(null)`。根因:`fromResource` 里资源名不是 `const-string`,而是 `sget-object ...Landroidx/savedstate/TaJK/GXofPeGVD;->toQmGsRU:Ljava/lang/String;` —— **pairip 把字符串常量(连 `"google_app_id"` 这种资源名)加密了,靠 VM 启动程序运行时解密填充**。跳过 VM → 这些字段全 null → 崩。

→ **结论:VM 必须真跑(它自己解密字符串+跑虚拟化方法),唯一出路是让 libpairipcore 在重签名后不触发篡改崩溃**。注:`VmDecryptor.decrypt` 用的是 versionCode 不是签名,所以**字节码解密不依赖签名**;签名崩溃是独立的 tamper trap,大概率签名被揉进 VM 运算(崩在算出来的地址)。

## E. apktool 重建资源会二次破坏 → 用 DEX-only
`apktool d`(全解)重建后 Firebase 同样 NPE,且更脏。**正确姿势:`apktool d -r`**(不解资源,保留原始 `resources.arsc`+二进制 Manifest,只解 smali)→ patch smali → `apktool b`。这样不碰资源,避免二次问题。产物 `/tmp/eternium_dexonly`。

## F. 本轮产物 / 路径
- base 全解:`/tmp/eternium_full`;**DEX-only 解包(推荐基线):`/tmp/eternium_dexonly`**(已含 SignatureCheck/LicenseClient stub,StartupLauncher 已还原=保留 VM 调用)
- 重签名成品:`/tmp/eternium_signed/{base,assets,config.armeabi_v7a,config.en,config.mdpi}.apk`(debug key 签)
- libpairipcore 分析:`/tmp/pairip_re/lib/armeabi-v7a/libpairipcore.so`
- 原版解包:`/tmp/eternium/`(5 分包);研究副本见仓库 `eternium_research/`
- 截图:`/tmp/eternium_real_1.png`(荣耀 pairip 弹窗)、`/tmp/eternium_patched_1.png`(荣耀 DeprecatedAbiDialog)、`/tmp/eternium_vivo_1.png`
- 下载的 32 位镜像:`/tmp/sysimg_v7a_25.zip`(952MB,classic 引擎跑不起来,留存备查)

## G. 破 pairip 难度评估(诚实)
- **偏难但有界**:pairip = Google 官方持续更新的加固;本包用原生 VM + 字符串加密 + 签名绑定。但**游戏逻辑没虚拟化**,且**不像 INCA 那样运行时反 frida 三进程互杀** → 是"一把锁"(过了签名校验 VM 就正常跑、分发包稳定),不是"持续猫鼠"。
- 破法:**A. 骗签名**(定位 VM 读 APK 签名处,patch 成永远返回原版证书——原版证书在手)→ 中偏难,需 root+frida 动态定位后静态 patch;**B. NOP 篡改陷阱**→ 难,可能在加密 VM 字节码里。实际投入:有经验者 + root 机 + frida,几天~一两周,且随更新会失效。

## H. 路线决策(重要)
**两条独立线,解耦分先后:**
1. **先 root 抓协议 → 私服 + 国内支付(A 线,价值最高、简单得多)**:root 一台 32 位机(旧红米 / Windows 雷电开 root)→ 装**原版**(签名没动、pairip VM 天然放行)→ frida 运行时 stub `LicenseClient.checkLicense`(绕开要 Google Play 的授权)→ 原版跑起来 → 装系统 CA → MITM 抓 `*.makingfun.com` 的 JSON(鉴权/存档/**购买校验**/PvP/排行)。**root 只用在自己测试机,与发给玩家的包无关。**
2. **无 root 去 pairip(B 线,分发铺量)当单独攻坚**,别挡住 A 线。可先用 root 用户/自灌包验证商业模式,再啃 B 线。

## I. 下一步立即动作
- 搞一台**能 root 的 32 位环境**(优先:Windows PC 装雷电开 root;或旧红米解 BL 装 Magisk)。vivo V2002A **官方不开放 BL 解锁,基本 root 不了,别动它**。
- 环境就绪后:装原版 → frida hook `com.pairip.licensecheck.LicenseClient.checkLicense`(直接 return)→ 跑起来 → 系统 CA + mitmproxy → 走一遍登录/建号/存档/内购 → 抓明文 JSON → 照 §待办第二步搭私服。

---

# 第三轮实测（2026-12-08，Windows 雷电 LDPlayer9 + root）—— A 线基本打穿，B 线框定

> 环境：Windows PC，`C:\LDPlayer\LDPlayer9`，设备 `emulator-5554`，Android 9，真 root(su uid=0)，x86_64 + ARM 翻译层(libnb)。主机 frida 17.30.0、python `E:\game\tools\python`、mitmproxy 12.3.1。工具与产物在 `tools/eternium/`（脚本、`capture/`、`CAPTURE_RESULTS.md`）。原版 xapk：`E:\yql\Eternium_1.50.31_APKPure.xapk`。

## J. 几条把旧结论推翻/更新的关键发现
1. **环境墙没了（§A/B 作废）**：本包**有 arm64 变体**。从 Play 安装时装的是 `split_config.arm64_v8a.apk`（不是只有 armeabi-v7a），且在雷电(x86_64+翻译)上**正常跑进游戏**。所以"只能 32 位真机"不成立——**雷电 root 机就是现成的分析/运行环境**。
2. **pairip 有反 frida（新，影响 B 线）**：官方 frida-server 一 **spawn**（连空脚本）游戏就 **SIGSEGV 崩在 pairip VM 匿名内存区**，确认是"检测到 frida 存在就自毁"。→ 文档 §G/§H 里"root+frida 动态定位签名校验"这条**被反调试挡住**。x86_64 隐身版 frida 现成的找不到（strongR 只有 arm/arm64 且 16.x；Florida 无二进制）；手工改官方 frida 字符串会把 GObject 类型查找改坏(abort)。→ **B 线动态分析要换路子**（见 §M）。
3. **授权(BILLING ERROR/请重试)真因查清**：pairip 走 Play LVL `play-fe.googleapis.com/fdfe/apps/checkLicenseServerFallback?pkgn=...`，校验的是**该 Google 账号 Play 库里有没有"拥有"过本 app**。**adb 旁加载 = 未拥有 → NOT_LICENSED**。此前满屏"请重试"另有两坑：① 设过的全局代理没删干净(`global_http_proxy_host/port` 残留)→ Finsky 走死代理 `ERR_PROXY_CONNECTION_FAILED`；② ping 判 Google 可达是错的(不回 ICMP)。
4. **A 线授权解法（无破解，自测机用）**：在该 Google 账号上**从 Play 正式装一次**（免费，账号即拥有）→ LVL 返回 LICENSED → 原版正常跑。**全程未改客户端、未碰 pairip。**（注：此法仅限自测/自己账号，**不是**对外分发方案——分发仍需 B 线破授权。）

## K. A 线成果（已完成，详见 `tools/eternium/CAPTURE_RESULTS.md`）
- 抓包架构（原生栈不吃系统代理）：**iptables DNAT(只重定向游戏 uid 的 443/80) → 主机 mitmproxy reverse+SNI → 真实 makingfun 服务器**。要点：系统 CA 用 **tmpfs 覆盖** `/system/etc/security/cacerts`（本机 `/` 只读块设备，`remount,rw /` 会挂起卡死，禁用）；mitmproxy 必须 `tls_version_client_min=UNBOUNDED`（游戏用老 TLS）+ `--allow-hosts makingfun`（Google 直通不碰授权）+ `keep_host_header=true`（多子域名正确路由）。
- 已解密归类：主 API `POST android-mm/api/json/v3`（`mfmessage`/`mfheader` 信封、`userIdentifier=MMID` 鉴权、`checksum` 头、body=`json=urlencoded` 或 `application/zlib`）。方法：`startup`(完整存档)、`updateProfile`(zlib 存档上传)、`getTimeUTC`、`popMessages`、`getSystemStatus`、`getGameEvents`(Offers/活动)。排行榜/PvP：`GET eternium/api/pvp/seasons/current`→赛季+榜id；`GET mfp/api/leaderboards/{id}`、`/{id}/rankings`、`/{id}/rankings/{MMID}$HERO`。
- **架构定性 = 胖客户端/瘦服务器**：战斗/等级/任务/技能/掉落/成就全在客户端算，profile(存档)里存一切（`abilityLevel`/`abilityUpgradeSetup`/`dlgProgress`/`statistics`/`achievements`/`equipped`…）。服务器基本只是**存档仓库 + 几个轻量 RPC**。→ 私服工作量小。
- **商店/内购模型**：商品列表+价格走 **Google Play Billing**（不经服务器、非本地硬编码）；上架由 `getGameEvents` 控制；购买校验只有**真买成功一单**才会 POST 给服务器（待抓，淘宝美区卡被 Google 风控上传凭证卡住，未完成）。
- **充值的私服打法（结论）**：发货币纯后端（直接改 profile）。接国内支付优选**站外充值**（独立充值网页/**独立悬浮球 App**，不碰游戏包、不触发 pairip）→ 后端按账号发货。**不需要**改客户端购买逻辑、**不需要**那个购买校验包。只有坚持"游戏内按钮直连国内支付"才需改客户端(撞 pairip)。

## L. B 线 = 无 root 分发，要干三件（都要啃 pairip/客户端）
| # | 事 | 说明 | 难度 |
|---|---|---|---|
| 1 | **让客户端重签名/改动后不崩** | pairip 原生 VM 重签名即 SIGSEGV；且字符串加密使"跳过 VM"必崩(Firebase NPE)。VM 必须真跑而不触发篡改陷阱 | 核心，偏难 |
| 2 | **客户端指向私服** | 改写死的 `makingfun.com`，或验证明文 dev 口 `app01-dev-mm`/`eternium-dev1` 能否配置切服 | 中，依赖#1 |
| 3 | **绕 Play 授权** | 让没在 Play 拥有的玩家能进：stub `LicenseActivity`/LVL + `network_security_config` 信任自建 CA | 中，依赖#1 |

## M. B 线两条打法（重点：Noita 式"干净重打包"可能优于"硬破 VM"）
**打法甲：正面破 pairip VM（文档 §G 的老思路，但 frida 被反调试挡）**
- 骗签名(patch VM 读签名处→永远返回原版证书，原版证书在手) 或 NOP 篡改陷阱。
- 动态分析受阻于反 frida → 需：隐身版/自编译 frida、或 ptrace 规避调试器、或纯静态逆 `libpairipcore.so`(583KB、stripped、字符串加密、仅导出 `ExecuteProgram`)。**硬、脆（随 pairip 更新失效）。**

**打法乙（推荐优先评估）：Noita 式"剥壳重打包"——把原生游戏装进一个全新的、无 pairip 的 APK**
- 道理：**pairip 只包了 Java 入口 + 授权壳；真正的游戏是独立的 Marmalade 原生引擎 `libAPPmageandminions.so` + `assets.apk`，没被虚拟化**。类比"PC 游戏(Noita)用一层 Android 壳/翻译层打包成 APK 跑起来"——我们同理：**不去改 pairip 包，而是另起一个干净的标准 Marmalade 宿主 APK**（标准 `s3e`/`LoaderActivity` 引导）直接加载**未改动的** `libAPPmageandminions.so` + 原 `assets`，用我们自己的签名、自己的 Manifest、无 `com.pairip.application.Application`、无 LicenseActivity、网络指向私服。
- **这样绕开整条 pairip（没有被保护的 APK 可篡改，自然没有篡改陷阱、没有授权壳）。**
- **待验证的关键风险**：§C 里"15 个虚拟化方法"包含 **Marmalade Loader** 和 GMS/billing receiver。要确认 **Marmalade 的引导/初始化是否被 pairip 虚拟化**——若游戏 so 的启动依赖某个被虚拟化进 VM 的 Java 方法，则不能用纯标准 Loader，需要补那段逻辑。若引导是标准 s3e（未虚拟化、只是外围 receiver 被虚拟化），则甲案可行且远比破 VM 省事。
- 另需确认：`libAPPmageandminions.so` 对 `libpairipcore` 有无链接依赖；assets(`USCK2VRTkFyhqUf5` 等)是否只服务 pairip VM、剥掉不影响游戏。

## N. B 线立即动作（在新窗口执行，见 `tools/eternium/B_PAIRIP_PROMPT.md`）
1. 先走**打法乙可行性验证**（投入小、收益大）：静态看 base 的 `AndroidManifest` 原始 Loader/Activity、`libAPPmageandminions.so` 的 `JNI_OnLoad`/依赖、以及 §C 那 15 个虚拟化方法里 Marmalade 相关那几个到底是不是启动必经。能走乙案 → 基本不用碰 VM。
2. 乙案不通再转**打法甲**：静态逆 `libpairipcore.so` 定位签名校验/篡改陷阱（反 frida 环境下以静态为主，动态用规避型手段）。
3. 切服(#2)与绕授权(#3)在 #1 打通后一起做。

## O. 打法乙三查结论（2026-12-08 静态分析，决定性）
工具：androguard 4.1.4 + pyelftools（主机 python）。产物 `tools/eternium/capture/b_analysis*.txt`、脚本 `analyze_b.py`/`analyze_b2.py`。
- **Manifest**：application 入口=`com.pairip.application.Application`（pairip 壳）；**真正启动 Activity=游戏自己的 `com.makingfun.mageandminions.Main`**；标准 Marmalade provider `com.ideaworks3d.marmalade.VFSProvider`。activities 含 `com.pairip.licensecheck.LicenseActivity`（授权壳）。
- **Java 虚拟化很轻**：DEX 里 `VMRunner`×7、`USCK2VRTkFyhqUf5`×1（StartupLauncher 主 VM 入口）、`Lcom/pairip/`×61、`licensecheck`×50、`SignatureCheck`×4 → 被虚拟化的 Java 方法只一小撮，都是外围（billing/firebase/通知/loader）。**干净重打包不带 pairip Java 入口即可整体丢弃。**
- **原生依赖（关键）**：
  - `libpairipcore.so` **仅导出** `ExecuteProgram`/`JNI_OnLoad`/`JNI_OnUnload`。
  - **`libAPPmageandminions.so`（游戏引擎）完全干净**：DT_NEEDED=[]（自足），667 导出 / 仅 3 个无害 UND（`__google_potentially_blocking_region_*`、`__gnu_Unwind_Find_exidx`），**不含 pairip 任何字符串/符号**。
  - **`libs3e_android.so`（Marmalade 核心）= pairip 唯一原生接缝**：DT_NEEDED 含 `libpairipcore.so`，且 **UND 符号里实际 import 并调用 `ExecuteProgram`**（不是占位）。`libs3eAmazonInAppPurchasing.so` 同样 import `ExecuteProgram`（billing 模块，可不带）。
- **结论**：**打法乙可行，难点收敛到"`libs3e_android.so` 调 `ExecuteProgram`"这一处接缝**（而非逆整个加密 VM）。三条解法按省事排序：
  1. 用**干净的同版本 `libs3e_android.so`** 替换（Marmalade 通用中间件，找没被 pairip 改过的同版本核心库）；需核对 s3e 版本/ABI 与 `libAPPmageandminions.so` 对得上（看 `libs3e_android.so` 导出的 s3e 版本符号 / 二者 s3e API 版本）。
  2. 塞**良性 stub `libpairipcore.so`**（`ExecuteProgram` 返回无害值），同时干净包里不带 Firebase/billing 那几个虚拟化方法（否则 §D 试法2 的字符串解密 NPE 会复现）。
  3. **patch `libs3e_android.so`** 把调 `ExecuteProgram` 的点 NOP/旁路——需反汇编定位调用点，判断是 init 必经还是仅派发虚拟化方法。
- **下一步**（新窗口）：反汇编 `libs3e_android.so`（Ghidra/IDA，armeabi-v7a；也取 arm64 版同查）定位 `ExecuteProgram` 调用点，判定是"启动必经"还是"仅外围派发"，据此选解法 1/2/3，再构造干净宿主 APK（游戏 Main + 标准 Marmalade loader + `libAPPmageandminions.so` + 处理后的 s3e 核心 + 原 assets + 自签名 + 指向私服 + 信任自建 CA）。

## P. 打法乙实测：Java 层能剥、但 libs3e 的 pairip VM 是「承重墙」不可跳（2026-12-08，决定性，推翻 §O 乐观结论）
> 工具（本机，无需 Ghidra/IDA）：apktool 3.0.3（`E:\game\tools\apktool\apktool.jar`）、build-tools 35.0.0（`E:\game\tools\android-sdk\build-tools\35.0.0`，含 apksigner/zipalign/aapt2）、debug key `~/.android/debug.keystore`、capstone 5.0.7 + pyelftools（主机 python）。脚本：`tools/eternium/analyze_s3e.py`、`analyze_pairip.py`、`patch_pairip.py`、`patch_s3e.py`、`_findstub.py`、`_init_dump.py` 等。构建产物：`C:\Users\Administrator\AppData\Local\Temp\eternium_bbuild\`（base_dec 为 apktool `-s` 解包；signed\ 为 5 分包同 debug key 重签）。

**做法（逐步剥 pairip，每步装雷电 `emulator-5554` 实测）：**
1. **改 Manifest 去 pairip Java 入口**（`apktool d -s` 只解资源不碰 dex → 改 AndroidManifest → `apktool b`）：删 `application android:name=com.pairip.application.Application`、删 `LicenseActivity`、删 `FirebaseInitProvider`。→ 仍崩：`System.loadLibrary("pairipcore")` 后 **JNI_OnLoad 里原生 VM 检测重签名 → SIGSEGV**（崩在 anon 内存 VM 区）。
2. **patch `libpairipcore.so` JNI_OnLoad → 直接 return JNI_VERSION_1_6**（`patch_pairip.py`，ARM `movw r0,#6;movt r0,#1;bx lr`，文件偏移 0x87bfc）。→ SIGSEGV 没了，换成 **`UnsatisfiedLinkError: com.pairip.VMRunner.executeVM`**：发现 pairip 还有**第二入口**——把 `android:appComponentFactory="androidx.core.app.CoreComponentFactory"` 的 `<clinit>` 改成调 `StartupLauncher.launch()`（neuter JNI_OnLoad 使 executeVM 没注册才暴露）。
3. **Manifest 再删 `appComponentFactory` 属性** → pairip VM 彻底不启动，**成功跳过 pairip Java 全部入口**。→ 进到加载 `libs3e_android.so` 时崩：**SIGILL (SI_USER)**，在 libhoudini（ARM→x86 翻译层）内。
4. **静态逆 `libs3e_android.so` 的 `ExecuteProgram` 接缝**（`analyze_s3e.py`/`_findstub.py`/`_init_dump.py`）：
   - `ExecuteProgram` 的 JUMP_SLOT 在 **`.bss` 的孤立地址 `0xf4000`**（不在正常 155 条 PLT 的 GOT 区 `0xc1e60..0xc20c8`），**无 PLT stub、无 .text 字面量引用** → 不是普通调用。
   - 真正调用点 = pairip **注入的可执行段 `0xf5000`（RX，DT_INIT 指向它）**：trampoline 组出 `0xf4000` 槽 → `ldr r4,[slot]; blx r4` 间接调 `ExecuteProgram(progData@0xf5058, &out, 1)`。即 **DT_INIT 在 libs3e 加载时就跑 pairip VM**。
5. **尝试彻底甩开 VM**（`patch_s3e.py`）：① DT_NEEDED `libpairipcore.so`→`libc.so`（断依赖，libpairipcore 不再加载，tombstone 证实其未映射）；② `ExecuteProgram` 符号 GLOBAL→WEAK（未解析→NULL 不报错）；③ DT_INIT trampoline 首指令→`bx lr`（不跑 VM）。→ **仍 SIGILL**。
6. **根因（决定性）**：libs3e 的 **`.init_array` 8 个构造器所在区域（`0xd45c..0xd6f4`）本身是 pairip 加密/变形的字节**——ARM 解码全是垃圾、Thumb 解码出现越界跳转（对照 `0x20000` 处正常 ARM 代码可正确反汇编）。即 **DT_INIT 的 `ExecuteProgram` 调用不只是校验签名，而是"承重墙"：它在加载期解密/修补 libs3e 自己的 init 代码**。跳过它 → init_array 跑到加密垃圾 → houdini SIGILL；不跳 → 原版 VM 校验重签名失败 → 主动 raise 信号。**两头都崩。**
   - 印证 §D：**VM 必须真跑**（它解密代码/字符串）。§C 已记 `VmDecryptor` 解密用 **versionCode 非签名**，所以**字节码/代码解密不依赖签名**，签名校验是**独立的 tamper trap**。

**结论（修正 §O）：打法乙"不碰 VM、干净重打包"对本游戏行不通**——pairip 不只包了 Java 入口，还**把 libs3e_android.so 的 init 代码加密、靠 DT_INIT 期的 VM 解密**，且 VM 对重签名有独立 tamper trap。libs3e 是 Marmalade 核心、必须用，无法绕。→ **退回打法甲（正面破 pairip VM）**：让 VM 照跑（versionCode 解密不依赖签名），但**定位并 NOP 掉 VM 内/VM 调起的"签名 tamper trap"**（使其不 raise），这才是真正的核心难点（§G 估计数天~两周）。

**已确认可复用的中间成果：** pairip 的**整条 Java 层（Application + appComponentFactory + LicenseActivity + Firebase init）都能干净删除**且不再触发 Java 侧异常；崩溃点已精确收敛到 **libs3e 加载期的 pairip VM（DT_INIT→ExecuteProgram）+ 其重签名 tamper trap**。重签名在非华为机（雷电）本身不被 ABI 闸门拦（华为 FNE-AN00 另有 MagicOS 32 位重签名 `DeprecatedAbiDialog` 闸门，且会再叠一个原生 SIGSEGV，双重死路）。

## Q. 换思路：绕开 pairip 而不是破它（2026-12-08，Noita 启发）
破 pairip VM 是正面硬刚、投入大。国内主流其实是**绕开**。两条：

### Q1. Winlator / PC 版路线（最稳，结构上无 pairip）
- 剖析用户给的 Noita 安卓包（`E:\esoft\...\女巫.apk`，2.5G）：它=**Winlator/Proton 容器**（`libwinlator.so`/`libSDL2`/`libpulse*`，assets 里 `imagefs.txz`、`proton-9.0-*.txz`、`box86_64/box64-*`、`dxwrapper/dxvk-*`、`graphics_driver/adrenotools`），把**未改动的 Windows PC 版 Noita.exe** 装进 Wine 前缀（`.wine/drive_c/Noita/`）跑。**没破任何壳——PC 版本来就没壳。**
- **关键事实（web 查证）**：Eternium **有 Windows PC 版**（Steam appid 981600 + 微软商店，DirectX10，最低配 Pentium D），且**跨平台账号互通**，连同一批 makingfun 服务器。→ **PC 版无 pairip**（pairip 仅 Play 安卓包）。
- **结论**：把 Eternium PC 版（Steam depot，免费）塞进 Winlator 容器打成免 root APK = 整条 pairip 消失，容器内随便改 `drive_c/windows/.../etc/hosts`、装 CA、指私服。代价：包体 1.5–2G；**PC 客户端协议可能与手机版不同，私服要对 PC 端重抓**；Box64+DXVK 性能（Eternium 很轻，应 OK）。

### Q2. 虚拟框架（VirtualApp 系）路线（国内 95% 的做法）
原理：**原版 APK 一字不改、不重签名**，装进"框架"App 里跑；框架伪造 PackageManager 返回**原厂签名** → pairip 签名校验过；框架免 root、能 hook（跳授权、改 host 指私服）。
- **NewBlackBox**（`top.niunaijun.blackboxa`，prebuilt）：装了，但**不支持 Eternium 的分包**（只吃 base.apk，导入假报"安装成功"实则 0 应用）。废。
- **Renjana**（`github.com/josskixg/renjana`，Apache-2.0，**明确支持分包+签名伪装+反检测+设备指纹伪装**）：**无 prebuilt，从源码编译**（AGP 8.5/Kotlin 1.9.20/Gradle 8.11/JDK17/SDK34，无需 NDK，Pine 走 maven；首次构建慢，国内加 aliyun 镜像到 settings.gradle 的 dependencyResolutionManagement，**别加到 pluginManagement**否则 KSP 插件解析失败）。产物 `app-{arm64-v8a,armeabi-v7a,universal}-debug.apk`。
  - 实测（华为 FNE-AN00/Android14，容器内 app 不算"安装"→**自动躲开 MagicOS 32 位重签名闸门**，这是容器相对打法乙的额外好处）：装 Renjana→授 `MANAGE_EXTERNAL_STORAGE`(appops)→Apps 页搜 app 点一下即克隆（默认开 Spoof Signature/Anti-Detection/GMS/Device Fingerprint，crash 日志里设备被伪装成 Samsung SM-S911B）。
  - **Eternium 克隆确实成功**（`run-as com.fesu.renjana` 见 `files/instances/<uuid>/packages/com.makingfun.mageandminions`），但 **Renjana 在该机不稳**（WorkManager/Room 路径重定向 bug，`files/crash_logs/` 有崩溃；UI 盲点操作也易错），**尚未取得一次干净的 Eternium 启动来判定 pairip 在容器内是否放行**——这是该路线下一步唯一待验证点。
  - 待验证若通过：容器内 hook `LicenseClient.checkLicense`（Pine/Xposed，Renjana 支持）绕 Play 授权 + 改 host 指私服，即成免 root 分发，**且复用手机端已抓好的协议**。

**环境/产物**：Renjana 源码 `C:\Users\Administrator\AppData\Local\Temp\renjana_build`（已改 settings.gradle 加 aliyun 镜像；`local.properties` 指 `E:\game\tools\android-sdk`，已装 platform-34+build-tools-34）。NewBlackBox APK + 本节脚本产物在 `eternium_bbuild`。

### 路线推荐（综合）
1. **Winlator+PC 版**：最稳、结构上彻底无 pairip；代价是包大 + 可能要重抓 PC 端协议。
2. **Renjana 容器**：复用手机协议、包小；卡在"容器稳定性 + pairip 是否认容器"一处待验证（Renjana 这个新项目偏不稳，可换更成熟的商业 VA 或调稳）。
3. 破 pairip VM（§P）：最难，不建议优先。

## R. PC(Steam)版剖析 —— 决定性利好，确定走 Winlator 线（2026-12-08）
Steam 版已下到 `F:\game\steam\steamapps\common\Eternium`（1.56 GB）。剖析结论：
- **协议完全等同手机**：`gameserverurl.txt` 内容 = `https://android-mm.makingfun.com/api/json/v3`（和手机 A 线主 API **一字不差**）。→ **A 线协议成果 100% 复用；指向私服 = 直接改这个明文文件**（外加 `cdnrepo.txt`=`http://eternium.cachefly.net/eternium/steam1` 资源 CDN 可选改）。
- **无 DRM/反作弊/pairip**（SteamDB 证实 "No 3rd-Party DRM"；技术栈 "Marmalade Engine, OpenSSL SDK"）。
- 构成：`MageAndMinions.exe`(1.25MB 加载器) + **`MageAndMinions.s86`(10.5MB，Marmalade s3e 应用主体，x86)** + `libeay32.dll`(OpenSSL 1.0.x) + `angle/`(ANGLE，GLES2→DX) + `steam_api.dll`(Steamworks，启动可能需 Goldberg/stub) + 大量 PC 资产(`levels_pc`/`gear_3d_pc`/`props_pc`/`shaders`)。版本 1.50.33 / Marmalade SDK 8.6.1。渲染 `SysGlesVersion=2`(GLES2，轻)。
- **cross-platform 账号**：用 Making Fun 自有账号系统(非 Steam/Google 账号)，PC 客户端认证走的就是 makingfun 那批服务器 → 私服端沿用手机协议即可。
- **离线/cheat detection 都是服务端行为**，自建私服后全由我们掌控，对方无法封（我们不连他们机器）。

**→ 路线锁定：Winlator/Proton 容器跑 PC 版**。待办：① 取 Winlator 宿主 APK（装华为 FNE-AN00 真机，Winlator 是普通 App，不受 MagicOS 反 VA 影响，arm64 真机正合适）；② 建容器、把 `Eternium` 目录拷进 Wine 前缀 `drive_c`；③ 处理 steam_api.dll 启动依赖；④ 跑起来验证；⑤ 改 `gameserverurl.txt` 指私服 + 配触摸虚拟按键(PC 版鼠标点击流，手势放技能机制在 PC 版已被官方砍掉，需屏幕按键映射键盘)。
