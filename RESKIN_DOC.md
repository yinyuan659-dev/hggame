# Star Sailors 换皮项目 · 外包对接技术文档

> 版本：v1.0  ·  面向：美术/本地化/客户端/服务器外包团队
> 基准包体：`Star Sailors: Turn-Based RPG` v1.4.08（Android / IL2CPP）
> 本文档基于对 `catalog.json`（Unity Addressables 目录，4.9 MB）、`settings.json`、`ScriptingAssemblies.json` 及已提取的 372 个资源文件的静态分析整理，供合法授权下的自建服务器 + 换皮版本开发使用。

---

## 0. 文档速览（TL;DR）

| 维度 | 结论 |
|------|------|
| 引擎 | Unity（IL2CPP 编译，ARM64），Addressables `1.25.0` |
| 资源分发 | Unity Addressables + 远程 CDN，按内容分包（`.bundle`）热更 |
| 资源命名根目录 | `Assets/_SAILOR/...`，内部 ID 共 **12,338** 条、Bundle **482** 个 |
| 角色体系 | 可玩角色 `PC####` / NPC `NP####`（约 44 个编号），怪物 `ENV#####`（80 个包） |
| 本地化 | **8 种语言**：简中、繁中、英、日、韩、泰、越、印尼 |
| 网络协议 | Google Protobuf（二进制），客户端 `Google.Protobuf.dll` |
| 音频 | FMOD（`FMODUnity`，`.bank` / FMODBanks/*.bytes） |
| 原后端域名 | `*.qpyou.cn`（Com2uS Hive 后端，仅作识别参考，需整体替换） |
| 换皮重点 | 资源包（美术/音频/本地化）替换 + 自建 Protobuf 服务器 |

---

## 1. 项目概述（原游戏技术栈）

### 1.1 引擎与编译
- **Unity + IL2CPP**：C# 代码被编译为 native（`libil2cpp.so`，ARM64）。类型/方法/字段信息保存在 `global-metadata.dat`（19.26 MB）。
- 换皮时**不修改游戏逻辑代码**（IL2CPP 回编译成本极高且有法律/稳定性风险），主攻方向为：**资源替换 + 服务端自建 + 配置表调整**。

### 1.2 关键程序集（源自 `ScriptingAssemblies.json`）
| DLL | 作用 | 换皮关联度 |
|-----|------|-----------|
| `Assembly-CSharp.dll` / `-firstpass.dll` | 主游戏逻辑 | 只读参考，不改 |
| `Google.Protobuf.dll` | 网络协议（二进制 PB） | ★ 服务器必须对齐 |
| `Newtonsoft.Json.dll` | JSON 序列化 | 配置/部分接口 |
| `Unity.Addressables` / `Unity.ResourceManager` | 资源寻址与热更 | ★ 资源替换核心 |
| `Unity.Localization` | 多语言 | ★ 本地化替换 |
| `FMODUnity` / `FMODUnityResonance` | 音频引擎 | ★ 音频替换 |
| `Unity.RenderPipelines.Universal.*` | URP 渲染管线 | 美术规格对齐 |
| `DOTween` / `DOTweenPro` | 补间动画 | UI 动效 |
| `Cinemachine` / `Unity.Timeline` | 过场演出 | 剧情 Timeline |
| `MagicaClothV2` | 布料物理 | 角色模型 |
| `Coffee.SoftMaskForUGUI` / `LeTai.TranslucentImage` / `Febucci.TextAnimator` | UI 特效/文字动画 | UI 美术 |
| `Unity.InputSystem` | 新输入系统 | —— |

### 1.3 渲染与美术基调
- 使用 **URP**（Universal Render Pipeline）；后处理含 Bloom、DepthOfField、ColorAdjustments、Vignette、MotionBlur、FilmGrain、RadialBlur 等（见 `catalog.json` 的 `m_resourceTypes`）。
- 角色采用自定义卡通/NPR Shader（`Assets/_SAILOR/Scripts/Shader/Character/use/SailorCharacter*Shader`），含头发法线、面部眉毛、描边、湿身 Matcap 等效果。换皮美术需按相同 Shader 输入贴图槽位产出。

---

## 2. 资源分发架构（Addressables）

### 2.1 目录与热更机制
- 本地 `catalog.json` 为内容目录（Content Catalog），运行时通过 `settings.json` 中的远程 Hash 决定是否热更：
  - 远程 Hash：`https://sailor-fn.qpyou.cn/sailor/serverdata/Alpha/TEST_0.1.1.9/Android/catalog_starsailors.hash`
  - 本地缓存：`{persistentDataPath}/com.unity.addressables/catalog_starsailors.hash`
- **CDN 资源根路径（需整体替换为自建 CDN）**：
  ```
  https://sailor-fn.qpyou.cn/sailor/serverdata/Alpha/TEST_0.1.1.9/Android/
  ```
- Provider 列表（`m_ProviderIds`）：`AssetBundleProvider`、`BundledAssetProvider`、`LegacyResourcesProvider`。
- 关键参数：`m_AddressablesVersion = 1.25.0`、`m_maxConcurrentWebRequests = 3`、`m_IsLocalCatalogInBundle = false`。

> 换皮关键点：若替换远程资源，必须在**相同 Addressables 版本**下重新打包 bundle 并生成匹配的 `catalog_starsailors.json/.hash`，否则客户端寻址/依赖校验失败。自建 CDN 需保持相同的目录层级与文件名规则。

### 2.2 Bundle 分组总览（482 个 `.bundle`）
按规范化前缀聚合（`#` 代表编号数字）：

| Bundle 组 | 数量 | 内容 |
|-----------|------|------|
| `sailor_monster_assets_env#####` | 80 | 怪物模型/动画资源 |
| `sailor_voice_*`（含 `_ko` 56 / `_ja` 56） | 75+ | 角色语音（多语言分包） |
| `sailor_skill_pc_*` | 60 | 可玩角色技能特效 |
| `sailor_skill_monster_*` | 51 | 怪物技能特效 |
| `sailor_character_assets_pc####/np####` | 50 | 角色模型/动画/材质 |
| `sailor_common_*` | 17 | 公共资源 |
| `sailor_scenes_ingame / outgame / stages` | 3 | 场景（战斗/外围/关卡） |
| `sailor_prefabtable / imagetable / dialoguescripttable / cutscenetable` | 4 | **数据/配置表** |
| `sailor_loading / photo / outgame / system` | 4 | 功能模块资源 |
| `sailor_sound / sound_stream / sound_master` | 3 | 音频（FMOD） |
| `sailor_skill_environment / summon` | 2 | 环境/召唤物技能 |
| `localization-*`（string/asset/assets/locales） | 29 | 多语言本地化（8 语言） |
| `*_unitybuiltinshaders` | 1 | Unity 内建 Shader |

### 2.3 资源内部 ID 分布（11,725 条 `Assets/` 路径）
所有游戏资源置于根目录 `Assets/_SAILOR/`：

| 一级目录 | 二级目录 | 数量 | 说明 |
|----------|----------|------|------|
| `_Art` | `Character` | 2,760 | 3D 角色贴图/材质/动画/Matcap |
| `_Art` | `Character2D` | 2,098 | 角色 2D 立绘/头像/卡面 |
| `_Art` | `ITEM` | 1,758 | 道具/货币图标（如 `1_Currency/..._SPRITE/*.png`） |
| `_Art` | `UI` | 1,345 | UI 图集/图标（45 个界面子类，见 §3.2） |
| `_Art` | `Effect` | 770 | 特效材质/贴图（`FX_MAT_*`） |
| `_Art` | `Dialogue` | 167 | 对话相关美术 |
| `_Art` | `ENV` | 23 | 环境 |
| `_Art` | `MOVIE` | 4 | 过场影片 |
| `Prefabs` | `Timeline` | 1,378 | 演出 Timeline 预制体 |
| `Prefabs` | `Character` | 175 | 角色预制体 |
| `Prefabs` | `TimelineUI` | 136 | 演出 UI 预制体 |
| `Prefabs` | `Effect` / `OutGameFix` | 56 / 44 | 特效/外围固定件 |
| `_Design` | `Story` | 387 | 剧情 `.playable`（角色故事 `CharacterStory_####_###_##`） |
| `_Scenes` | Ingame/Loading/Outgame/Stages | 47 | Unity 场景 |
| `Sounds` | Prefabs/Stage | 34 | FMOD `SoundSet_*` 预制体 |
| `Scripts` | Shader | 20 | 自定义 Shader |
| `SOData` | Push | 3 | 震动/推送 ScriptableObject |

---

## 3. 资源替换清单

> 替换原则：**保持 Addressable 地址（address/key）、文件名、路径、资源类型（png/tga/prefab/anim）与导入设置一致**，仅替换像素/音频/文本内容。禁止增删依赖关系，否则 catalog 校验失败。

### 3.1 角色（3D + 2D）
- **3D 模型/动画**：`Assets/_SAILOR/_Art/Character/**`，按角色编号组织；默认动画在 `DefaultAnimation/Ingame/*`（如 `idle_battle_01`、`damage_01`、`death_start_01`、`skill_ready_end_01` 等战斗状态机动画）。
- **2D 立绘/头像**：`Assets/_SAILOR/_Art/Character2D/**`。
- **角色编号规则**：
  - 可玩角色：`PC####`（如 `PC1101`、`PC1308`、`PC1401`…）
  - NPC：`NP####`（如 `NP9001`）
  - 怪物：`ENV#####`（如 `env10101`）
  - Bundle 命名：`sailor_character_assets_pc1101sailor_character_<md5>.bundle`
- **交付要求**：角色换皮须保留原骨骼/Avatar 与动画状态机兼容（沿用 `Default-Animator.controller`），否则战斗动画错乱。布料部位需沿用 MagicaClothV2 配置。

### 3.2 UI（1,345 项，45 个界面子类）
`Assets/_SAILOR/_Art/UI/UI_*/`，主要子类（Top 使用量）：

| 界面类 | 说明 | 界面类 | 说明 |
|--------|------|--------|------|
| `UI_ICON_BUFF`(145) | Buff 图标 | `UI_SMARTPACKAGE`(104) | 礼包 |
| `UI_EVENTPOPUP`(103) | 活动弹窗 | `UI_POPUP`(97) | 通用弹窗 |
| `UI_TUTORIAL`(94) | 新手引导 | `UI_DIALOGUE`(69) | 对话框 |
| `UI_COMMON`(66) | 公共控件 | `UI_INFINITEWAVE`(56) | 无尽模式 |
| `UI_ENVIRONMENT`(48) | 环境 | `UI_PHOTOMODE`(39) | 拍照模式 |
| `UI_GACHA`(33) | 抽卡 | `UI_OUTGAME`(29) | 主界面 |
| `UI_DISPATCH`(28) | 派遣 | `UI_CHARACTERSTORY`(27) | 角色剧情 |
| `UI_ADVENTURE`(25) | 冒险 | `UI_SUBSTORY`(24) | 支线 |
| `UI_ICON_STAT`/`UI_SHOP`/`UI_BATTLEPASS`(24) | 属性/商店/通行证 | `UI_STORY`(22) | 主线 |
| `UI_INCHANT`(21) | 强化/附魔 | `UI_EVENT`(21) | 活动 |
| `UI_LOADING`/`UI_ICON_SKILL`(19) | 载入/技能图标 | `UI_MASTERY`/`UI_ICON_BREAK`(14) | 精通/突破 |
| `UI_SKILLUPGRADE`/`UI_CHARACTERBATTLE`/`UI_ACHIEVEMENT`(10-12) | 技能/战斗/成就 | …… | 其余 |

> UI 软遮罩、半透明模糊、文字动画分别由 `SoftMaskForUGUI`、`TranslucentImage`、`TextAnimator` 驱动，换皮图片需保留 9-slice / 透明通道 / 图集 UV 规格。

### 3.3 场景（47 个）
`Assets/_SAILOR/_Scenes/`：
- `Ingame/1_BattleHUD.unity` —— 战斗 HUD
- `Loading/1~5_Loading*.unity` —— 载入过渡场景
- `Outgame/0_Outgame.unity` + `PhotoMode-*.unity`（Lobby/Shop/Story/Adventure/Community/Inchant）
- `Stages/Battle/Stage-###_#(A/B/C).unity` —— 战斗关卡（含 `_5_1(Boss)`、`Advent01/02`、`Ch10_1` 等），`Stages/StageProfile.asset` 为关卡配置。

