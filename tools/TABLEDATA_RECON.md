# 数值表(tabledata)获取 — 完整侦察报告

> 目标：拿到 Star Sailors 247 张数值表的**真实数值**（problem 4）。
> 结论：数据确实存在且可达，但被客户端 **INCA/AppGuard 加固**层层保护，自动化提取未能收敛。
> 本文记录所有已确认事实、已排除的路径、以及下一步接力建议，供后续（配专项工具时）直接续上。

---

## 1. 已确认的事实（硬结论）

- **数值表不在 3.7GB 的 serverdata bundle 里**。`cdn_mirror/emulator_cache/.../UnityCache/Shared` 的 461 个 bundle 全部是美术/角色/特效/音频（`UnityPy` 全扫，按 `m_Name` 和 `MonoScript` 类名 0 命中 247 表）。461 个全是合法 `UnityFS`。
- **数值表是独立的、加密的 Unity bundle**，由 `Sailor.TableDataPatch` 下载并解密：
  `Co_GetRemoteHash → IsNeedDownload → Co_DownloadBundle → Co_LoadAndDecryptTables → GetTableText`
  （方法名来自解密 metadata，`dumped/meta_export/methods.jsonl`，type `Sailor.TableDataPatch` type_index 2918）。
- **真实 CDN 入口**（来自内存里的已解析 UTF-16 字符串）：
  `https://sailor-fn.qpyou.cn/sailor/tabledata/Live_1.4.08/Android`
  - URL 模板常量（解密 metadata string #20068）：`https://sailor-fn.qpyou.cn/sailor/tabledata/{0}_{1}/{2}`
  - `{0}=Live`，`{1}=GoogleTableVersion=1.4.08`，`{2}=Android`。
  - 之前所有 `.../version.json` 一律 **403 (S3 AccessDenied=key 不存在)**——因为入口文件名不是 `version.json`，是 `Co_GetRemoteHash` 取的某个 hash 文件（运行时拼接，无硬编码常量）。
  - CDN 本身可达：`serverdata/.../catalog_starsailors.hash`、`webshop/showwebshop.json` 都 200。
- **加密方案**：`Co_LoadAndDecryptTables` 用 **AES256**（metadata 里有 `Aes256`/`DecryptAes`/`EncryptKey`/`EncryptIv`，局部变量 `<key>5__4`）。**密钥运行时派生**，metadata 里无硬编码明文密钥、也无文件名常量。
- **表已解密在内存**（登录进大厅后）：以 **Unity 运行时 SerializedFile/ScriptableObject** 形态存在，带 TypeTree。例：内存中可见
  `StageInfo\0ID\0GroupID\0DiffComment\0StageType\0Chapter\0...`（TStage），`BreakInfo\0...`，`ArtifactSkillLevelInfo\0...`，`DiffComment` 命中 199+ 次 = 247 表数据都在。
- **metadata 关键数**：v31，`sanity=0xFAB11BAF`，`typeDefinitionsCount=22433`（`typeDefinitions size 1974104 / sizeof 0x58`）。

---

## 2. 关键技术突破 / 踩坑（务必复用）

### 2.1 读取被保护进程内存的正确方法（极重要）
- 设备 shell(`/system/bin/sh`) 的 `$(( ))` 是 **32 位截断**！对 `0x76xxxxxxxxxx` 这种高地址，`skip=addr/4096` 会溢出成错值，`dd` 读到全 0。**必须用 `/system/xbin/busybox sh`（64 位算术）** 或在 PC 端 Python 算好偏移再传给 `toybox dd`。
  - 验证：`busybox` 算 `0x763860c53000` = 129984513781760（对）；`sh` 算 = 1623535616（错，低32位）。
