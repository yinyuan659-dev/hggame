# Star Sailors: Turn-Based RPG — 逆向工程分析报告

- **游戏**: Star Sailors: Turn-Based RPG
- **包名**: `com.com2usholdings.starsailors.android.google.global.normal`
- **版本**: 1.4.08 (versionCode 233) / Unity **2022.3.62f3** (IL2CPP)
- **发行**: Com2uS Holdings / GAMEVIL（Hive 平台，渠道 `C2S`，市场 `GO`=Google）
- **分析日期**: 2026-12-02
- **分析环境**: Windows + PowerShell 5.1（`.NET Framework`）。**环境中无 Python / Java / dotnet / jadx**，因此所有二进制解析均用 PowerShell `Add-Type` 编译的 C# 内联解析器完成（脚本见 `E:\gameqifei\tools\`）。

---

## 0. 执行摘要（最重要结论先读）

| 目标 | 结果 | 说明 |
|---|---|---|
| 解析 `global-metadata.dat` 导出 C# 类/字段/方法 | **无法完成** | 文件被 **Hercules/AppGuard 加密**（整段熵≈7.997）**且被截断**（19.26MB 里只有前 7.47MB 是数据，其余 62% 全是 0），同时 `libil2cpp.so` 缺失。三者叠加导致标准 Il2CppDumper 流程不可行。 |
| 解析 `catalog.json` | **完成** | 提取出 12,338 条资源地址、482 个本地 bundle、46 个场景、角色/怪物花名册。 |
| DEX 反编译 | **部分完成** | 无 jadx；改为直接解析 DEX 字符串表/类型表（明文），导出 28,564 个类型、257,437 条字符串。DEX 层 = **Hive SDK 平台层**（登录/支付/推送/分析），**不含游戏战斗逻辑**（在 IL2CPP 里）。 |
| 网络协议 | **完成**（基于抓包 + DEX） | 确认真实游戏服 `sailor-live-game.qpyou.cn`，**用 JSON 而非 Protobuf**（见 §3）。 |

> **关键纠正情报简报的两点假设**
> 1. 简报说"网络协议使用 Google Protobuf"。抓包显示**游戏业务接口（`sailor-live-game.qpyou.cn/Character/ServerInfo` 等）用的是明文 JSON**（`Content-Type: application/json`，body `{}`）。`Google.Protobuf.dll` 存在但主要用于内部/Hive 侧，不是游戏业务 RPC 的 wire 格式。
> 2. 简报说 metadata "保留了完整类型信息"。实际该文件**已加密且不完整**，无法直接读取类型信息。

---

## 1. 工具与方法

因目标机无常规逆向工具，自研了以下 PowerShell+C# 脚本（均在 `E:\gameqifei\tools\`）：

- `MetaScan.ps1` — 二进制熵分析 + 明文 ASCII 串扫描（用于判定 metadata 是否加密）。
- `DexScan.ps1` — 直接读取 DEX 头部 `string_ids` / `type_ids`，MUTF-8 解码，导出全部类名与字符串（无需 jadx）。
- 产物：`dex_*_strings.txt` / `dex_*_types.txt` / `all_types.txt` / `all_strings.txt` / `internal_ids.txt` / `meta_entropy.tsv`。

---

## 2. `global-metadata.dat` 深度分析（核心障碍）

### 2.1 头部不符合 IL2CPP 规范
IL2CPP 的 `Il2CppGlobalMetadataHeader` 应以 magic `0xFAB11BAF` 开头。实际前 16 字节：