### 3.4 特效（770 项）
`Assets/_SAILOR/_Art/Effect/`，材质命名 `FX_MAT_*`（如 `FX_MAT_AuraSet01_*`、`FX_MAT_BG_Cloud_01_*`）。技能特效按 `sailor_skill_pc/monster/environment/summon` 分包。换皮须对齐粒子系统材质与贴图序列帧规格。

### 3.5 音频（FMOD）
- 引擎：**FMOD**（非 Unity 原生 AudioClip）。音频资源以 FMOD Bank 形式存在：`FMODBanks/*.bytes`（按角色与语音类型分，如 `PC1317_BVo_ja.bytes`、`PC1401_SVo.bytes`）。
- 语音类型后缀：`BVo`（战斗语音）、`SVo`、`TVo`、`OVo` 等；语言后缀 `_ja` / `_ko`（及默认）。
- `Assets/_SAILOR/Sounds/` 下为 `SoundSet_*.prefab`（FMOD 事件绑定预制体，按 Stage/Tutorial 组织）。
- **交付要求**：音频换皮必须使用 **FMOD Studio** 重新生成同名 Bank 与事件路径（Event Path），不能直接替换 wav；事件 GUID/路径须与原工程一致。

### 3.6 本地化（8 语言）
- 语言集：简体中文 `zh-Hans`、繁体中文 `zh-TW`、英语 `en`、日语 `ja`、韩语 `ko`、泰语 `th`、越南语 `vi`、印尼语 `id`。
- 由 `Unity.Localization` 驱动，本地化资源分 4 类 bundle：
  - `localization-locales` —— 语言列表
  - `localization-string-tables-<lang>` —— **文本翻译表**（StringTable，换皮改文案主入口）
  - `localization-asset-tables-<lang>` —— 资源表（AssetTable，按语言替换的图/音）
  - `localization-assets-<lang>`（shared/ja/ko） —— 语言专属资源
