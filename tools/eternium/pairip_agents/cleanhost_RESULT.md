# ✅✅✅ 64 位当前版无壳包 — 华为真机零弹窗进游戏 (2026-12-10)

**arm64 版做出来了**，华为 FNE-AN00(Android14) 上 `primaryCpuAbi=arm64-v8a` 64 位运行，**无 ABI 弹窗 + 无 billing 弹窗**，版本仍是当前 1.50.31。

## 关键：base 架构无关，90% 复用
- `zx.apkm`(1.50.31 完整 bundle) 里有 `split_config.arm64_v8a.apk` → 含 **1.50.31 的 arm64 游戏引擎** `libAPPmageandminions.so`(15.7MB)。
- **base_baked.signed.apk（烤字符串+VMRunner stub+billing 修复）是架构无关的 → 零改动复用**；en/mdpi/assets 同理。
- arm64 clean config 做法(同 v7a 配方)：换干净 arm64 libs3e + 删 libpairipcore + 删 Amazon + debug 重签。
- **libs3e 兼容性验证**：155arm64(1.5.5 干净) vs 1.50.31 arm64(带壳) 的 libs3e 导出 **518 vs 518，零差异**；干净的无 pairip 引用，带壳的有 pairip/ExecuteProgram/libpairipcore。完美 drop-in（32 位那次是 552 零差异）。
- 产物：`eternium_arm64/config.arm64_v8a.aligned.apk`(debug 签 `435712fc`)；安装 = base_baked + 这个 arm64 config + en/mdpi/assets。

## 工具
- `elf_exports.py` : ELF64 dynsym 导出对比 + pairip 引用检测
- `build_arm64_config.py` : 组干净 arm64 config 分包

---

# ✅✅ 全线打通 — 无壳包进游戏可玩 (2026-12-10)

**验收达成**：自签名、无 pairip、无 VM 依赖的无壳包在 LDPlayer 进到游戏主菜单并完全可玩（进到小镇、收到官方邮件、UI/字符串全正常）。

## 最后一关怎么过的：dump 原版 VM 解密好的字符串 → 烤回干净 DEX
1. **起 32 位 frida**：`f32x`(frida-server 17.30.0 x86) 以 root 跑，端口 27042，`adb forward tcp:27042`。
2. **Java 桥**：Frida 17 不再内置 `Java`，用 `npm i frida-java-bridge@7`(ESM `import Java from ...`) + `frida-compile` 编出 `dump_compiled.js`。
3. **dump**：attach 原版 pid，`Java.enumerateLoadedClassesSync()` 先取已加载类集合，**只读已加载的 holder 类**（绝不 `Java.use` 强加载未加载类——会拉缺失的 Amazon 类触发 CheckJNI abort 杀进程）。拿到 **45 个类 / 1515 字段全非 null** 明文（`string_values.json`）。
   - 剩 40 未加载类(50 字段)：Amazon/Samsung/Camera IAP(死代码，已删/永不触发) + 少量 androidx UI/GMS/kotlin(用到才填)。游戏里没触发 → 不影响。
4. **烤回**（`bake_strings.py` + `bake_inject.py`）：
   - 33 个无 `<clinit>` 的 holder → 追加 `<clinit>`，每字段 `const-string v0,"值"` + `sput-object`。
   - 4 个系统类(`android.os.Build` 等) = 提取误报，跳过（框架填）。
   - 3 个已有 clinit 本就算出正确值(`MultiDex`/`CCTDestination`/`SchemaManager`) = 误报，跳过。
   - 5 个已有 clinit 但字段是 pairip 填的 → 注入到现有 clinit 顶部(`.locals` 提到≥1)：`Resources.VFSPROVIDER_AUTHORITY`、`VFSProvider.CONTENT_PREFIX/AUTHORITY`、`StartupLauncher.startupProgramName`、`VMRunner.loggingEnabled`(apkPath 跳过=运行时路径)、`LicenseClient.licensePubKey/packageName`。
5. **重建+签名+装**：apktool b → zipalign → apksigner(debug key) → `install-multiple`(base_baked + cleanhost config.v7a + bbuild en/mdpi/assets，5 包同一 debug 证书 `435712fc`)。
6. **验证**：启动 → 过标题 → 加载 Hometown → 主菜单(GUEST 存档) → 进小镇/邮件。**无任何 NPE**。

## 弹窗处理 (2026-12-10 补)
- **BILLING ERROR 弹窗：已去掉。** 根因：`RequestProductInformation` 启动时调 `flagStartAsync` 因 `available=false` 抛 "billing unavailable" → catch → 回调 IabResult 码 6 → native 弹 "General failure"。改法：`RequestProductInformation` 开头直接以 `IabResult(0,"ok")`+空 `Inventory` 调 `safe_native_LIST_PRODUCTS_CALLBACK` 并 return（同 Start stub 手法）。LDPlayer+华为真机均验证无弹窗，直接进游戏世界。
- **华为真机 "此应用与最新版 Android 不兼容" 弹窗：去不掉（32位本质）。** logcat 实锤是 `DeprecatedAbiDialog`——华为 Android 14 对 **32 位 ABI(armeabi-v7a)** 的弃用警告，**与 targetSdk 无关**（已把 targetSdk 用 AXML 补丁 36→34，无效）。只在华为弹，LDPlayer 不弹，可忽略点确定进游戏。**唯一根治=做 64 位包**，但 1.50.31 无 arm64 游戏引擎(`libAPPmageandminions.so`)，仅 `155arm64.apk`(旧版 1.5.5)是 64 位干净无壳。

