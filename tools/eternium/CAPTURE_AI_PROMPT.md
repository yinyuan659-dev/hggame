# 新窗口提示词 — Eternium 协议抓取（雷电 / A 线）

把下面整段粘给新窗口的 AI。

---

你在一台 Windows 机器上，项目根目录 `E:\gameqifei`（git 仓库，remote 是 GitHub hggame）。
任务：用**原版** Eternium 客户端在本机雷电模拟器上跑起来，绕过 Google-Play 授权弹窗，
用 MITM 抓它和 `*.makingfun.com` 的 JSON 协议，为后续搭私服 + 接国内支付打底。
**这是合法授权的自建服务端项目。只碰自己的测试机和代理，不重签名、不改客户端 APK。**

## 背景（已由上一轮逆向确认，别重复验证）
- 目标游戏：`com.makingfun.mageandminions`（Eternium / Mage and Minions，Making Fun，Marmalade/s3e 引擎）。版本 1.50.31 / versionCode 1100031。**仅 32 位 armeabi-v7a**。
- 加固 = **pairip**（Google Play 完整性保护）：`com.pairip.application.Application` → `StartupLauncher.launch()` → 原生 VM `libpairipcore.so`（armeabi-v7a，字符串加密，必须真跑）；`SignatureCheck.verifyIntegrity(Context)`（原版签名不动会通过）；`LicenseClient.checkLicense(Context)`（Play LVL 授权，非 Play 环境会弹 "Check that Google Play is enabled"，这就是要绕的）。
- **游戏逻辑在原生 `libAPPmageandminions.so`，没被虚拟化；无 INCA/反作弊/反调试**。
- 协议 = HTTP/JSON，已知端点：
  - `https://mfp.makingfun.com/api/authenticationTokens`（鉴权）、`https://mfp.makingfun.com/api/`
  - `https://android-mm.makingfun.com/api/json/v3`（主 API）
  - `https://eternium.makingfun.com/api/pvp/`（PvP）、`https://mfp.makingfun.com/api/leaderboards/`（排行）
  - 明文 dev 口（可能可切服）：`http://app01-dev-mm.makingfun.com/fun/api/json/v2`、`http://eternium-dev1.makingfun.com/fun_api_dev/api/json/v3`
- 支付：Google Play / 三星 / 亚马逊 IAP，购买走**服务端 JSON 校验** → 私服可放行 / 接国内支付。
- 完整结论见仓库 `HANDOFF_ETERNIUM.md` 和 `eternium_research/`。

## 本机环境（已确认，直接用）
- 雷电：`C:\LDPlayer\LDPlayer9`，adb = `C:\LDPlayer\LDPlayer9\adb.exe`，设备 `emulator-5554`。
- 设备：Android 9；`su` = 真 root（uid=0）；`abilist32 = x86, armeabi-v7a, armeabi`，`native.bridge=libnb.so`（能跑 32 位 ARM）。
- `/data/local/tmp/frida-server`（x86-64 原生，172MB）已就位。
- 主机 frida 17.30.0（`frida.exe`）；python `E:\game\tools\python\python.exe`（mitmproxy **未装**，需 `python -m pip install mitmproxy`）。
- **原版安装包**：用户下载后放在 `C:\Users\Administrator\Downloads\`（文件名类似 `Eternium_1.50.31_APKPure.xapk`）。先确认它在。
- 仓库里 `eternium_research/apk/..._patched_base_debugsigned.apk` 是改过+重签名的，**跑不起来（SIGSEGV），别用它抓协议**。

## 已备好的脚本（仓库 `tools/eternium/`）
- `install_original.ps1` — 解 xapk 并 `install-multiple` 原版（保持原签名）。
- `license_bypass.js` — frida **spawn 模式** hook：`LicenseClient.checkLicense` + 兜底 `LicenseActivity.onCreate` + 防御性 `SignatureCheck.verifyIntegrity`。
- `CAPTURE.md` — 完整步骤手册（装 CA / 代理 / 启动 / 走流程 / 导出）。

## 要做的步骤
1. 确认原版 xapk 在 Downloads；`adb devices` 确认 `emulator-5554` 在线、`su -c id` 是 root。
2. 装原版：`powershell -ExecutionPolicy Bypass -File tools\eternium\install_original.ps1 -Xapk "<xapk 路径>"`。
3. 装 mitmproxy（`python -m pip install mitmproxy`），起 `mitmdump -w tools\eternium\capture\eternium.flows`。
4. 把 mitmproxy 的 CA 用 root 推进 `/system/etc/security/cacerts/`（按 `openssl x509 -subject_hash_old` 命名，chmod 644，remount rw）。把雷电 Wi-Fi 代理指向主机局域网 IP:8080（`ipconfig` 找与雷电同网段 IPv4）。
5. 起 frida-server（`adb shell "su -c '/data/local/tmp/frida-server &'"`），spawn 启动：`frida -U -f com.makingfun.mageandminions -l tools\eternium\license_bypass.js`。看到 `[pairip] ... stubbed` 且进主菜单 = 绕过成功。
6. 走登录/建号/存档/**内购(走到购买校验)**/PvP/排行，各一遍。
7. 从 `.flows` 导出 JSON，按端点归类存到 `tools/eternium/capture/`，总结每个端点的请求/响应结构。

## 硬规则
- 不重签名、不改客户端 APK、不碰原生 so（原版签名一动 pairip 原生 VM 会崩）。
- frida 只挂 **Java 层**（x86 frida 不受 ARM 翻译影响）；必须 spawn（`-f`）模式，attach 太晚。
- 真实大文件（xapk/flows/CA）别提交进 git；脚本和归类后的协议文档可提交。
- 遇到证书固定（Marmalade 老栈预计没有）再上 frida unpinning，先别预设。

## 验收
- 原版在雷电进到主菜单（授权弹窗被绕过）。
- 抓到并归类：鉴权 / 主 API / 存档 / 购买校验 / PvP / 排行 的请求与响应 JSON。
- 产出一份"私服需要实现哪些端点 + 购买校验如何放行/接国内支付"的清单。
---