- 对应 `.asset`：`LocaleStringTable_<lang>.asset`、`LocaleAssetTable_<lang>.asset`、`LocaleStringTable Shared Data.asset`（共享键表）。

---

## 4. 数据表结构（基于 catalog.json 分析）

游戏采用 **ScriptableObject + Addressables 配置表** 组合，核心配置表打包为独立 bundle：

| 配置表 Bundle | 推断用途 | 换皮处理 |
|---------------|----------|----------|
| `sailor_prefabtable` | 预制体索引表（按 ID 映射 Addressable 地址） | 新增/替换角色时需同步 |
| `sailor_imagetable` | 图片/图标索引表（道具、头像等 ID→Sprite） | 替换图标后对齐 ID |
| `sailor_dialoguescripttable` | 对话脚本表 | 剧情文本本地化 |
| `sailor_cutscenetable` | 过场/演出表（关联 Timeline） | 演出换皮 |

- **剧情数据**：`_Design/Story/CharacterStory/<角色ID>/CharacterStory_<id>_<章>_<节>.playable`（Unity Timeline Playable），通过 `catalog.json` 中大量 Timeline 相关类型（`DialogueTrack`、`SpeakerControllerTrack`、`CameraControlTrack`、`FMODEventTrack`、`VisualEffectTrack`、`HitTrack`、`TeleportTrack` 等 `Sailor.*` 自定义轨道）驱动战斗/剧情演出。
- **关卡数据**：`Stages/StageProfile.asset`。
- **震动/推送**：`SOData/Push/SOPush-{Default,Medium,Strong}.asset`（`Sailor.SOPush` 类型）。