## 真机验证 (华为 FNE-AN00 / Android 14)
- 32 位无壳包装上即跑，进到建角色→游戏世界(法师 Dudrum)，字符串/渲染/UI 全正常。证明"华为退出"之前是 pairip/GMS/授权问题，非 32/64 ABI(该机支持 v7a)。

## 工具补充
- `patch_axml_targetsdk.py` : 直接patch 二进制 AXML 的 targetSdkVersion/minSdkVersion（manifest 为 `apktool d -r` 的二进制态时用）。

## 关键产物/脚本
- `dump_strings2.py` + `agent/dump.js`(+`dump_compiled.js`) : dump VM 解密字符串
- `bake_strings.py` + `bake_inject.py` : 烤回 smali
- `string_values.json` : 1515 个明文字符串
- 成品(本机不入 git)：`eternium_cleanbase/dist/base_baked.signed.apk`(76,847,917)

---

# 打法乙 clean-host（干净 libs3e 换核心）— LIVE RESULT (2026-12-09)

## 做到了什么（重大进展，史上最远）
从 APKMirror 取到 **Eternium 1.5.5（2020-06，pre-pairip）**，其 `libs3e_android.so`：
- **构建号完全一致** `8.6.1 [20171121133931q]`
- **导出符号 552 个，与现版 1.50.31 零差异**（0 缺失 / 0 多余）
- **无 libpairipcore 依赖、无 ExecuteProgram** → 干净原版核心，完美 drop-in

组装无壳包：剥壳 base + config（换干净 libs3e、删 libpairipcore + Amazon IAP）+ en/mdpi/assets，自签名。

实测逐关突破：
1. ❌→✅ **native 接缝解决**：干净 libs3e 加载成功，**不再 SIGSEGV/SIGILL**（这是之前所有剥壳都死的地方）
2. ❌→✅ **VMRunner 虚拟化方法**：把 `com.pairip.VMRunner` 改成 stub（`<clinit>` 不加载 pairipcore、`invoke` 返 null）→ 17 个虚拟化方法全 no-op，不再 `UnsatisfiedLinkError`
3. **Marmalade 引擎真的起来了**：logcat 见 `marmalade: Used cheats false`、s3e 扩展初始化、跑到 Google Play Billing、再到 `runOnOSTickNative` 主循环
4. billing NPE → 跳过 `s3eAndroidGooglePlayBillingStart`

## 撞到的硬墙：pairip 字符串加密（§D/§P 预警）
崩在 `Log.d(tag, null)` / `String.length()` on null：
```
sget-object v0, Lcom/google/firebase/installations/local/jDoh/opmQrRn;->XgwXOCHKxQEtLqx:String  // null
```
- holder 类（如 `opmQrRn`）= **一袋 static String 字段，全默认 null，无 `<clinit>`、无解密方法**
- **只能由 native VM（executeVM）运行时填充**，没有 Java 侧解密例程可离线复刻
- 规模：**32 个 holder 类，1491 个字符串字段**，散布 androidx/firebase/游戏代码
- VM 不跑 → 全 null → 主循环/各处级联 NPE

## 根本结论
clean-host 解决了**native 接缝**（干净 libs3e，重大突破），但撞上和其它所有打法**同一个根**：
> **pairip 的 VM（字符串解密 + 加载基址重定位）必须真跑，而 VM 被签名锁死。**

- 乙 bake：VM 做运行时重定位 → 静态烘焙基址锁死
- 甲-B：签名揉进 VM 运算 → 重签名野指针崩
- **乙 clean-host：VM 填充 1491 个加密字符串 → 跳过 VM 则全 null 崩**

三条都归结到"VM 必须跑 + VM 签名锁死"。

## 过墙只有两条（都重）
1. **让真 VM 跑**：需要可加载的 libpairipcore（解签名锁）= 硬破 VM native，已证极难
2. **离线解密 1491 个字符串**（复刻 VM 字符串解密）= 逆 VM 字节码，数周

## 性价比判断
**VA 容器（Mac 原生 arm64）仍是最优**——保留原签名让真 VM 正常跑，1491 个字符串正常解密、重定位正常，一次绕过全部三道墙。clean-host 虽然把 native 接缝彻底解决了（有独立价值：证明游戏引擎本身可无壳运行），但 Java 层字符串加密这关，等价于要逆整个 VM。

## 产物
- 干净核心：`eternium_155`/libs3e_android.so（1.5.5 v7a，已验证）
- 组装包：`eternium_cleanhost/`（base_clean + config.v7a.clean，可复现）
- 改动脚本思路：VMRunner stub + billing skip（smali）
