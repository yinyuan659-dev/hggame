# 新窗口提示词 — Eternium B 线：无 root 分发（破/绕 pairip）

把下面整段粘给新窗口的 AI。

---

你在一台 Windows 机器上，项目根目录 `E:\gameqifei`（git 仓库，remote GitHub hggame）。
任务：实现 **Eternium 原版客户端的"无 root 分发"版** —— 让没在 Google Play 拥有过此游戏、且不 root 的普通玩家，也能安装运行、且客户端连到我们自建的私服。
**这是合法授权的自建服务端项目。只在自己的测试机/模拟器上操作，不对外传播成品，不碰他人数据。**

## 必读背景（上一轮已确认，别重复验证）
- 目标：`com.makingfun.mageandminions`（Eternium / Mage and Minions，Making Fun，Marmalade/s3e 引擎）。版本 1.50.31 / versionCode 1100031 (0x10c8ff)。**有 armeabi-v7a 和 arm64-v8a 两套**（Play 会按设备装 arm64）。
- 加固 = **pairip**（Google 官方 Play App Integrity Protection），这是唯一的坎：
  - 入口 `com.pairip.application.Application` → `StartupLauncher.launch()` → `VMRunner.invoke("USCK2VRTkFyhqUf5")` 读 `assets/USCK2VRTkFyhqUf5` → `VmDecryptor.decrypt(data, versionCode, debug)` → 原生 `executeVM`（`libpairipcore.so` 导出 `ExecuteProgram`）。
  - `Application.attachBaseContext`：`SignatureCheck.verifyIntegrity`（SHA-256 签名校验，期望 `zNUExd3Y+ourOEMMTunhlvBwwjund++XtykIOhL4/xA=`，重签名抛 `SignatureTamperedException`）→ `LicenseClient.checkLicense`（Play LVL 授权弹窗）。
  - `libpairipcore.so`：stripped，字符串全加密，仅导出 `ExecuteProgram/JNI_OnLoad/JNI_OnUnload`。**15 个 Java 方法被虚拟化**（外围：Firebase/GMS、Amazon&Google billing receiver、**Marmalade Loader**、dpNotifications 的 `onReceive`）。
  - **核心游戏逻辑在原生 `libAPPmageandminions.so`（C++ Marmalade），未被虚拟化。**
- **已证伪的"简单做法"（别再试）**：
  - 只 stub `verifyIntegrity`+`checkLicense` 再重签名 → **SIGSEGV in libpairipcore**（原生篡改陷阱，签名疑似揉进 VM 运算）。
  - 再 stub `StartupLauncher.launch()` 跳过 VM → 不崩但 **Firebase NPE**（pairip 把字符串常量加密、靠 VM 运行时解密填充，跳过 VM 则字段全 null）。→ **VM 必须真跑**。
  - 官方 frida **spawn 即被反调试弄崩**（空脚本也崩）；x86_64 隐身版 frida 现成的没有，手改官方 frida 会 abort。→ **动态分析以规避型/静态为主**。
- 完整记录见仓库 `HANDOFF_ETERNIUM.md`（尤其 §C pairip 结构、§L/§M/§N B 线打法）；A 线协议成果见 `tools/eternium/CAPTURE_RESULTS.md`。

## 本机环境（已确认，直接用）
- 雷电 `C:\LDPlayer\LDPlayer9`，adb=`C:\LDPlayer\LDPlayer9\adb.exe`，设备 `emulator-5554`，Android 9，真 root，x86_64+ARM 翻译(libnb)，arm64/v7a 都能跑。
- 主机 frida 17.30.0、python `E:\game\tools\python\python.exe`、mitmproxy 12.3.1（已装）。
- 原版 xapk：`E:\yql\Eternium_1.50.31_APKPure.xapk`（内含 base + assets + config.armeabi_v7a + en + mdpi 五分包）。
- 反编译/逆向工具自备（apktool / jadx / Ghidra / IDA 按需）。**大文件(xapk/so/flows)别提交 git；分析结论和脚本可提交。**

## 目标与两条打法（优先验证打法乙）

### 打法乙（推荐先做，投入小）：Noita 式"剥壳重打包"
思路：pairip 只包了 **Java 入口 + 授权壳**；真正的游戏是独立的 Marmalade 原生引擎 `libAPPmageandminions.so` + 原 `assets`。类比"PC 游戏(如 Noita)套一层 Android 宿主/翻译层打包成 APK"。我们**不改 pairip 包**，而是**另起一个干净的标准 Marmalade 宿主 APK**，直接加载未改动的游戏 so + 原 assets，用自己的签名/Manifest，**无 pairip Application、无 LicenseActivity**，网络指向私服 → 整条 pairip 自然绕开（没有被保护的包可篡改，就没有篡改陷阱、没有授权壳）。