> 说明：本地包未包含明文 Excel/CSV 数值表 —— 角色/怪物/技能的**数值与掉落、商店、抽卡概率等平衡性数据由服务器下发或内嵌于 `Assembly-CSharp.dll`（IL2CPP）**。自建服务器需据实际抓包/`global-metadata.dat` 中的 Protobuf 消息定义还原（见 §5）。换皮只替换表现层资源，不改数值结构。

---

## 5. 服务器接口文档（Protobuf 通信）

### 5.1 已知事实
- 客户端打包 `Google.Protobuf.dll` → 游戏主通信为 **Protocol Buffers 二进制编码**（非明文 JSON）。
- 原后端域名族：`*.qpyou.cn`（Com2uS Hive 平台），资源 CDN 为 `sailor-fn.qpyou.cn`。自建版本需将**登录/网关/游戏逻辑/CDN** 全部指向自建地址。
- 现有测试环境（`103.146.124.205`）仅部署了一个 **HTTPS/HTTP 请求记录器**（`request_logger.py`，监听 `443` + `56727`，仅抓包落盘 `requests.jsonl`，并非正式业务服务器），用于观测客户端的请求结构，供协议还原参考。

### 5.2 协议还原路径（自建服务器前置工作）
1. **提取 Protobuf 定义**：从 `global-metadata.dat` + `libil2cpp.so`（当前包缺失，需补齐 ARM64 库）用 Il2CppDumper 还原 C# 类型，筛选继承自 `Google.Protobuf.IMessage` 的消息类，导出 `.proto`。
2. **抓包比对**：借助 `request_logger.py` 记录的真实请求（URL、Header、二进制 body）确认接口路径、鉴权头、消息编号。
3. **分层接口**（典型回合制手游结构，供自建参考）：
   - 账号/登录网关：账号鉴权、Token 下发、服务器列表
   - 游戏主逻辑：角色/背包/编队、关卡战斗校验、商店、抽卡、任务、邮件、公会
   - 配置下发：版本校验、CDN 目录（Addressables catalog hash）、数值表热更
