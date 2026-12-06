# 在 Apple Silicon Mac 上搭原生 arm64 环境提取数值表（问题 4 接力）

> 目标：在**原生 arm64**的安卓里跑 Star Sailors，用 **Zygisk-Il2CppDumper / 原生 Frida** 在 INCA 解密后拿到 247 张数值表的真实数值。
> 为什么必须这样：游戏只有 arm64 库，x86 模拟器（雷电等）走 ARM 转译，Frida/Zygisk 够不到被转译的 il2cpp（详见 `tools/TABLEDATA_RECON.md`）。Apple Silicon Mac 上 arm64 镜像**原生运行**，这堵墙就没了。
>
> 包名：`com.com2usholdings.starsailors.android.google.global.normal`

---

## 0. 前置
- 一台 **Apple Silicon Mac**（M1/M2/M3/M4）。
- 磁盘留 ~30GB。
- 游戏安装包（arm64 XAPK，仓库外；即 `Star+Sailors..._APKPure.xapk`，内含 base.apk + base_assets.apk + config.arm64_v8a.apk）。

---

## 1. 装 Android Studio + arm64 系统镜像
1. 下载安装 **Android Studio**（developer.android.com/studio）。
2. 打开 **SDK Manager → SDK Platforms → 勾 "Show Package Details"**，选一个 API（推荐 **API 33 / Android 13** 或 **API 34**）下的 **"Google APIs ARM 64 v8a System Image"**（或 **AOSP ARM 64**，AOSP 更易 root、无 Play 干扰）。
3. 同时在 **SDK Tools** 里确认装了 **Android SDK Platform-Tools**（含 `adb`）。
4. 把 platform-tools 加进 PATH（方便命令行）：
   ```bash
   export PATH="$HOME/Library/Android/sdk/platform-tools:$HOME/Library/Android/sdk/emulator:$PATH"
   ```

## 2. 建并启动 arm64 AVD
1. **Device Manager → Create Device** → 选 Pixel 机型（无所谓）→ **System Image 选上一步的 arm64 镜像** → 完成。
2. 启动它。首启确认 `adb devices` 能看到 `emulator-5554`。
3. 确认是原生 arm64：
   ```bash
   adb shell getprop ro.product.cpu.abi      # 应为 arm64-v8a
   adb shell getprop ro.build.version.sdk
   ```

## 3. 给 AVD 装 Magisk（Zygisk 的前提）——用 rootAVD
> AOSP/Google-APIs 镜像（非 Play）可被 rootAVD 打补丁；**不要用带 Google Play 的镜像**（那种 ramdisk 不好 patch）。
1. 克隆 **rootAVD**：
   ```bash
   git clone https://github.com/newbit1/rootAVD.git
   cd rootAVD
   ```
2. 列出可 patch 的 ramdisk：
   ```bash
   ./rootAVD.sh ListAllAVDs
   ```
   找到你那个 arm64 AVD 的 `ramdisk.img` 行，复制它给出的完整命令，形如：
   ```bash
   ./rootAVD.sh system-images/android-33/google_apis/arm64-v8a/ramdisk.img
   ```
3. 执行该命令 → 它会把 Magisk 打进 ramdisk 并重启 AVD。
4. 重启后，AVD 里会出现 **Magisk** app。打开它，按提示完成安装（可能需再重启一次）。

## 4. 开 Zygisk + 装隐藏（可选但建议）
1. Magisk app → **设置 → 打开 Zygisk** → 重启 AVD。
2. （可选）装 **Shamiko**（Zygisk 模块）隐藏 root；Magisk 的 **DenyList/Enforce DenyList** 把游戏包名加进去，降低被 INCA 检测的概率。

## 5. 装 Zygisk-Il2CppDumper
1. 到 **github.com/Perfare/Zygisk-Il2CppDumper → Releases**，下载最新的 **zip（Magisk 模块）**，适配 **arm64**。
2. Magisk app → **Modules → Install from storage → 选该 zip → 重启**。
3. **配置目标包名**：该模块通过一个配置文件指定要 dump 的 app。按其 README：
   - 一般是 app 第一次启动时自动 dump 到该 app 的 `files/` 目录；
   - 若需指定目标，编辑模块目录下的配置（如 `/data/adb/modules/zygisk-il2cppdumper/...` 或其说明的位置），把包名设为 `com.com2usholdings.starsailors.android.google.global.normal`。以 Release 页 README 为准。

## 6. 装游戏（arm64 XAPK）
XAPK 是分包，用 `install-multiple`：
```bash
# 先从 XAPK 解出三个 apk（unzip 即可），然后：
adb install-multiple -r base.apk base_assets.apk config.arm64_v8a.apk
```
或在 AVD 里装 **SAI (Split APKs Installer)** 直接装 XAPK。
> 网络：**让 AVD 正常联网**（不要改 hosts 指向自建服），这样游戏从官方 CDN 下载真实的加密 tabledata，INCA 在进程内解密，dumper 才能拿到。