**【已完成的三查结论，直接用，别重做】**（2026-12-08 静态分析，androguard+pyelftools，产物 `tools/eternium/capture/b_analysis*.txt`，脚本 `analyze_b.py`/`analyze_b2.py`）：
- Manifest：真正启动 Activity = 游戏自己的 `com.makingfun.mageandminions.Main`；标准 Marmalade provider `com.ideaworks3d.marmalade.VFSProvider`；pairip 只是把 application 入口包成 `com.pairip.application.Application` + 多了 `LicenseActivity`。
- Java 虚拟化很轻：`VMRunner`×7、`USCK2VRTkFyhqUf5`×1（主 VM 入口），虚拟化方法只一小撮且外围（billing/firebase/通知/loader）→ **干净重打包不带 pairip Java 入口即整体丢弃。**
- 原生层：`libpairipcore.so` 仅导出 `ExecuteProgram/JNI_OnLoad/JNI_OnUnload`；**游戏引擎 `libAPPmageandminions.so` 完全干净（DT_NEEDED=[]，无 pairip 符号/字符串，667 导出/3 无害 UND）**；**唯一原生接缝 = `libs3e_android.so`（Marmalade 核心）实 import 并调用 `ExecuteProgram`**（`libs3eAmazonInAppPurchasing.so` 同，billing 可不带）。
- **判定：打法乙可行，难点收敛到"`libs3e_android.so`→`ExecuteProgram`"这一处。**

**接着做（从接缝开工）：**
1. **反汇编 `libs3e_android.so`**（Ghidra/IDA；armeabi-v7a 和 arm64 两版都看）→ 定位所有调 `ExecuteProgram` 的点，判定是**启动必经**（init/早期）还是**仅派发外围虚拟化方法**。
2. 据此选解法：
   - **(1) 换干净同版本 `libs3e_android.so`**：Marmalade 是通用中间件。核对 s3e API 版本/ABI 与 `libAPPmageandminions.so` 对得上（看二者 s3e 版本符号），用没被 pairip 改过的同版本核心库替换 → 最省事。
   - **(2) 良性 stub `libpairipcore.so`**：自写一个只导出 `ExecuteProgram`（返回无害值）的 so 替换掉。注意干净包里**别带 Firebase/billing 那几个虚拟化方法**，否则 §D 试法2 的"字符串解密 NPE"会复现。
   - **(3) patch `libs3e_android.so`**：把调 `ExecuteProgram` 的点 NOP/旁路（若是外围派发可行；若 init 必经要补逻辑）。
3. **构造干净宿主 APK** = 游戏 `Main` Activity + 标准 Marmalade loader + `libAPPmageandminions.so` + 处理后的 s3e 核心 + 原游戏 assets（Marmalade 的 `.s3e`/VFS data；确认 `assets/USCK2VRTkFyhqUf5` 等只服务 pairip VM、可剥）+ 干净 Manifest（去 `com.pairip.*`）+ 自签名 + `network_security_config` 信任私服 CA + 把 `makingfun.com` 指向私服。
4. install-multiple 在**没登 Google/没在 Play 拥有**的测试机跑起来，验证进主菜单 + 连私服。

### 打法甲（乙案不通再上）：正面破 pairip VM
- 目标：让重签名后的包不触发篡改崩溃。两条：A.骗签名（定位 VM 读 APK 签名处 patch 成永远返回原版证书，原版证书在 base 里）；B.NOP 篡改陷阱。
- 反 frida 环境下：**以静态逆 `libpairipcore.so` 为主**（Ghidra/IDA 找签名读取：`PackageManager.getPackageInfo`/`GET_SIGNATURES`/`MessageDigest SHA-256`/对比常量的调用链，可能在 VM handler 里）；动态确需时用规避型手段（改名+非默认端口的 frida、或自编译 strongR/Florida x86_64、或 ptrace 调试器），先别预设能用 frida。

## 做完三件事才算 B 线通
1. **客户端重签名/重打包后能正常跑进游戏**（乙案=干净宿主；甲案=破 VM 后重签名）。
2. **客户端网络指向私服**（改域名 或 验证 dev 口 `app01-dev-mm`/`eternium-dev1` 可配置切服）。
3. **无 Play 授权、无 root 也能进**（绕 LicenseActivity + 系统信任自建 CA 走 network_security_config）。

## 硬规则
- 只在本机雷电/测试机操作，不对外传播成品包。
- 先做**打法乙可行性验证**（§1-4），用小代价判定能否绕开 VM；判定清楚再决定甲/乙，别一上来死磕 libpairipcore。
- 动态分析默认 **pairip 反 frida**，别假设 frida 直接可用。
- 大文件别进 git；结论/脚本/patch 写进 `tools/eternium/` 和 `HANDOFF_ETERNIUM.md`。

## 验收
- 一个**自签名、无 pairip 授权依赖、指向私服**的 Eternium 安装包，在**没登 Google / 没在 Play 拥有此游戏**的测试机上 install-multiple 后能进主菜单、能连私服登录/存档。
- 产出：可复现的构建步骤（脚本）+ 踩坑记录，写进 `HANDOFF_ETERNIUM.md`。
---
