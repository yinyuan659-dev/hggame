# Eternium 无 root 分发 — Mac (M3) 验证交接

**目标**：在 Apple Silicon (M3) Mac 的 **原生 arm64 Android 模拟器** 上验证 **VA 容器签名伪装** 路线——让 Renjana 跑未改动的原版 Eternium，过 pairip，进主菜单。这是 x86 模拟器(LDPlayer/MuMu)做不到的，因为它们的 ARM 翻译层会让 Renjana 的 Pine inline-hook 崩溃(`0xdead0000`)；M3 原生 arm64 没有翻译层。

---

## 为什么走这条路（前面已验证/排除的结论）

| 路线 | 结论 |
|---|---|
| 乙 解密烘焙 libs3e | **死** — pairip VM 按加载基址做运行时重定位，静态烘焙把 dump 基址(`0x0b9bc000`)的 8 个绝对指针冻死，换基址(`0x0b4bc000`)崩 `0xbf08` |
| 甲-B NOP native 陷阱 | **死** — APK 签名被揉进 pairip VM 运算当密钥；重签名→VM 算出野地址 `0xce800000` 崩，无单点可 NOP |
| VA on LDPlayer/MuMu | **环境死** — Renjana(Pine) 在 x86+翻译层崩 `0xdead0000`；NewBlackBox 不支持分包(克隆后列表空) |
| **VA on M3 原生 arm64** | **本次要验证** — 原生 ARM，Pine 应正常；原版不改签名→pairip VM 拿到真 MF 证书→算对地址 |

**关键事实**：原版 MF 签名的 Eternium 在 LDPlayer 上**能过 pairip、进到主菜单(角色 Muna)**——所以 pairip 本身没问题，问题只在"重签名/改包就破坏 VM 的签名输入"。VA 的价值 = **不改包、不重签名**地跑原版，并伪造 GMS 绕 Play 授权(LVL)。

---

## 要拷到 Mac 的文件（在本机 `tools/eternium/MAC_TRANSFER/`）

| 文件 | 用途 | 大小 |
|---|---|---|
| `Renjana-arm64-v8a.apk` | VA 容器宿主(支持分包+签名伪装+反检测) | 53 MB |
| `Eternium_1.50.31.xapk` | 原版(MF 签名) xapk，内含 base+config.armeabi_v7a+assets+en+mdpi 五分包 | 534 MB |
| `NewBlackBox.apk` | 备用 VA(若 Renjana 在 AVD 上仍不稳) | 7 MB |

> 这些是大文件，不在 git 里。用 U 盘/网盘/scp 拷到 Mac。协议抓取成果见 git 里 `tools/eternium/CAPTURE_RESULTS.md`(已完成，私服照它搭)。

---

## Mac 上的步骤

### 1. 建原生 arm64 AVD
- 装 Android Studio。
- SDK Manager 装 **arm64-v8a 系统镜像**，优先 **"Google Play" 或 "Google APIs" 镜像**(给 pairip 的 LVL；API 33/34)。
- 建 AVD 时确认 ABI = `arm64-v8a`(M3 原生跑，不要 x86 镜像)。
- 启动 AVD。`adb devices` 确认在线。

### 2. 解开 xapk 取分包
```bash
unzip Eternium_1.50.31.xapk -d eternium_splits
# 得到 com.makingfun.mageandminions.apk, config.armeabi_v7a.apk, config.en.apk, config.mdpi.apk, assets.apk
```

### 3. 装原版 + Renjana
```bash
# 原版(MF 签名，保持原样，别重签)
adb install-multiple -r eternium_splits/com.makingfun.mageandminions.apk \
  eternium_splits/config.armeabi_v7a.apk eternium_splits/config.en.apk \
  eternium_splits/config.mdpi.apk eternium_splits/assets.apk
# Renjana 容器宿主
adb install -r -g Renjana-arm64-v8a.apk
```
> 若 AVD 带 Play：登录一个 Google 账号。原版可能需要该账号"拥有"过(免费)才过 LVL——或靠 Renjana 的 GMS 伪装绕过(Renjana 默认开 Spoof Signature / Anti-Detection / GMS / Device Fingerprint)。

### 4. Renjana 克隆并运行
- 打开 Renjana → 授权存储(`MANAGE_EXTERNAL_STORAGE`，设置里给)。
- Apps 页搜 **Eternium** → 点一下克隆(默认开签名伪装：伪装成原厂 MF 证书)。
- 克隆后点启动。

### 5. 验收(关键判定)
- ✅ **进到主菜单/游戏世界** = pairip 在容器里被真签名骗过 + VM 正常解密重定位 → **路线成立**。
- ❌ 崩 `0xce800000` 类 = 签名伪装没到 native 层(VA 只 hook 了 Java PackageManager，pairip 原生直接读了 APK 签名块)→ 记录 tombstone，考虑换 VA 或加 native 签名 hook。
- ❌ 崩 `0xdead0000`(libpine) = AVD 不是真原生 arm64(检查镜像 ABI / 有没有被 Rosetta 混跑)。
- ❌ NOT_LICENSED 弹窗 = 签名过了但 Play 授权没绕过 → 在 Renjana 里开/修 GMS 伪装，或 hook `com.pairip.licensecheck.LicenseClient.checkLicense`。

### 6. 过了之后：指私服
- 容器内改 host 指私服(`android-mm.makingfun.com` → 私服 IP)，装自建 CA 走 `network_security_config`。
- 协议**100% 复用手机端**(`CAPTURE_RESULTS.md`：`/api/json/v3` 的 `mfmessage` 信封、`startup`/`updateProfile`(zlib)/`popMessages`/`getGameEvents` 等)。

---

## 若 Renjana 在 AVD 上也不稳(WorkManager/Room 路径 bug)
- 换 **NewBlackBox**，但它**不支持分包** → 先用 APKEditor 把五分包合并成单 APK 再导入。
  - 注意：APKEditor 合并会**重签名** → 丢 MF 签名 → pairip 仍会崩。所以 NewBlackBox 这条仅当 Renjana 彻底不可用时的下策，且需要 NewBlackBox 自己能把签名伪装回 MF(多数做不到)。
- **首选始终是 Renjana**(分包 + 伪装原厂签名，正好满足 pairip)。

---

## 一句话交接
M3 原生 arm64 跑 Renjana，克隆**不改签名的原版 Eternium**；原版的真 MF 证书喂给 pairip VM，它就能正常解密+重定位，进游戏——这是 x86 模拟器因翻译层杀 Pine 而做不到的那一步。进了主菜单即验证成功，然后改 host 指私服复用已抓好的手机协议。
