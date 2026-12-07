# libpairipcore.so 逆向笔记

- 文件：`lib/armeabi-v7a/libpairipcore.so`，ELF 32-bit ARM，583024 bytes，**stripped**。
- 来源分包：`config.armeabi_v7a.apk`（原版，未改）。

## 导出符号（只有 3 个）
| vaddr | size | name |
|---|---|---|
| 0x64074 | 1940 | `ExecuteProgram`  ← `VMRunner.executeVM([B,[Obj)` 对应的 native |
| 0x87bfc | 6476 | `JNI_OnLoad` |
| 0x89548 | 952  | `JNI_OnUnload` |

## 崩溃点（重签名后触发）
- 重签名 + 仅 stub Java(SignatureCheck/LicenseClient) + 保留 StartupLauncher → 启动即崩：
  ```
  F libc : Fatal signal 11 (SIGSEGV), code 1 (SEGV_MAPERR), fault addr 0xb7e80000
  #00 pc 0003f278  libpairipcore.so
  ```
- `0x3f278` 不在导出函数里（在 VM 内部/辅助例程）。fault addr `0xb7e80000` 是个高位非法地址 → 像"签名错 → 算出错误指针 → 解引用崩"的 tamper trap，而非简单 `if(sig!=exp) exit`。

## 混淆情况
- `izz`（全字符串扫描）**搜不到** signature/getPackageManager/GET_SIGNATURES/SHA-256/getPackageInfo 等关键词 → **字符串全加密**。
- VM 字节码在 `assets/USCK2VRTkFyhqUf5`，`VmDecryptor.decrypt([B, versionCode=0x10c8ff(=1100031), debug)` 解密 —— **解密 key 用 versionCode，不用签名**，所以字节码解密与签名无关；签名崩溃是独立 trap。

## 破解方向（未完成，需 root+frida）
1. 动态：root 32 位机 + frida，trace `ExecuteProgram`/`JNI_OnLoad` 里对 APK 签名的读取（JNI 调 `getPackageInfo(GET_SIGNATURES)` 或直接解析 APK 签名块），定位比较/分支点。
2. 静态 patch：把签名读取改成永远返回原版证书（SHA-256 `zNUExd3Y+ourOEMMTunhlvBwwjund++XtykIOhL4/xA=`，原版证书 DER 在 `/tmp/eternium/com.makingfun.mageandminions.apk` 的 META-INF 里），或把 trap 分支 NOP。
3. 验证：patch 后的 `libpairipcore.so` bind-mount/替换进分包，重签名包能跑起来即成功。

## 工具
- rizin（`/opt/homebrew/bin/rizin`）可用；无 r2/capstone/arm objdump。
- `rizin -q -c "s 0x3f278; af; pdf" libpairipcore.so`（stripped，af 可能需手动指定函数边界）。