- `dd` 读 `/proc/<pid>/mem` 要加 **`conv=noerror,sync`**（跳过未映射页）。
- 被动读内存（`dd /proc/pid/mem`）**不触发 AppGuard**（它只杀主动注入/Frida）。`TracerPid` 自我 ptrace 不阻止 root 的被动读。
- 大保留区（CFI shadow、GC arena，地址如 `0x763800000000` 对齐到大边界）是**稀疏未提交**的，`read=0` 正常。用 `/proc/pid/smaps` 的 `Rss` 判断真正驻留的段。**注意**：file-backed 的 libil2cpp 实例 A 可能 Rss 低但仍需纳入（指针目标）。

### 2.2 AppGuard / INCA 行为
- **Frida 被杀**：attach 报 `failed to mmap a region for the loader`；spawn + hook(ptrace/exit/kill/raise/syscall) 后仍 `process-terminated`——它用**内联 svc 系统调用**或**看门狗子进程**自杀，libc hook 拦不住。进程随后被 Android 干净重启（无 Frida）。
- **libil2cpp.so 被多重映射**：实例 A `~0x7637b0769000`（整文件 r-- 映射）、实例 B `~0x763849400000`（完整 ELF 段，含 rw data）。
- **内存 ELF 头被反 dump 篡改**：实例内存里 `e_phnum`/`e_shnum` 被改成垃圾值（2573/1024），`e_shoff` 未动。磁盘 APK 里的 `libil2cpp.so`（`newapk/extracted/config.arm64_v8a.apk` → `lib/arm64-v8a/libil2cpp.so`）ELF 头干净（`e_phnum=10, e_shnum=4`，116MB）。
- **Il2CppDumper 静态失败**：注册结构运行时填充 → `CodeRegistration=0 / MetadataRegistration=0`。

### 2.3 已做出的"合法 dump"（可复用）
- `tools/build_dump.py`：从活进程按 `VA-base` 重组实例 B 成连续映像 → `dumped/libil2cpp_live.so`（+ `.base.txt`）。
- `tools/build_fixed.py`：磁盘 .so 为底 + 活内存各段按 `p_offset` 覆盖 → `dumped/libil2cpp_fixed.so`。
- 把 `libil2cpp_live.so` 的 ELF 头/程序头用磁盘干净版嫁接、`e_shnum=0` → `dumped/libil2cpp_dumpfix.so`，**Il2CppDumper 已能识别为 dump**（输入 base `0x763849400000`），但 **auto 搜索注册仍 =0**（INCA 混淆）。

---

## 3. 未收敛的最后一步：定位 il2cpp 注册结构
- 目标：`CodeRegistration` / `MetadataRegistration` 的 VA，喂 Il2CppDumper 手动模式 → 字段偏移/方法地址。
- 已试启发式（`tools/find_registration.py`, `tools/analyze_reg.py`，基于 1.5GB 全内存快照 `dumped/memsnap.bin`）：
  - `MetadataRegistration`：按"相邻相等计数 `fieldOffsetsCount==typeDefinitionsSizesCount==22433` + 8 对可解析指针 + types 数组校验"——**0 候选**。
  - `codeGenModules`：找 `mscorlib.dll`/`Assembly-CSharp.dll` 字符串（找到多份拷贝），但**无任何指针指向它们**——codeGenModule 结构/指针未按标准布局出现。
- 结论：**INCA 对注册结构也做了混淆/按需解密**，标准 Il2CppDumper 式特征定位不到。

---

## 3b. 动态脱壳(Frida)尝试结论（已验证失败）
多轮 `frida -f` spawn + 递进 hook 全部在 resume 瞬间 `process-terminated`：
- 轮1 libc `ptrace`；轮2 + libc `exit/_exit/abort/kill/raise/tgkill`；轮3 + libc `syscall` 包装器；轮4 + `strstr/strcasestr` 躲字符串检测 + `fork/vfork` 掐看门狗 + `openat` 监控。
- 现象：钩子都成功安装，但 resume 后仅 `raise` 被调用一次即终止；**`strstr`/`openat`/`fork` hook 零命中**。
- **结论**：INCA/Hercules **完全不经 libc**——用**内联 svc 系统调用**做检测(openat/read/字符串比较)和自杀(exit_group/tgkill)，所有 libc 层 hook 无效。破它需 Stalker 级 svc 拦截或定位 patch 加固库原生检测代码（SoLibraryStart 耦合，静态 patch 不可行）。= 针对商业壳的专项研究。

