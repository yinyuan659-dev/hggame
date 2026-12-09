# Eternium 协议抓取（A 线）— 雷电 LDPlayer9 操作手册

目标：用**原版**客户端（签名不动，pairip 原生 VM 放行）跑起来，frida 绕掉 Google-Play 授权弹窗，
MITM 抓 `*.makingfun.com` 的 JSON 协议（鉴权 / 存档 / **购买校验** / PvP / 排行），为私服 + 国内支付打底。
**只碰自己测试机 / 代理，不重签名、不改客户端。**

## 环境（本机已确认）
- 雷电 `C:\LDPlayer\LDPlayer9`，设备 `emulator-5554`
- Android 9；`su` = root；`abilist32 = x86, armeabi-v7a, armeabi`，`native.bridge=libnb.so`（能跑 32 位 ARM）
- frida-server（x86-64，原生）已在 `/data/local/tmp/frida-server`
- 主机 frida 17.30.0（`frida.exe`）、python `E:\game\tools\python\python.exe`
- adb：`C:\LDPlayer\LDPlayer9\adb.exe`

## 步骤

### 1. 装原版（签名不动）
```powershell
powershell -ExecutionPolicy Bypass -File tools\eternium\install_original.ps1 -Xapk "C:\Users\Administrator\Downloads\Eternium_1.50.31_APKPure.xapk"
```

### 2. 装系统 CA（root，让 app 信任 MITM 证书）
需要 mitmproxy 的 CA（见第 3 步生成 `~/.mitmproxy/mitmproxy-ca-cert.cer`）。
Android 系统信任库按 subject hash 命名：
```powershell
$adb="C:\LDPlayer\LDPlayer9\adb.exe"
# 计算 hash 后的文件名（openssl）：openssl x509 -subject_hash_old -in mitmproxy-ca-cert.cer
# 产物例如 c8750f0d.0，推到系统库：
& $adb root; & $adb remount
& $adb push <hash>.0 /system/etc/security/cacerts/<hash>.0
& $adb shell "chmod 644 /system/etc/security/cacerts/<hash>.0"
& $adb reboot   # 或者直接 su 下 mount -o remount,rw /system 再放
```
（Marmalade 老栈，预计**无证书固定**；若有再上 frida unpinning。）

### 3. 起 MITM 代理（主机）
```powershell
E:\game\tools\python\python.exe -m pip install mitmproxy   # 若未装
# 抓并存流
mitmdump -w tools\eternium\capture\eternium.flows --set stream_large_bodies=10m
```
把雷电的 Wi-Fi 代理指向**主机局域网 IP:8080**（雷电设置 → 网络，或 Android 设置 → Wi-Fi → 修改网络 → 代理手动）。
主机 IP：`ipconfig` 找与雷电同网段的 IPv4。

### 4. 起 frida-server + 带绕过启动游戏
```powershell
$adb="C:\LDPlayer\LDPlayer9\adb.exe"
& $adb shell "su -c '/data/local/tmp/frida-server &'"
frida -U -f com.makingfun.mageandminions -l tools\eternium\license_bypass.js
```
看到 `[pairip] LicenseClient.checkLicense -> stubbed` 即绕过成功，游戏应进主菜单。

### 5. 走流程 + 抓协议
登录 / 建号 / 存档同步 / **内购（走到购买校验）** / PvP / 排行，各走一遍。
重点记录这些端点的请求/响应结构：
- `https://mfp.makingfun.com/api/authenticationTokens`（鉴权）
- `https://android-mm.makingfun.com/api/json/v3`（主 API）
- `https://mfp.makingfun.com/api/leaderboards/`、`https://eternium.makingfun.com/api/pvp/`
- 明文 dev 口（若客户端可切）：`http://app01-dev-mm.makingfun.com/fun/api/json/v2`、`http://eternium-dev1.makingfun.com/fun_api_dev/api/json/v3`

### 6. 导出
`mitmdump -nr tools\eternium\capture\eternium.flows -s <导出脚本>` 把 JSON 落盘，按端点归类，
供后续搭私服（账号/鉴权 → 存档 → 购买校验放行/接国内支付 → PvP/排行）。

## 坑位
- frida 必须 **spawn 模式**（`-f`）：license 校验在 `Application.attachBaseContext` 很早触发，attach 来不及。
- 若 `checkLicense` hook 没拦住还弹窗 → 脚本已兜底 hook `LicenseActivity.onCreate` 直接 finish。
- x86 frida 挂的是 **Java 层**，不受 ARM 翻译影响；全程不碰原生 so。
- 不要用仓库里 `eternium_research/apk/..._patched_base_debugsigned.apk`——那是改过+重签名的，pairip 原生 VM 会 SIGSEGV。
