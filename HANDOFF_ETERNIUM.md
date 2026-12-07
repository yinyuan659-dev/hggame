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