## 3c. 终极发现：on-disk libil2cpp.so 被 INCA 完全加壳（静态分析不可行）
解析 `config.arm64_v8a.apk` 内 `libil2cpp.so` 的 ELF 动态符号表：**只有 `SoLibraryStart`（INCA 壳入口）是真符号**，其余 4000+ 符号名全是乱码/加密字节（如 "bcompatible.so"、随机字节），`il2cpp_*` 导出 = 0。
→ 真实 il2cpp 代码/符号在磁盘上被加密，运行时由 SoLibraryStart 解密填充。
→ **静态 + 动态也不可行**：静态二进制无符号、代码加密；内存解密后的代码继承同一份乱码符号表，无符号、无反编译器下在 100MB ARM64 里定位注册逻辑不现实。
→ 唯一出路是**先对 INCA 脱壳**（动态脱壳需破它的 inline-svc 反调试，§3b 已证难；或用针对 INCA/Hercules 的专用脱壳工具/服务）。这是独立的加壳对抗研究，不在常规逆向范围。

## 4. 下一步接力建议（按性价比）
1. **动态脱壳 + Frida**（最干净）：先破 INCA 反调试（需处理内联 svc 自杀 + 看门狗子进程，建议 `frida -f` spawn 阶段 patch `SoLibraryStart` 或用 Stalker/硬件断点）；成功后用 `frida-il2cpp-bridge` 直接循环调用 `Sailor.TableDataPatch.GetTableText(表名)` 导出 247 表明文——**抽取只需几分钟**。
2. **IDA/Ghidra 逆 `Co_LoadAndDecryptTables`**：在 `libil2cpp_dumpfix.so`（已是合法 dump）里人工定位该函数（可借 metadata 的方法 token 2918 + 相对位置），逆出 AES 密钥派生 + `Co_GetRemoteHash` 的文件名拼接；再下载加密包离线解密 + UnityPy。（本机有 `capstone`，无 IDA/Ghidra。）
3. **内存 SerializedFile 重建**：表已作为 Unity SerializedFile 驻留内存；写一个把内存态 SerializedFile 还原成 UnityPy 可读格式的解析器（需处理 2022.3 的内存布局）。

## 4b. 【推荐】原生 arm64 环境 + Zygisk-Il2CppDumper（成功率最高、免费）

### 为什么必须原生 arm64
游戏**只有 arm64 库**（XAPK 仅 `config.arm64_v8a.apk`，无 x86/x86_64）。x86 环境（LDPlayer/雷电、MuMu、夜神、Genymotion、Android Studio x86 镜像）跑它都走 **ARM 转译(native_bridge/houdini)** → **x86 的 Frida/Zygisk 够不到被转译的 arm64 il2cpp**（本项目实测：logcat `CANNOT LINK ... unexpected e_machine: EM_AARCH64`，以及 Frida 跨桥失效）。所以**必须让游戏原生跑 arm64**。

### 可行的原生 arm64 环境（二选一）
1. **Apple Silicon Mac（M1/M2/M3/M4）+ Android Studio arm64 模拟器**（免费、不用买手机，首选）。
2. 能解锁 Bootloader 的 arm64 真机（二手 Google Pixel 最佳）。
   - ❌ 不行：vivo/oppo/华为新机（不放 Bootloader 解锁）。本项目实测 vivo V2002A `sys.oem_unlock_allowed=0`，不可解。