```
0000: 41 45 49 0C 1F 34 01 60 F9 71 00 54 F9 71 00 EB   AEI..4.`.q.T.q..
```

- Magic 读出为 `0x0C494541` —— **不是** `0xFAB11BAF`。
- 其后所有 "offset/count" 字段都是高熵随机值（例如 `0x540071F9`、`0xEB0071F9`），不可能是合法的表偏移。

### 2.2 熵分析：整体被加密
对全文件按 64KB 窗口计算香农熵（`meta_entropy.tsv`，309 个窗口）：

- 偏移 `0x000000`–`0x71F97E`：熵 ≈ **7.997 bit/byte**（理论最大 8），可打印字符占比仅 ~0.37 —— **全程加密/高度混淆，无任何明文字符串幸存**。
- 偏移 `0x780000`–文件尾：熵 = **0.000**，全为 `0x00`。

### 2.3 文件被截断
逐字节反向扫描：**最后一个非零字节在 `0x71F97E`（7,469,438 字节）**，而文件声明长度 20,193,036 字节。即：

```
[ 0x000000 .. 0x71F97E ]  7.47 MB  加密数据（真实内容的一部分）
[ 0x71F97F .. 0x1340A0C ] 12.72 MB 全 0 填充（缺失/未下载）
```

这与情报简报"`base_assets.apk` 部分损坏、XAPK 下载不完整"一致。**真实 metadata 仅存在约 37%，且这 37% 还是密文。**

### 2.4 加密来源：Hercules / AppGuard
`AndroidManifest.xml` 中存在：

```
com.com2us.security.HerculesHiveInitProvider
...hercules-hive-init
```

**Hercules** 是 Com2uS 自研的 App 加固/反作弊方案（即简报中的 "AppGuard"）。它在 native 层（`libil2cpp.so` / 加固 so）运行期对 `global-metadata.dat` 解密。解密密钥与算法在缺失的 `.so` 内。

### 2.5 结论
在**仅有加密且不完整的 `global-metadata.dat`、且无 `libil2cpp.so`** 的条件下：
- 无法导出 TypeDefinition / FieldDefinition / MethodDefinition / StringLiteral 表。
- 无法得到 C# 字段偏移、方法签名、枚举。

**要恢复 IL2CPP 类型信息，必须先获得以下任一**：
1. 完整的 `base_assets.apk`（拿到完整 19.26MB metadata）**且** 对应的 `libil2cpp.so`（ARM64），在真机/模拟器上 dump 运行期解密后的 metadata（Frida：hook `il2cpp_init` 后转储内存），再用 Il2CppDumper。
2. 或直接从运行中的进程内存 dump（绕过磁盘加密）。

---

## 3. 网络架构与协议（可落地的最重要成果）

数据来源：服务器抓包 `requests_sample.jsonl`（MITM 镜像）+ DEX 明文字符串。抓包里出现的主机分布（样本前 50 条）：

| 次数 | 主机 | 作用 |
|---|---|---|
| 22 | `sailor-fn.qpyou.cn` | **游戏资源/数据 CDN**（Addressables bundle、tabledata、serverinfo、webshop、locale） |
| 1 | `sailor-live-game.qpyou.cn` | **★ 游戏业务服务器（真正的游戏 RPC）** |
| 4 | `provision.qpyou.cn` | Hive 初始化/维护/协议 |
| 1 | `auth.qpyou.cn` | Hive 账号认证（IDP） |
| 2 | `promotion.qpyou.cn` | 活动/推广/公告 |
| 1 | `notification.qpyou.cn` | 推送（FCM 注册信息） |
| 1 | `timezone.qpyou.cn` | 由 IP 取国家/时区 |
| 4 | `analytics-log.withhive.com` | 行为日志上报 |
| 2 | `aas.withhive.com` | Hive AAS 网关（`gateway.php`，二进制） |
| — | `image-glb.qpyou.cn` / `terms.withhive.com` | 图片资源 / 条款页（来自 DEX） |

### 3.1 游戏业务服务器 `sailor-live-game.qpyou.cn`（JSON-RPC 风格）
抓到的真实请求（记录 #33）：

```
POST https://sailor-live-game.qpyou.cn/Character/ServerInfo
User-Agent: UnityPlayer/2022.3.62f3 (UnityWebRequest/1.0, libcurl/8.10.1-DEV)
Content-Type: application/json
Accept-Encoding: deflate, gzip
Body: {}
```

特征（用于服务端复刻）：
- **路由风格 = `/{Controller}/{Action}`**，Controller 按业务域划分（已确认 `Character`，推测还有 `Account`/`Battle`/`Stage`/`Shop`/`Inventory`/`Gacha`/`Quest` 等，与 §4 的资源域对应）。
- **传输 = JSON**，由 `UnityWebRequest` 发起，走 `deflate/gzip`。
- `ServerInfo` 是进游戏首个业务调用（取区服列表/路由），body 为空对象。
- 由 `UnityPlayer/2022.3.62f3` UA 可确认：这些由游戏本体（IL2CPP）发起，**不经过 Hive SDK 的加密通道**。

> 注意：抓包样本只覆盖到了登录初始化阶段（前 50 条大多是 Hive 初始化 + bundle 下载），**尚未抓到登录后的战斗/抽卡等业务包**。服务器上完整 `requests.jsonl`（855 条）可能包含更多 `sailor-live-game.qpyou.cn` 的接口，建议优先从那里补齐接口清单。

### 3.2 Hive 平台协议（账号/支付/推广）
两种 body 形态：

1. **加密体**（`ISCRYPT: 1`）—— provision / auth / get-maintenance 等：
```
POST https://provision.qpyou.cn/provision/metadata-init-interaction
HiveProtocol-Agent: Hive_Protocol_v26.7.0
HiveCore-Agent:     Hive_Core_v26.7.0
TIMESTAMP: 1796135520
SIGNATURE: a5908c623d0afcac862fb1975ddcc3036...   (sha256 of body+secret)
ISCRYPT: 1
Body: base64( AES 密文 )           # 例: u1ZnEXLPi9e3wkucwvnqSPrk...
```
   - 多条请求 body 的**前 64 字节密文完全相同**（固定前缀 `u1ZnEXLPi9e3wkucwvnqSPrkHBkl2xNC1OmA4vQ1ryAwTWaYKf7ModniRMW4v8Y6+QV...`），说明是 **ECB 或固定 IV 的 AES**，明文头部相同 → 对分组密码而言是可利用的弱点。
   - `SIGNATURE` = 请求完整性校验（时间戳 + 密钥派生）。

2. **明文 JSON 体** —— promotion/init、analytics：参见记录 #29，包含设备画像：
```json
{"user":{"language":"zh-hans","device_country":"CN","hive_country":"SG","server_id":"LIVE",
  "sdk_version":"4.26.7.0","did":"5402449516","app_version":"1.4.08", ...},
 "game":{"appid":"com.com2usholdings.starsailors.android.google.global.normal",
  "app_versioncode":233,"sdk_version":"4.26.7.0"}}