4. **传输**：推测为 HTTPS + Protobuf body（RESTful 风格 path + PB），需以抓包为准。

### 5.3 自建服务器需交付的接口契约
- `.proto` 文件集（请求/响应消息、枚举、错误码）
- 接口清单（path、method、鉴权要求、请求/响应消息名、幂等性）
- 版本/资源校验接口（返回 catalog hash，与自建 CDN 对齐）

> 注意：数值平衡、掉落概率、抽卡权重等属服务器权威数据，必须服务端实现与校验，禁止信任客户端上报，防刷。

---

## 6. 技术注意事项

### 6.1 IL2CPP
- 游戏逻辑已编译为 native（`libil2cpp.so`，当前 XAPK 下载不完整，**缺失该 .so**，需补全后方可还原协议/逻辑）。
- `global-metadata.dat`（19.26 MB）保留类型/方法/字段/字符串字面量，是协议与数据结构还原的核心。推荐工具：**Il2CppDumper**、**Il2CppInspector**。
- 换皮不建议改 IL2CPP 代码；如需改行为，优先走"服务器下发配置"或"资源替换"路径。

### 6.2 Addressables 加载机制
- 必须沿用 **Addressables 1.25.0** 构建管线。替换远程资源时：
  1. 在相同版本 Unity 工程内重打 bundle；
  2. 生成新的 `catalog_starsailors.json` + `.hash`；
  3. 部署到自建 CDN，保持路径 `.../<Profile>/Android/` 结构；
  4. 客户端 `settings.json` 的远程 Hash URL 指向自建 CDN（需能改包或走服务器下发）。