## 7. 跑游戏 → 让它加载数值表 → 取 dump
1. 启动游戏，过 Hive 登录/条款，进到**资源下载**，一直到**进标题/大厅**（数值表在这期间被下载+解密+加载）。
2. 取 Zygisk-Il2CppDumper 的产物（在游戏 app 的 files 目录；需 root 读）：
   ```bash
   adb shell su -c "ls -la /data/data/com.com2usholdings.starsailors.android.google.global.normal/files"
   adb shell su -c "cp /data/data/com.com2usholdings.starsailors.android.google.global.normal/files/{dump.cs,script.json,il2cpp.so,global-metadata.dat} /sdcard/"
   adb pull /sdcard/dump.cs ./ ; adb pull /sdcard/script.json ./
   adb pull /sdcard/il2cpp.so ./ ; adb pull /sdcard/global-metadata.dat ./
   ```
   `dump.cs` / `script.json` 里有**真实方法地址与字段偏移**（INCA 解密后的）。

## 8. 取真实表数据（两条，任选）

### 路 A（推荐，最直接）：原生 arm64 Frida 调 GetTableText → 明文
1. 下载 **arm64 的 frida-server**（github.com/frida/frida/releases，`frida-server-<ver>-android-arm64`），推到设备并后台运行：
   ```bash
   adb push frida-server-XX-android-arm64 /data/local/tmp/frida-server
   adb shell su -c "chmod 755 /data/local/tmp/frida-server; /data/local/tmp/frida-server &"
   pip install frida-tools frida-il2cpp-bridge   # Mac 上
   ```
2. 用仓库里现成的 **`tools/il2cpp-bridge.js` + `tools/gadget_probe.js`（GetTableText hook 原型）** 改成"对 `Sailor.TableDataPatch` 循环调用 `GetTableText(表名)` 并写文件"的脚本，然后：
   ```bash
   # 游戏已在大厅时 attach（原生 arm64，Frida 这次能通）
   frida -U -n "Star Sailors" -l dump_tables.js
   ```
   > 表名清单 = `server/src/StarSailors.Shared/Tables/*.g.cs` 去掉 `.g.cs`（247 张）。`GetTableText` 的入参类型用 il2cpp-bridge 打印方法签名后确定；也可直接 **hook** `GetTableText` 让游戏自然调用时捕获返回值（`gadget_probe.js` 里已有雏形）。
3. 把 247 份明文表存到 `cdn_mirror/tabledata_json/`。

### 路 B：用 dump 的偏移从内存对象读值
- 用 `script.json`/`dump.cs` 的字段偏移 + il2cpp-bridge 定位 `Sailor.Table.*` 类的实例数组，按偏移读 `Value1/Value2/...`。比路 A 费事，路 A 可行时不必。

## 9. 导入数据库
- 用仓库 `tools/extract_tables.py`（若 dumper 直接给到 bundle/TextAsset）或自写 `import_tabledata.py`：把每张表 JSON 按 `server/src/StarSailors.Shared/Tables/*.g.cs` 的列定义，写入 PostgreSQL `gm_table_row`（通用）+ 重点表（`gm_game_const`、`gm_gacha_rate` 等）。
- 验收：至少 `TCharacterStat`、`TGacha`、`TGameConst` 导入成功、数值非 0。

---

## 10. 排错
- **游戏检测到 root/Zygisk 直接退**：Magisk 开 **Enforce DenyList** 并把游戏包名加入；装 **Shamiko**；Zygisk-Il2CppDumper 本身在进程内、通常能过外部注入检测，但若仍被杀，优先靠 DenyList/Shamiko 隐藏。
- **rootAVD 失败**：确认选的是 **AOSP/Google-APIs（非 Play）arm64** 镜像；换 API 版本重试。
- **Frida attach 被杀**：确认是**原生 arm64**（`ro.product.cpu.abi=arm64-v8a`）；用改名的 frida-server + DenyList。
- **游戏下载不到 tabledata**：确认 AVD 正常联网、系统时间正确、未改 hosts。

## 11. 本仓库可直接复用的东西
- `tools/il2cpp-bridge.js` — frida-il2cpp-bridge（已下好）。
- `tools/gadget_probe.js` — `Sailor.TableDataPatch` 定位 + GetTableText hook 原型。
- `tools/frida_run.py` — attach + 注入脚本的 Python 驱动（改成 arm64/`-U` 即可）。
- `tools/extract_tables.py` — 拿到 Unity bundle 时用 UnityPy 导出 TypeTree→JSON。
- `tools/TABLEDATA_RECON.md` — 完整侦察结论（URL、AES256、加固层级、为什么必须原生 arm64）。