```

3. **Hive AAS 网关** `aas.withhive.com/gateway.php`：`Content-Type: application/octet-stream`，纯二进制（私有加密协议），用于设备认证/反作弊校验。

### 3.3 Hive SDK 完整接口清单（从 DEX 明文提取）
`provision`：`/provision/metadata-init-interaction`、`/get-agreement`、`/agreement-determine-base-player`、`/integration`、`/get-maintenance`、`/get-info`、`/get-blocked-country`、`/add-download`、`/addset-info`、`/notice-popup-settle-bill`
`auth`：`/idp`、`/auth/idp`、`/auth/idp-token`、`/auth/signin`、`/auth/signinidp`、`/auth/signinplayer`、`/auth/connect`、`/auth/disconnect`、`/auth/selectidp`、`/auth/identity/mobile_request`、`/auth/signout`、`/auth/logout_proc`
`api`（社交/好友/推广/推送）：`/api/login`、`/api/guestLogin`、`/api/preLogin`、`/api/logout`、`/api/signOut`、`/api/getUid`、`/api/getVid`、`/api/checkUid`、`/api/player/get-session`、`/api/oauth/token`、`/api/token/get-id`、`/api/init`、`/api/friends*`、`/api/v2/friends*`、`/api/banner`、`/api/review`、`/api/moregames`、`/api/reward`、`/api/message/*`、`/api/addressbook/*`
`push`：`/push/2/tokens`、`/push/agreement`、`/push/agreement/info`、`notification.qpyou.cn/push/apps/fcm/info/{appid}`

> 认证流典型顺序（由抓包时序还原）：`timezone 取国家` → `provision/metadata-init-interaction` → `provision/integration` → `provision/get-agreement` → `auth/idp` → `provision/get-maintenance` → `promotion/api/init` → `notification fcm/info` → **`sailor-live-game/Character/ServerInfo`（进入游戏服）**。

---

## 4. 资源结构（来自 `catalog.json`，12,338 条地址）

Unity Addressables 目录（`AddressablesMainContentCatalog`，Addressables 1.25.0）。远程 CDN 路径模板：
```
https://sailor-fn.qpyou.cn/sailor/serverdata/Global/Live_1.4.08/Android/{bundle}
https://sailor-fn.qpyou.cn/sailor/tabledata/Live_1.4.08/Android/version.json   ← 数值表入口
https://sailor-fn.qpyou.cn/sailor/serverinfo/serverinfo.json
```
环境 track 可为 `Alpha/TEST_x` | `Global/Review_1.4.08` | `Global/Live_1.4.08`。

### 4.1 资源总览
- 资源地址总数：**12,338**
- 本地 bundle：**482**；远程 bundle（`RuntimePath`）：21（主要是本地化/音频）
- 场景：**46**（其中**战斗 Stage 场景 33 个**，`Stage-001_1A` … `Stage-00X_Y`）
- 本地化语言：中简/中繁/英/日/韩/泰/越/印尼（string tables + asset tables + locales）

### 4.2 内容分类（按 bundle 名前缀）
| bundle 前缀 | 数量 | 含义 |
|---|---|---|
| `sailor_monster` | 80 | 怪物（模型/预制） |
| `sailor_skill_pc` | 60 | 玩家角色技能表现 |
| `sailor_skill_monster` | 51 | 怪物技能 |
| `sailor_character` | 50 | 可玩角色 |
| `sailor_voice` / `_ja` / `_ko` | 75/56/56 | 语音（多语言） |
| `sailor_common` | 17 | 公共资源 |
| `sailor_dialoguescripttable` | 1 | **对话脚本表** |
| `sailor_imagetable` | 1 | **图集索引表** |
| `sailor_cutscenetable` | 1 | **过场表** |
| `sailor_prefabtable` | 1 | **预制体索引表** |
| `sailor_skill_summon` / `_environment` | 1/1 | 召唤/环境技能 |
| `sailor_system`/`_outgame`/`_photo`/`_loading`/`_sound`/`_sound_stream` | 各 1 | 系统/外场/拍照/加载/音频 |

### 4.3 资源目录树（`Assets/_SAILOR/…`，按二级目录计数）
| 目录 | 资源数 | 说明 |
|---|---|---|
| `_Art/Character` | 2,760 | 3D 角色（模型/贴图/LOD/SDWMesh） |
| `_Art/Character2D` | 2,098 | 2D 立绘/头像 |
| `_Art/ITEM` | 1,758 | **道具图标**（物品体系） |
| `Prefabs/Timeline` | 1,378 | 演出时间轴 |
| `_Art/UI` | 1,345 | UI（含 `UI_INFINITEWAVE` 等玩法 UI） |
| `_Art/Effect` | 770 | 特效 |
| `_Design/Story` | 387 | 剧情 |
| `Prefabs/Character` | 175 | 角色预制 |
| `_Art/Dialogue` | 167 | 对话 |
| `_Scenes/Stages` | 34 | 关卡场景 |
| `Sounds/Stage` | 33 | 关卡音频 |
| `SOData/Push` | 3 | `SOPush-Default/Medium/Strong`（推送强度 ScriptableObject） |
| `_Tables/_Data` | 1 | `EffectInfoData.prefab`（表数据以 prefab 承载） |

### 4.4 花名册（ID 体系）
- **可玩角色 `PC####`：55 个唯一 ID**。编号规律 `PC1[rank][index]`，如 `PC1101–PC1107`（1 系）、`PC1201–PC1212`（2 系）、`PC1301–PC13xx`（3 系）；另有 `PC101` 等早期编号。按百位分组推测为**属性/阵营分组**。
- **怪物/NPC `NP####`：66 个唯一 ID**（`NP501`、`NP5011–NP50xx`、`NP5021–NP5027`、`NP5031+` …）。
- 技能资源按角色 ID 绑定：如 `sailor_skill_pc...`、`sailor_monster_assets_np5026...`、`sailor_character_assets_pc1308...`（见抓包 #39–#50 的 bundle 下载）。

### 4.5 玩法推断（由场景/UI/目录命名）
- **回合制战斗**：`_Scenes/Ingame/1_BattleHUD`、`Stages/Battle/Stage-*`、`BattleHUD`。
- **关卡推进**：`Stage-001_1A/1B/1C … _5_1(Boss)`，章-节-分支-Boss 结构。
- **外场系统**：`Outgame/0_Outgame`、`PhotoMode-*`（Lobby/Shop/Story/Adventure/Community/Inchant）。`Inchant`=强化/附魔系统。
- **无尽玩法**：`UI_INFINITEWAVE`（Infinite Wave）。

---

## 5. 游戏数值体系（如何获取）

真正的数值表（角色基础属性、成长、技能倍率、掉落、商店价格、Gacha 概率）**不在本地文件内**，它们在运行期从 CDN 下载：

```
入口：  https://sailor-fn.qpyou.cn/sailor/tabledata/Live_1.4.08/Android/version.json
表数据：https://sailor-fn.qpyou.cn/sailor/tabledata/Live_1.4.08/Android/<各表bundle>
```

`version.json` 列出每张表的版本与文件名；表本体是 Unity bundle（内含 ScriptableObject / `*table`）。要拿到数值：
1. `GET version.json` → 得到表清单与哈希。
2. 逐张 `GET` 对应 bundle（走 `sailor-fn` CDN，**无鉴权**，`UnityWebRequest` UA 即可）。
3. 用 AssetStudio / UnityPy 解包 bundle 内 ScriptableObject，导出字段即为数值表（本地环境需补装 UnityPy 或 AssetStudio）。

> 由于 §2 的 metadata 加密，ScriptableObject 的**字段名**在纯 bundle 里可能显示为序号/缺失（依赖类型树）。若 bundle 带 TypeTree 则可直读；否则需结合（解密后的）metadata。建议优先尝试直接下载 `tabledata` 并用 UnityPy 读 TypeTree。

可确认存在的数值相关载体：`_Tables/_Data/EffectInfoData.prefab`、`sailor_*table`（dialogue/image/cutscene/prefab）、`SOData/Push/SOPush-*`（推送配置）。

---

## 6. Android / DEX 层（Hive SDK 平台）

4 个 DEX 共导出 **28,564 个类型 / 257,437 条字符串**。按包名 top：

| 类型数 | 包 | 用途 |
|---|---|---|
| 6,530 | `com.google.android` | GMS/Play |
| 1,982 | `com.google.common` | Guava |
| 1,943 | `kotlin.reflect.jvm` | Kotlin 反射 |
| 750 | `com.hive.protocol` | **Hive 网络协议层** |
| 641 | `com.bumptech.glide` | 图片加载 |
| 553 | `com.hive.authv4` | **Hive 账号 v4** |
| 521 | `com.google.firebase` | Firebase |
| 366 | `com.hive.promotion` | 推广/公告 |
| 296 | `com.adjust.sdk` | Adjust 归因 |
| 261 | `com.hive.auth` | 旧版认证 |
| 237 | `com.android.billingclient` | Google 支付 |
| 233 | `com.hive.social` | 社交/好友 |
| 217 | `com.hive.iapv4` | **Hive 内购 v4** |
| 216/214/131/128 | `com.hive.core/plugin/ui/analytics` | 核心/插件/UI/分析 |

Manifest 关键组件：
- 主 Activity：`com.com2us.game.MainActivity`（Unity Player）。
- 安全：`com.com2us.security.HerculesHiveInitProvider`（加固，见 §2.4）。
- Hive 初始化链（`androidx.startup` Provider）：`HiveCoreInitializer`、`HiveMembershipInitializer`、`AuthV4`、`IapV4Initializer`、`PromotionInitializer`、`AnalyticsInitializer`、`AdjustInitializer`、`FirebaseInitializer`、`GoogleFcmInitializer`、`AppleSignInInitializer`、`GooglePlayGamesInitializer`、`InAppReviewInitializer`、`ConsentModeInitializer`。
- 登录渠道探测：facebook / kakao / twitter / whatsapp；模拟器商店探测：mumu / microvirt / vphone / koplay / uncube（反作弊/环境识别）。
- 权限：`INTERNET`、`ACCESS_NETWORK_STATE`、`POST_NOTIFICATIONS`、`FOREGROUND_SERVICE(_DATA_SYNC)`、`RECEIVE_BOOT_COMPLETED`、`VIBRATE`、`WAKE_LOCK`、`AD_ID`、`BIND_GET_INSTALL_REFERRER_SERVICE`、`vending.BILLING` 等。

**DEX 层不含战斗/养成逻辑**——它只是平台 SDK。游戏玩法逻辑全部在 IL2CPP（加密 metadata + 缺失 so）里。

**DEX 内发现的真实域名**：`auth.qpyou.cn/callback`、`terms.withhive.com/terms/policy/view/M121/T75`（及 `M25/T74`）、`image-glb.qpyou.cn`、`www.withhive.com`、`analytics-log.withhive.com`，以及 Google/Firebase/Adjust 标准端点。

---

## 7. 服务端复刻实现建议

目标：搭建可让客户端 1.4.08 跑起来的私服。分两大块。

### 7.1 平台层（Hive）——"骗过初始化"
客户端启动强依赖 Hive 流程（§3.2）。最省力方案是**DNS/MITM 重定向 + 返回最小合法响应**（服务器上已有 `request_logger.py` 雏形，可扩展为"应答器"）：
- 把 `*.qpyou.cn` / `*.withhive.com` 指向自建服务器（`/etc/hosts` 或 DNS）。
- 对以下接口回**固定成功响应**（需按 Hive 格式包 `result_code`/`result_message`）：
  - `provision/metadata-init-interaction`、`provision/integration`、`provision/get-agreement`、`provision/get-maintenance`（返回"无维护"）、`provision/get-blocked-country`（放行）。
  - `auth/idp` / `api/guestLogin`（发放一个假的 `did`/`vid`/`player_token`/session）。
  - `promotion/api/init`、`notification/.../fcm/info`、`analytics-log /v1/recv`（回 200 即可）。
  - `aas.withhive.com/gateway.php` 是二进制私有协议，**最难**；若 Hercules 反作弊校验强制依赖它，可能需要在客户端侧 patch 绕过（Frida/so patch）。
- 加密体接口（`ISCRYPT:1`）：若只需"能过"，多数可回明文/固定密文；若服务端要解密其内容，需逆向 Hive AES 密钥（注意 §3.2 的固定前缀弱点，疑似 ECB/固定 IV）。

### 7.2 游戏层（`sailor-live-game.qpyou.cn`）——真正要实现的服务器
- **框架**：任意 HTTP(S) 框架（Python FastAPI / Node Express / .NET），路由 `POST /{Controller}/{Action}`，请求/响应 **JSON**，支持 `gzip/deflate`。
- **第一步接口**：`POST /Character/ServerInfo` → 返回区服信息（服务端时间、维护状态、资源版本 `Live_1.4.08`、CDN 基址）。
- **资源/数值**：直接把 `sailor-fn.qpyou.cn` 反代到官方 CDN，或镜像 `serverdata/` 与 `tabledata/` 到自建 CDN（这些是无鉴权静态文件，`request_logger.py` 的 `/mirror/` 已能抓取真实响应）。
- **接口清单补全**：当前抓包只到登录初始化。**下一步必须**：在真机/模拟器上用现有 MITM（`sailor-live-game.qpyou.cn` 指向服务器并转发+记录）跑完"登录→主城→一场战斗→抽卡→商店"，把 `/{Controller}/{Action}` 全量接口与 JSON 字段抓全，再据此定义数据模型。
- **数据模型来源优先级**：
  1. **抓包的真实 JSON**（最可靠，字段名/类型直接可见）。
  2. **下载 `tabledata` 用 UnityPy 读 TypeTree**（拿静态配置：角色/技能/关卡/掉落/商店/概率）。
  3. （可选，最费力）补齐 `libil2cpp.so` + 完整 metadata，Frida dump 后 Il2CppDumper，得到精确 C# 结构体定义。

### 7.3 建议的服务端模块划分（与资源域对应）
`Account/`（登录态、会话）、`Character/`（角色列表/养成）、`Battle/`（回合制结算）、`Stage/`（关卡/章节进度）、`Inventory/`（道具 `ITEM`）、`Shop`/`Webshop`（`showwebshop.json`）、`Gacha`（召唤，`sailor_skill_summon`）、`Quest`、`Minigame`（`showminigame.json`）、`Mail/Social`。

---

## 8. 待办 / 为复刻必须补齐的输入
1. **完整 `base_assets.apk`**（重新下载完整 XAPK）→ 得到完整 19.26MB metadata 与所有 bundle。
2. **`libil2cpp.so`（arm64-v8a）** → 配合 Frida 运行期 dump 解密 metadata，才能导出 §2 要求的类/字段/方法。
3. **服务器完整 `requests.jsonl`（855 条）** → 补齐 `sailor-live-game.qpyou.cn` 业务接口（当前样本仅 50 条、未覆盖战斗/抽卡）。
4. **UnityPy 或 AssetStudio**（本地无 Python，需另装）→ 解包 `tabledata` bundle 读数值表 TypeTree。

---

## 9. 附录

### 9.1 环境与版本常量
```
Unity:        2022.3.62f3   (UnityWebRequest/1.0, libcurl/8.10.1-DEV)
Addressables: 1.25.0
Hive SDK:     4.26.7.0  (Hive_Core_v26.7.0 / Hive_Protocol_v26.7.0)
appVersion:   1.4.08    versionCode 233   build_time 202609041014
channel:      C2S   market: GO(Google)   company: GAMEVIL(companyIndex 2)
server_id:    LIVE   track: Release
Build GUID:   bd3878bae2f742128b81df6369b14e61
```

### 9.2 关键远程路径模板
```
serverinfo : https://sailor-fn.qpyou.cn/sailor/serverinfo/serverinfo.json
webshop    : https://sailor-fn.qpyou.cn/sailor/webshop/showwebshop.json
minigame   : https://sailor-fn.qpyou.cn/sailor/minigame/showminigame.json
locale     : https://sailor-fn.qpyou.cn/sailor/Locale/locale_live.json
            https://sailor-fn.qpyou.cn/sailor/Locale/1.4.2/history.json
catalog    : https://sailor-fn.qpyou.cn/sailor/serverdata/Global/Live_1.4.08/Android/catalog_starsailors.hash
tabledata  : https://sailor-fn.qpyou.cn/sailor/tabledata/Live_1.4.08/Android/version.json
bundles    : https://sailor-fn.qpyou.cn/sailor/serverdata/Global/Live_1.4.08/Android/<name>_<md5>.bundle
game-rpc   : https://sailor-live-game.qpyou.cn/{Controller}/{Action}   (POST, JSON)
```

### 9.3 生成的中间产物（`E:\gameqifei\tools\`）
```
MetaScan.ps1 / DexScan.ps1          分析脚本（可复用）
meta_entropy.tsv                    metadata 熵分布（证明加密+截断）
internal_ids.txt                    12,338 条 Addressables 资源地址
all_types.txt (28,564)              DEX 全类型
all_strings.txt (257,437)           DEX 全字符串
dex_classes*_strings/types.txt      各 DEX 原始导出
```

### 9.4 诚实的局限声明
- IL2CPP 类/字段/方法/枚举 **未能导出**（加密+截断+缺 so），§4/§5 的数据结构是**由资源命名、抓包 JSON、场景结构推断**，非反编译确证。
- 网络接口清单**不完整**，仅覆盖登录初始化阶段；业务接口需按 §7.2 补抓。
