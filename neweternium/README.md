# neweternium — Eternium 干净宿主无壳重打包 全记录

> 目标：把 **Eternium（`com.makingfun.mageandminions`，当前版 1.50.31，Marmalade/s3e 引擎，pairip 加壳）** 做成
> **自签名、无 pairip、无 VM 依赖**的干净无壳包，在模拟器 + 真机上进游戏可玩，之后指向私服。
>
> **结果：已达成。** 32 位 / 64 位 / 通用 单包都做出来并在 LDPlayer + 华为 FNE-AN00(A14) + Vivo V2002A(A10) 验证进游戏，零崩溃。

---

## 本文件夹内容

| 路径 | 内容 |
|---|---|
| `01_原理与完整链路.md` | pairip 壳的结构、为什么能无壳、四大关卡怎么逐个破 |
| `02_各种坑.md` | **全过程踩过的坑**（frida/烤字符串/签名/ABI/弹窗/更新…），每个坑的现象+根因+解法 |
| `03_复现步骤.md` | 从零到成品的可复现命令流（dump→烤回→建包→合并→签名→装） |
| `04_游戏更新拦截与私服对接.md` | 怎么断掉游戏更新锁死当前版本 + 私服对接计划 + **服务器信息** |
| `05_新窗口开工交接.md` | 私服阶段开工交接 |
| `06_私服存档同步交接.md` | 账户已通、存档 json/v3 同步阶段的交接(历史) |
| `07_响应checksum逆向交接.md` | frida 抓响应哈希数据的方法(其中 SHA1 假设已过时,见 08) |
| `08_checksum定论_存档同步_GM后台.md` | **最新**:checksum 定论(请求 SHA1 / 响应 MD5)、存档同步实测、反作弊、GM 在线发放、Vue3 后台、踩坑 |
| `server/` | 私服代码(FastAPI) + 部署工具(deploy.py) |
| `scripts/` | 全部脚本（dump/烤回/arm64 组包/AXML patch/ELF 对比）+ `agent/dump.js` |
| `data/` | `string_values.json`(1515 明文) / `string_refs.json` / `holder_classes.txt` |
| `protocol/` | `CAPTURE_RESULTS.md`(已抓协议) + `cleanhost_RESULT.md`(无壳结论) |

## 关键产物（本机，大文件不入 git）

| 产物 | 说明 |
|---|---|
| `E:\gameqifei\Eternium_1.50.31_clean_universal.apk` | **最终分发包**（539MB，arm64+v7a 两套 ABI，一个文件通吃所有设备） |
| `Eternium_1.50.31_clean_arm64_single.apk` | 64 位单包（532MB，新机，华为零弹窗） |
| `Eternium_1.50.31_clean_v7a_single.apk` | 32 位单包（529MB，老机/模拟器） |
| `tools/eternium/pairip_agents/string_values.json` | dump 出来的 1515 个 pairip 解密明文字符串 |
| `tools/eternium/pairip_agents/*.py` + `agent/dump.js` | dump / 烤回 / arm64 组包 / AXML patch 脚本（已入 git） |

## 一句话总览

> 游戏引擎 `libAPPmageandminions.so` 本就干净自包含；pairip 只污染了 `libs3e_android.so`(native) 和 DEX 里一批加密字符串。
> **换干净 libs3e（从 pre-pairip 的 1.5.5 提取，导出零差异）+ stub 掉 VMRunner/billing + 把原版 VM 运行时解密好的 1515 个字符串 dump 出来烤回干净 DEX** → 无壳包就能进游戏。
> base(DEX) 架构无关，32/64 位一套 base 通吃，最后 APKEditor 合并成单个通用包分发。