- `m_maxConcurrentWebRequests = 3`，大版本更新注意分包体积与并发。
- Bundle 文件名含内容 MD5（`..._<md5>.bundle`），内容变更后 hash 必变，务必让 catalog 与实际文件一致。

### 6.3 其他
- **AppGuard**（Com2uS 反作弊/防篡改）存在于主 APK（`assets/appguard/`）。换皮重打包需评估其完整性校验，可能需要移除/替换该保护模块（在合法授权范围内）。
- FMOD 需用 FMOD Studio 工程产出 Bank，不能直接替换裸音频。
- 渲染为 URP + 自定义 NPR Shader，美术贴图须匹配 Shader 输入槽。

---

## 7. 外包交付标准

### 7.1 美术资源规格
| 类型 | 格式 | 要求 |
|------|------|------|
| UI/图标 | PNG（含 Alpha） | 保持原尺寸与 2 的幂对齐；图集 UV/9-slice 不变；按原 `UI_*` 子目录命名 |
| 角色 2D 立绘/卡面 | PNG/TGA | 对齐原分辨率与裁切比例 |
| 角色贴图（3D） | TGA/PNG | Albedo/Normal/Matcap 等按原 Shader 槽位；法线贴图保持切线空间 |
| 特效贴图 | PNG/TGA | 序列帧行列数、材质 `FX_MAT_*` 混合模式不变 |
| 模型/动画 | FBX/anim | 骨骼与 Avatar 兼容原 `Default-Animator.controller`；布料沿用 MagicaClothV2 |

### 7.2 命名与路径规范（强制）
- **保持原 Addressable 地址与文件路径、文件名完全一致**，仅替换内容。
- 角色：`PC####` / `NP####` / 怪物 `ENV#####` 编号不可变更。
- 资源根目录固定 `Assets/_SAILOR/<_Art|Prefabs|_Design|_Scenes|Sounds|Scripts|SOData>/...`。
- 新增内容须同步更新对应配置表（`prefabtable` / `imagetable` 等）并重打 catalog。

### 7.3 多语言要求
- 覆盖全部 **8 语言**（zh-Hans / zh-TW / en / ja / ko / th / vi / id）。
- 文案改动走 `localization-string-tables-<lang>`（StringTable）；共享键表 `LocaleStringTable Shared Data` 的 Key 不可删改，只改 Value。
- 泰语/越南语注意字体字形与排版（TMP 字体需含对应字符集，见 `TMP_FontAsset`）。
- 语音按语言分包（`sailor_voice` / `_ja` / `_ko`），如仅部分语言配音，其余回退默认。

### 7.4 交付物清单
1. 替换后的资源源文件（分目录，保留原命名）。
2. 重打的 Addressables bundle + `catalog_starsailors.json/.hash`。
3. FMOD Studio 工程与导出 Bank。
4. 本地化表（8 语言）导出件。
5. 变更说明（替换了哪些地址/ID）。

---

## 8. 自建服务器架构建议

### 8.1 技术选型
- **网关/逻辑服**：Go 或 C#（.NET）—— 与客户端 Protobuf 天然对齐，`protoc` 生成多语言 stub；高并发首选 Go。
- **协议**：Protocol Buffers（复用 §5 还原出的 `.proto`）；传输 HTTPS（与原客户端期望一致，必要时 TCP/WebSocket 长连用于战斗同步）。
- **CDN**：自建对象存储 + CDN（如 Nginx + OSS/S3），托管 Addressables bundle 与 catalog hash，目录结构对齐 `.../<Profile>/Android/`。
- **接入层**：Nginx 反向代理 + TLS 终结；替换原 `qpyou.cn` 域名解析。

