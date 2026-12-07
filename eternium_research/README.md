# Eternium pairip 研究包（2026-12-07）

目标游戏：`com.makingfun.mageandminions`（Eternium，Making Fun，Marmalade/s3e 引擎，**仅 32 位 armeabi-v7a**）。
加固 = **pairip**（Google Play Automatic Integrity Protection）。

完整分析见仓库根目录 `HANDOFF_ETERNIUM.md`（§第二轮实测 2026-12-07）。本目录只放可复现的产物。

## 目录
- `pairip_patches/` — 对 pairip 的 smali 补丁（DEX-only 基线，`apktool d -r` 解出的 smali）
  - `pairip/SignatureCheck.smali` — `verifyIntegrity` 开头加 `return-void`（绕 Java 签名校验）
  - `pairip/StartupLauncher.smali` — **未改**（保留 `launch()`→VMRunner.invoke，VM 必须真跑，否则字符串加密失效）
  - `licensecheck/LicenseClient.smali` — `checkLicense` 开头加 `return-void`（绕 Play 授权弹窗）
- `apk/eternium_1.50.31_patched_base_debugsigned.apk` — 上述补丁 + debug key 重签名后的 **base.apk**（76MB）。
  - ⚠️ 这是 **DEX-only + Java stub** 版本，**跑不起来**：pairip 原生 VM(`libpairipcore.so`)检测到重签名 → SIGSEGV。留作基线/对照。
  - 另 4 个分包(assets 475MB / config.armeabi_v7a / config.en / config.mdpi)来自公开 APKPure xapk 原版，未改动，体积太大未入库，需从 `Eternium_1.50.31_APKPure.xapk` 解出。

## 核心结论（一句话）
**光 stub Java 层 + 重签名不行**：pairip 用原生 VM 做**字符串加密**（连 `google_app_id` 资源名都要 VM 运行时解密），所以 VM 必须跑；但一重签名，`libpairipcore.so` 的原生防篡改就 SIGSEGV。
→ 真正要破的是 **libpairipcore 的签名绑定**（需 root+frida 动态定位后 patch）。**偏难但有界**（游戏逻辑没虚拟化、无 INCA 式运行时反 frida）。

## 复现：从原版 xapk 生成补丁包
```bash
# 1) 解 xapk
unzip Eternium_1.50.31_APKPure.xapk -d /tmp/eternium
# 2) DEX-only 解包（保留 resources.arsc，只解 smali）
java -jar apktool.jar d -r -f -o /tmp/eternium_dexonly /tmp/eternium/com.makingfun.mageandminions.apk
# 3) 应用 pairip_patches/ 里的 3 个 smali（覆盖对应文件）
# 4) 重建 + 对齐 + 签名（5 个分包同一 debug key）
java -jar apktool.jar b -f /tmp/eternium_dexonly -o base.apk
zipalign -p -f 4 base.apk a.apk && mv a.apk base.apk
apksigner sign --ks ~/.android/debug.keystore --ks-pass pass:android \
  --ks-key-alias androiddebugkey --key-pass pass:android base.apk
# 其余 4 分包同样 zipalign+apksigner（同 key）
# 5) adb install-multiple base.apk assets.apk config.armeabi_v7a.apk config.en.apk config.mdpi.apk
```

## 下一步（见 HANDOFF_ETERNIUM.md §H/§I）
先 root 一台 32 位机（Windows 雷电开 root / 旧红米）→ 装**原版** → frida stub `LicenseClient.checkLicense` → 系统 CA → MITM 抓 `*.makingfun.com` JSON（私服+支付）。无 root 去 pairip 作为独立攻坚。
