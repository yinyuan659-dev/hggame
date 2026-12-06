# Mac 侧 AI 提示词（直接整段贴给 Mac 上的 AI）

> 用途：在 Apple Silicon Mac 上接力完成"问题 4：提取 247 张数值表真实数值并导入数据库"。
> 把下面代码块整段复制给 Mac 上的 AI 助手即可。

```markdown
你接手一个回合制RPG手游 Star Sailors 自建服务端项目（合法授权）的收尾任务：提取 247 张数值表的真实数值并导入数据库。

## 背景（Windows 侧已完成的部分）
- 项目已推到 GitHub：先执行 `git clone https://github.com/yinyuan659-dev/hggame.git`
- 进仓库后必读两份文档：
  - `MAC_SETUP.md` —— 你这次要照做的完整分步（建 arm64 环境→root→dumper→取数据→导库）
  - `tools/TABLEDATA_RECON.md` —— 为什么要这么做的完整侦察结论（务必先读，少走弯路）
  - 参考：`AI_HANDOFF.md`（项目全貌）、`FIX_PROMPTS.md`（问题1/2/3已修复）
- 问题 1/2/3 已在 Windows 侧修复并通过自测；只剩问题 4（数值表），因 x86 模拟器 ARM 转译无法用 Frida/Zygisk，故转到你这台 Mac。

## 你的环境
- Apple Silicon Mac（M 系列），装 Android Studio。
- 目标：原生 arm64 跑游戏（不转译），用 Magisk+Zygisk + Zygisk-Il2CppDumper（或原生 arm64 Frida）在 INCA 运行时解密后拿到表数据。

## 关键事实（来自侦察，直接用）
- 包名（不可改）：`com.com2usholdings.starsailors.android.google.global.normal`，游戏仅 arm64。
- 数值表是 CDN 上 AES256 加密的 Unity bundle：`https://sailor-fn.qpyou.cn/sailor/tabledata/Live_1.4.08/Android/...`，运行时由 `Sailor.TableDataPatch`（`Co_GetRemoteHash→Co_DownloadBundle→Co_LoadAndDecryptTables→GetTableText`）下载并解密进内存。
- `Sailor.TableDataPatch.GetTableText` 返回解密后的表文本 —— 原生 arm64 下 Frida 调它/hook 它即可拿明文。
- 247 张表名 = `server/src/StarSailors.Shared/Tables/*.g.cs` 去掉 `.g.cs`。列定义（字段名+类型）都在这些 .g.cs 里。
- 客户端有 INCA/Hercules 加固：x86 环境必失败；必须原生 arm64。

## 任务步骤（细节以 MAC_SETUP.md 为准）
1. Android Studio 建 arm64-v8a 系统镜像（AOSP/Google-APIs 非 Play 版）的 AVD，确认 `adb shell getprop ro.product.cpu.abi` = `arm64-v8a`。
2. 用 rootAVD（github.com/newbit1/rootAVD）给 AVD 装 Magisk；Magisk 里开 Zygisk（建议 +Shamiko + DenyList 加游戏包名）。
3. 装 Zygisk-Il2CppDumper（github.com/Perfare/Zygisk-Il2CppDumper），目标包名设为上面的包名。
4. `adb install-multiple` 装游戏 XAPK 的三个分包；让 AVD 正常联网，启动游戏跑到标题/大厅（此时表已下载+解密+加载）。
5. 取数据（两条任选）：
   - A（推荐）：推 arm64 frida-server，用仓库 `tools/il2cpp-bridge.js` + `tools/gadget_probe.js`（已有 GetTableText hook 原型）写脚本，对 247 张表循环调用/hook `GetTableText`，把明文写到 `cdn_mirror/tabledata_json/<表名>.json`。
   - B：用 Zygisk-Il2CppDumper 产出的 `script.json`/`dump.cs`（真实字段偏移）从内存对象读值。
6. 导入 PostgreSQL（连接串 `127.0.0.1:5432/starsailors`）：按各表 .g.cs 的列定义写入 `gm_table_row`（通用）+ 重点表 `gm_game_const`/`gm_gacha_rate` 等。

## 铁律（违反会导致客户端崩溃，仅在你也要回包给客户端时注意）
- 包名不可改。
- 字段类型以解密 metadata 为准：`SUID`=string、`TID`=uint、`UID`=ulong、`IsCreate/Favorite`=byte、体力=double。
- JSON 用 Newtonsoft + PascalCase，字段名与 metadata 精确一致。
- 常量：金币 TID=1001、钻石 TID=2001、体力 TID=1。

## 验收标准
- `cdn_mirror/tabledata_json/` 下有 247 张（或尽可能多）JSON，含真实数值（非 0）。
- 至少 `TCharacterStat`、`TGacha`、`TGameConst` 成功导入数据库且数值非 0。

## 遇阻就报现象
- 游戏检测 root/Zygisk 退出 → 开 Enforce DenyList + Shamiko。
- Frida attach 被杀 → 确认原生 arm64 + 用改名 frida-server + DenyList。
- 卡在哪一步把 logcat / 报错发出来定位。
```