### 8.2 核心模块
1. **账号/鉴权**：注册/登录、Token（JWT/Session）、设备绑定、多服列表。
2. **玩家数据服务**：角色、背包、编队、等级/突破/强化、货币。
3. **战斗校验**：服务端权威校验战斗结果（防作弊），关卡/无尽波次结算。
4. **抽卡/商店/通行证**：概率权威在服务端，流水与风控。
5. **任务/成就/邮件/公会**：活动系统（对应 `UI_EVENT*`、`UI_BATTLEPASS`、`UI_DISPATCH`）。
6. **剧情/引导进度**：CharacterStory/SubStory 解锁状态。
7. **配置与热更**：版本校验、catalog hash 下发、数值表热更（服务器权威）。
8. **运营后台**：公告、埋点、发奖、封禁。

### 8.3 数据库设计方向
- **关系型（MySQL/PostgreSQL）** 存账号与结构化强一致数据：
  - `account`（uid、平台、鉴权、创建/登录时间）
  - `player`（uid、昵称、等级、体力、货币…）
  - `player_character`（uid、char_id=PC####、等级、突破、技能等级、好感）
  - `player_item`（uid、item_id、数量）
  - `player_stage`（uid、stage_id、星级、通关时间）
  - `gacha_log` / `shop_order` / `mail` / `guild*`
- **缓存（Redis）**：在线态、体力恢复、排行榜（ZSet）、抽卡保底计数、分布式锁。
- **日志/分析**：行为埋点入数据仓/ClickHouse，支撑运营与反作弊。
- **配置表**：数值/掉落/抽卡权重以服务端配置中心管理（可从 DB 或配置文件热加载），客户端只收必要下发。
- **要点**：所有经济/数值操作服务端事务化、幂等化，关键道具变动留流水；抽卡概率、掉落只在服务端计算。

---

## 附录 A · 本地已提取文件结构（`E:\gameqifei\base_assets_full\`）

```
assets/aa/
├── catalog.json                 (4.9MB, Addressables 内容目录)
├── settings.json                (AA 运行配置, v1.25.0)
├── AddressablesLink/link.xml    (IL2CPP 类型保留)
└── Android/
    ├── localization-*.bundle    (29 个, 8 语言 string/asset/assets/locales)
    ├── sound_master_*.bundle    (主音频)
    └── (远程 bundle 走 CDN, 本地仅少量)

assets/bin/Data/
├── boot.config                  (Unity 启动配置)
├── globalgamemanagers(.assets.split0-6)   (全局管理器, 7 分片)
├── level0.split0-20 (21)        (场景 level0 数据)
├── level1.split0-1 (2)          (场景 level1 数据)
├── sharedassets0.assets.split0-64 (65)    (共享资源 0)
├── sharedassets1.assets.split0-61 (59+)   (共享资源 1)
├── <md5 命名资源文件> (约 188 个)          (序列化资源/resS)
├── Resources/unity_builtin_extra
├── Managed/Metadata/global-metadata.dat   (19.26MB, IL2CPP 元数据 ★)
├── Managed/Resources/*.dll-resources.dat
├── ScriptingAssemblies.json
└── RuntimeInitializeOnLoads.json
```

## 附录 B · 关键标识符参考

- **包名**：`com.com2usholdings.starsailors.android.google.global.normal`
- **Build GUID**：`bd3878bae2f742128b81df6369b14e61`
- **Addressables 版本**：`1.25.0`
- **CDN Profile 路径**：`.../serverdata/Alpha/TEST_0.1.1.9/Android/`
- **Catalog Hash 文件**：`catalog_starsailors.hash`
- **资源根命名空间**：`Assets/_SAILOR/`
- **编号规则**：角色 `PC####` / NPC `NP####` / 怪物 `ENV#####`

---

*本文档为静态分析整理，部分服务器协议细节需结合 `libil2cpp.so`（待补齐）与真实抓包确认后定稿。所有工作须在合法授权范围内进行。*
