# 衔接问题修复 — AI 提示词集

> 用途：把下面每个提示词单独贴给 AI（在独立窗口执行），逐个修复游戏服务器与 GM 后台的衔接问题。
> 项目根目录：`E:\gameqifei\`
> 游戏服务器：`E:\gameqifei\server\`（C# .NET 8，4 个项目）
> GM 后台：`E:\gameqifei\gm-panel\`（C# 后端 + Vue3 前端）
> .NET SDK：`C:\Users\Administrator\dotnet8\dotnet.exe`
> 数据库：PostgreSQL，连接串 `127.0.0.1:5432/starsailors`

---

## 问题 1：UID 生成器重启后主键冲突（高优先级）

### 背景
`E:\gameqifei\server\src\StarSailors.Server\Services\IdGenerator.cs` 当前实现中：
- 角色/宠物/碎片/装备等实例 UID 用内存中的 `Interlocked.Increment`，起点是固定的号段起始值（`TeamPresetConst.CHAR_START_UID` 等）。
- **问题**：服务器每次重启，计数器都从号段起点重新开始，会和数据库里已存在的行撞主键。
- GM 后台为了规避，用的是各号段末尾 10% 的区间，但这是临时绕过，根本问题在游戏服。

### 任务
修改 `IdGenerator.cs`，让实例 UID 分配在重启后不会冲突。两个可选方案（选其一实现）：

**方案 A（推荐）：启动时从数据库读取当前各号段最大值，计数器从 max+1 开始**
- 在 `IdGenerator` 增加一个 `Initialize(GameDbContext db)` 方法，启动时调用。
- 对每个号段（char/pet/memoryPiece/equipment/artifact/item/gacha），查询对应表中该号段范围内的 MAX(uid)，把计数器初始化为 `max+1`（若无记录则用号段起点）。
- 在 `Program.cs` 的服务启动流程里，于数据库迁移/建表之后调用 `Initialize`。

**方案 B：改用雪花算法（时间戳+序列），每个号段用不同的 worker 前缀**
- 保证时间单调递增即可，不依赖数据库。
- 注意：客户端会校验实例 UID 落在 `TeamPresetConst` 指定的号段内，雪花 ID 可能超出号段范围——**需先确认号段位宽是否够放时间戳**。如果不够，必须用方案 A。

### 验收
- 写一个测试：建几个角色 → 重启 IdGenerator（重新 Initialize）→ 再建角色 → 断言新 UID > 旧 UID 且不重复。
- `dotnet build` 0 错误。

---

## 问题 2：游戏服未读取 GM 后台写入的标记（封号/维护/公告/配置）

### 背景
GM 后台已经把这些数据写入共享 PostgreSQL 库，但游戏服务器还没有读取：
1. **封号**：GM 维护 `account.IsBlocked`（含到期自动解除），游戏服登录时没检查。
2. **维护模式**：GM 写入维护配置，游戏服 `Character/ServerInfo` 没返回维护状态。
3. **公告**：GM 写入公告表，游戏服没下发。
4. **游戏常量/抽卡/商店配置**：GM 写入配置表，游戏服没读取。

### 任务
在游戏服务器侧增加读取逻辑：

1. **封号检查**：在 `Character/Login`（见 `GameHandlers.cs` / `PlayerService.cs`）里，登录时查 `account.IsBlocked` 和封禁到期时间。若封禁中，返回对应的 `ErrorCode`（查 `StarSailors.Shared.Enums` 里的封号相关错误码，如 `BLOCK_USER` / `BANNED` 之类）。
2. **维护模式**：`Character/ServerInfo` 的响应里，根据 GM 写入的维护配置表设置 `IsOutOfService` / `IsBlock` 字段和维护文案（8 语言 `MaintenanceMessage`）。
3. **公告**：找到公告相关的 Res（搜 `Notice` / `Announcement`），从 GM 写入的公告表读取下发。
4. **配置读取**：游戏常量（`TGameConst`）、抽卡（`TGachaRate`）、商店从数据库配置表读取，而不是硬编码。

### 关键
- GM 后台的表定义在 `E:\gameqifei\gm-panel\backend\...\Models\Game\GameEntities.cs`（镜像了游戏服的 8 张表 + 额外的 GM 表：公告、封号记录、配置等）。**先读这个文件**，确认 GM 写入了哪些表、什么列名。
- 游戏服的实体在 `E:\gameqifei\server\src\StarSailors.Database\Entities\`。
- 两边表名/列名必须一致（GM 是按游戏服的表名镜像的）。

### 验收
- GM 后台封一个号 → 游戏服登录该号返回封禁错误码。
- GM 开维护 → `Character/ServerInfo` 返回维护状态。
- `dotnet build` 0 错误。

---

## 问题 3：启动顺序依赖（建表时机）

### 背景
- 游戏服用 `EnsureCreated()` 建表，库里已有任何表时它就不再建。
- GM 后台在生产配置下发现缺游戏表会拒绝启动。
- 结果：空库必须先启动游戏服建表，再启动 GM 后台。

### 任务
把建表职责统一、消除顺序依赖。推荐做法：

1. **游戏服改用 EF Core Migrations** 代替 `EnsureCreated()`：
   - 在 `StarSailors.Database` 项目生成初始迁移：`dotnet ef migrations add InitialCreate`
   - 启动时调用 `db.Database.Migrate()` 而不是 `EnsureCreated()`。
   - `Program.cs` 里找到 `EnsureCreated` 调用点替换。
2. **GM 后台**：生产配置下若游戏表不存在，改为"等待并重试"或"友好报错提示先启动游戏服"，而不是直接崩。
   - 或者让 GM 后台也只读不建，并在文档里明确启动顺序。

### 验收
- 空库下，游戏服启动 → `Migrate` 建好所有表 → GM 后台能正常启动。
- `dotnet build` 0 错误，`dotnet ef` 迁移文件生成成功。

---

## 问题 4：数值表只有列定义没有数值（需从本地镜像解包）

### 背景
- 247 张数值表（`StarSailors.Shared/Tables/`）只有列定义（schema），没有实际数值。
- 真实数值在本地镜像的 Unity bundle 里：`E:\gameqifei\cdn_mirror\emulator_cache\UnityCache\Shared\`（约 3.7GB，945 个 bundle 文件）。
- 需要用 UnityPy 解包这些 bundle，读出 ScriptableObject 的 TypeTree，导出为 JSON，再导入数据库。

### 任务
1. 安装 UnityPy：`C:\Users\Administrator\dotnet8` 旁边有 Python，或用 `where python` 找到的 Python，执行 `pip install UnityPy`。
2. 写一个 Python 脚本 `E:\gameqifei\tools\extract_tables.py`：
   - 遍历 `E:\gameqifei\cdn_mirror\emulator_cache\UnityCache\Shared\` 下所有 bundle。
   - 用 UnityPy 加载，筛选出 MonoBehaviour / ScriptableObject 中名字含 `Table` / `T*`（247 张表）的对象。
   - 读 TypeTree 导出为 JSON，每张表一个文件，存到 `E:\gameqifei\cdn_mirror\tabledata_json\`。
3. 写导入逻辑（C# 或 Python）：把导出的 JSON 导入 PostgreSQL 对应的数值表。
   - 列定义参考 `E:\gameqifei\server\src\StarSailors.Shared\Tables\`。
   - 重点表：`TCharacterStat`（角色属性）、`TSkill`、`TEffect`、`TGacha`+`TGachaRate`（抽卡概率）、`TStage`/`TWave`（关卡）、`TGameConst`（74 个常量）、`TShop`。

### 关键
- metadata 分析报告：`E:\gameqifei\METADATA_ANALYSIS.md` §4、§5 有表结构说明。
- bundle 若带 TypeTree 可直读；若不带，需要结合解密的 `global-metadata.dat`（在 `E:\gameqifei\dumped\`）。
- `TGameConst` 实际 74 个可配置键（排除 `value__`/`NONE`/`MAX_COUNT`）。

### 验收
- `tabledata_json\` 下有 247 个（或尽可能多）JSON 文件，含真实数值。
- 至少 `TCharacterStat`、`TGacha`、`TGameConst` 成功导入数据库，数值非 0。

---

## 通用注意事项（所有任务都适用）

1. **包名不能改**：`com.com2usholdings.starsailors.android.google.global.normal`（客户端 IL2CPP 硬编码）。
2. **字段类型以解密 metadata 为准**（codegen 已交叉校验 2088 字段 0 冲突）：
   - `SUID` 是 string，`TID` 是 uint，`UID` 是 ulong，`IsCreate`/`Favorite` 是 byte，体力值是 double。
   - 给 byte 字段回 true/false 会导致客户端反序列化失败。
3. **JSON 用 Newtonsoft，PascalCase**，字段名与 metadata 精确一致。
4. **真实路由**（不是文档早期推断的）：`Character/Login`、`Character/LoadChar`、`Character/LoadStage`、`Common/KeepAlive`、`Mailbox/List`、`Version/Check` 等。完整路由见 `server/src/StarSailors.Shared/Packets/RouteTable.g.cs`。
5. **`Character/ServerInfo` 返回裸 Protobuf**（不是 JsonPacket 信封），其余业务接口才是信封包 JSON。
6. 每次改完跑 `C:\Users\Administrator\dotnet8\dotnet.exe build` 确认 0 错误。
7. 常量真实值：金币 TID=1001，钻石 TID=2001，体力 TID=1。

## 建议执行顺序
1. 先做**问题 1（UID）**——影响数据正确性，独立好改。
2. 再做**问题 3（迁移）**——为问题 2 的联调铺路。
3. 然后**问题 2（读取 GM 标记）**——需要两边联调。
4. 最后**问题 4（数值表）**——工作量最大，但不阻塞登录流程。