### Mac（Apple Silicon）完整步骤
1. 装 **Android Studio** → SDK Manager 装一个 **arm64-v8a 系统镜像**（如 Android 13/14 的 **AOSP/Google APIs (ARM 64)**；AOSP 非 Play 版更易 root）。Apple Silicon 上原生跑、速度正常。
2. 建 AVD（设备选 Pixel 皆可，关键是**镜像为 arm64**），启动。
3. **Root + Zygisk**：用 **rootAVD**（github.com/newbit1/rootAVD）把 AVD 的 ramdisk 用 **Magisk** 打补丁 → AVD 里装 Magisk → 开启 **Zygisk**。
4. 装 **Zygisk-Il2CppDumper**（github.com/Perfare/Zygisk-Il2CppDumper）为 Magisk 模块；在其配置里把目标包名设为 `com.com2usholdings.starsailors.android.google.global.normal`。
5. 装游戏（arm64 XAPK），按需改 hosts/DNS；启动游戏，让它**下载并加载数值表**（进到加载/大厅）。
6. Zygisk-Il2CppDumper 会在 **INCA 运行时解密之后**、进程内 dump 到 app 的 files 目录：`dump.cs` / `script.json`（**带真实方法地址与字段偏移**）/ `global-metadata.dat` / `il2cpp.so`。
7. 两条出数据的路（任选，原生 arm64 下都通）：
   - **(A) Frida 直取明文**：原生 arm64 下跑 **arm64 `frida-server`** + `frida-il2cpp-bridge`，`Il2Cpp.perform` 后对 `Sailor.TableDataPatch` 循环调用 `GetTableText(表名)`，把 247 表明文写文件。本项目的 `frida_run.py` + `il2cpp-bridge.js` + `gadget_probe.js`（hook 逻辑）可直接改用。
   - **(B) 偏移解析**：用 §6 的字段偏移从内存对象读值（更费事，(A) 够用时不必）。
8. 把导出的表 JSON 用导入脚本写入 PostgreSQL（§5 `import_tabledata.py` 骨架）。

### 关键提醒
- 第 7(A) 步只需几分钟——**难点在前面搭原生 arm64 + Zygisk**，搭好后抽取很轻松。
- 本项目 `tools/` 里已备好：`il2cpp-bridge.js`、`gadget_probe.js`（GetTableText hook 原型）、`frida_run.py`、`extract_tables.py`（拿到 bundle 时用）。
- 免 root 的 `wrap.<pkg>` LD_PRELOAD 招只在 `ro.debuggable=1` 的模拟器上有，真机(user 版)没有；且它仍受 arm64/x86 架构匹配限制。

## 5. 相关脚本清单（tools/）
- `extract_tables.py` — 对真实 tabledata bundle 用 UnityPy 读 TypeTree 导出 JSON（拿到 bundle 后即可用）。
- `build_dump.py` / `build_fixed.py` / （头嫁接见 §2.3）— 从活进程重组 libil2cpp dump。
- `memhunt2.py` — 全内存快照 + 扫描（注意 1.4GB 会 OOM，改用 mmap 版分析）。
- `analyze_reg.py` — mmap 方式在快照里定位注册结构（当前 0 候选）。
- `find_key.py` — 在解密 metadata/.so 里搜密钥/文件名常量（结论：无硬编码）。
- 内存读取范式：`memscan_final.sh`（busybox 64 位 + conv=noerror,sync）。

## 6. 环境备忘
- 包名 `com.com2usholdings.starsailors.android.google.global.normal`，arm64（LDPlayer x86_64 转译）。
- adb `C:\LDPlayer\LDPlayer9\adb.exe`，设备 root（`su 0`），busybox `/system/xbin/busybox`。
- Python `E:\game\tools\python\python.exe`（已装 UnityPy 1.25.4、frida 17.30、capstone 5.0.7）。
- frida-server 17.30 在设备 `/data/local/tmp/frida-server`（运行中）。
- Il2CppDumper `E:\game\tools\il2cppdumper\Il2CppDumper.exe`。
- 解密 metadata `E:\gameqifei\dumped\global-metadata-decrypted.dat`（v31, 19MB）。
