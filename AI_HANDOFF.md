# Star Sailors 私服项目 — AI 对接文档

> 本文档供接手的 AI / 开发者快速理解整个项目的现状、架构和资产位置。
> 项目根目录：`E:\gameqifei\`

---

## 1. 项目目标

为回合制 RPG 手游 **Star Sailors**（Com2uS Holdings，Unity IL2CPP）搭建一套自建服务端，
使客户端在修改 DNS/hosts 后连接到自建服务器即可运行，完全脱离官方服务器与 CDN。

- 游戏包名：`com.com2usholdings.starsailors.android.google.global.normal`
- 版本：1.4.08 / Unity 2022.3.62f3 / IL2CPP metadata v31
- 自建服务器：`103.146.124.205`（Ubuntu 22.04，root 密码 `RTjKddwTz0`，端口 22）

---

## 2. 整体架构

```
┌─────────── 客户端（雷电模拟器，改 hosts）───────────┐
│  所有 *.qpyou.cn / *.withhive.com → 103.146.124.205  │
└──────────────────────┬───────────────────────────────┘
                       │
        ┌──────────────┼────────────────┬─────────────┐
        ↓              ↓                ↓             ↓
   游戏服务器      聊天服务器         CDN资源        Hive平台Mock
   HTTP 443       TCP 17778         HTTP           (同游戏服进程)
   /{Ctrl}/{Act}  AES256+Protobuf   /sailor/*      provision/auth/...
        │                                │
        ↓                                ↓
   PostgreSQL ←──────────────────── 本地资源镜像(4GB)
        ↑
   GM 管理后台（独立进程，读写同库）
   Vue3 前端 + C# API
```

### 协议要点
- 主游戏服：`POST /{Controller}/{Action}`，Body = Protobuf `JsonPacket{int32 PacketID=1; bytes BytesData=2}`，`BytesData` 是 Newtonsoft JSON（PascalCase）序列化的 Req/Res 对象。
- **例外**：`Character/ServerInfo` 返回**裸 Protobuf `ServerInfo`**（不是 JsonPacket 信封）。
- 聊天/公会：独立 TCP + AES256 + Protobuf（`C2Chat`/`Chat2C`），长度前缀分包。

---

## 3. 代码资产

### 3.1 游戏服务器 `E:\gameqifei\server\`
| 项目 | 内容 |
|------|------|
| `StarSailors.Shared` | 166 枚举 / 351 Req / 324 Res / 247 数值表 schema / 183 模型 / Protobuf 信封（JsonPacket, ServerInfo）|
| `StarSailors.Server` | ASP.NET Core 主服：协议中间件、34 个生成控制器(215 路由)、PacketDispatcher、PlayerService、IdGenerator、Hive Mock、CDN 服务 |
| `StarSailors.Database` | EF Core + PostgreSQL，8 张表，新玩家自动建档 |
| `StarSailors.Chat` | TCP 聊天骨架（长度前缀分包）|

- 构建：`C:\Users\Administrator\dotnet8\dotnet.exe build StarSailors.sln`（0 错误 0 警告）
- 部署：`Dockerfile` + `docker-compose.yml`（自动拉起 PostgreSQL）
- 配置：`src/StarSailors.Server/appsettings.json`（IP 103.146.124.205，端口 443/56727，聊天 17778）
- 已实测接口：`Character/ServerInfo`（返回配置 IP）、`Common/KeepAlive`（信封往返）、Hive Mock、CDN
- 核心已实现：Login(游客建号)/LoadUserData/CreateChar/AppGuardValify/Logout/Version
- 其余 ~200 路由：生成控制器统一返回空数据 + ErrorCode=0

### 3.2 GM 管理后台 `E:\gameqifei\gm-panel\`
| 部分 | 内容 |
|------|------|
| `backend/` | ASP.NET Core 8 API，9 Controller（Dashboard/Player/Mail/Shop/Ban/GameConfig/Log/Announcement/Auth）|
| `frontend/` | Vue3 + Element Plus + TS，12 页面，暗色中文界面 |

- 后端运行：`cd backend && C:\Users\Administrator\dotnet8\dotnet.exe run`（默认 127.0.0.1:5080）
- 前端运行：`cd frontend && npm run dev`（localhost:5173）
- 默认账号：`admin` / `Admin@123456`
- 生产必须提供 `Jwt__Key`（≥32 字节），首启随机生成管理员密码（仅日志出现一次）
- 数据模型：`backend/.../Models/Game/GameEntities.cs` 镜像游戏服 8 张表 + GM 额外表（公告/封号/配置）
- 验证：159 API 测试 + 15 启动测试 + 17 界面测试全通过（jsdom，未在真实浏览器点过）

### 3.3 GM 功能状态
| 功能 | 状态 |
|------|------|
| 改金币/钻石/体力/等级、加角色/道具、发邮件 | ✅ 直接读写游戏库，立即生效 |
| 封号 | ⚠️ GM 已写 `account.IsBlocked`，游戏服未检查（见 FIX_PROMPTS 问题2）|
| 维护模式/公告/常量/抽卡/商店配置 | ⚠️ GM 已写库，游戏服未读取 |
| 在线心跳/登录日志 | ⚠️ 游戏服未上报，仪表盘按最近登录估算 |

---

## 4. 逆向资产

| 文件 | 内容 |
|------|------|
| `METADATA_ANALYSIS.md` | ⭐ 核心规格：35 Controller/220 Action、348 Req/322 Res 字段、148 存档模型、247 表 schema、248 错误码、协议格式 |
| `REVERSE_ANALYSIS.md` | 网络架构、Hive 认证流程、CDN 结构 |
| `RESKIN_DOC.md` | 换皮外包对接文档（资源替换清单）|
| `INTEL_BRIEFING.md` | 项目总情报 |
| `dumped/global-metadata-decrypted.dat` | 运行时内存 dump 的明文 metadata（magic 0xFAB11BAF v31，19.26MB）|
| `dumped/lib/arm64-v8a/libil2cpp.so` | 完整 native 库（116MB）|
| `dumped/il2cpp_output/` | Il2CppDumper 输出 |
| `dumped/meta_export/` | 分类导出（types/methods/strings/fields）+ 解析脚本 |
| `server/tools/codegen/` | metadata→C# 代码生成器（parse_metadata.py + gen_csharp.py）|

### 如何拿到的明文 metadata（关键突破）
1. 完整 XAPK 装入雷电模拟器（Root + 机型伪装 Samsung S23，绕过 AppGuard 模拟器检测）。
2. 游戏运行时 AppGuard/Hercules 在内存中解密 metadata。
3. root 权限 `dd /proc/<pid>/mem` 直接 dump 解密后的内存区（magic 0xFAB11BAF 验证）。
4. Il2CppDumper + Craft Anything + 自研 C# 解析器导出全部类型/字段/方法。
> AppGuard 的加密只防静态分析，运行时内存必然是明文——这是绕过的原理。

---

## 5. 游戏资源镜像（4GB）

位置：`E:\gameqifei\cdn_mirror\emulator_cache\`（945 文件，4044MB，从模拟器 adb pull）
```
UnityCache/Shared/   3.7GB  所有 bundle（角色/怪物/UI/特效/音频 + 数值表 tabledata）
FMODStreamBanks/     160MB  音频
Locale/              39MB   多语言文本
il2cpp/              20MB   运行时资源
```
另有：
- `cdn_mirror/from_emulator/catalog_starsailors.json`（5MB 资源目录）
- `cdn_data/serverinfo.json`（官方服务器配置格式参考）

> 数值表（tabledata）已混在 UnityCache 里，但尚未解包成 JSON（见 FIX_PROMPTS 问题4）。

---

## 6. 客户端接入方式

### 当前可行：原版 APK + 改 hosts（推荐开发测试）
1. 雷电模拟器安装**官方完整 XAPK**（能过 AppGuard）。
2. 改模拟器 `/etc/hosts`，把所有游戏域名指向 `103.146.124.205`：
   ```
   103.146.124.205 sailor-live-game.qpyou.cn
   103.146.124.205 sailor-fn.qpyou.cn
   103.146.124.205 provision.qpyou.cn
   103.146.124.205 auth.qpyou.cn
   103.146.124.205 promotion.qpyou.cn
   103.146.124.205 notification.qpyou.cn
   103.146.124.205 timezone.qpyou.cn
   103.146.124.205 analytics-log.withhive.com
   103.146.124.205 aas.withhive.com
   ```
3. 服务器需配 HTTPS 证书（自签 CA 装入设备信任，或 `sailor_certs/` 下已有的证书）。

### 重打包方案（去 AppGuard）— 未完成
- 尝试过去除 Java 层 AppGuard + 替换明文 metadata + 重签名。
- **阻断点**：`libil2cpp.so` 依赖 `libcompatible.so`（INCA 加固库），`SoLibraryStart` 既做反篡改自杀检测又负责填充 IL2CPP 函数表，二者耦合，静态 patch 无法绕过。
- 后续方案：Frida Gadget 运行时 hook（见历史分析）。
- 产物：`E:\gameqifei\repack\`（可安装但启动被 native guard 杀）。

---

## 7. 待办（详见 FIX_PROMPTS.md）

| # | 问题 | 优先级 |
|---|------|--------|
| 1 | UID 生成器重启后主键冲突 | 高 | ✅ 已修复（IdGenerator.Initialize 启动读 MAX 续号，测试通过）|
| 2 | 游戏服未读取 GM 写入的封号/维护/公告/配置 | 中 | ✅ 已修复（GmBridge：登录查封号/ServerInfo 维护/GachaRate 读库，测试通过）|
| 3 | 启动顺序依赖（改用 EF Migrations）| 中 | ✅ 已修复（游戏服 EF Core Migrations；GM 后台改为等待重试）|
| 4 | 247 数值表只有列定义没数值 | 中 | ⏳ 受阻于客户端 INCA 加固。**完整侦察与接力方案见 `tools/TABLEDATA_RECON.md`**。结论：数值表是 CDN 上 AES256 加密的 Unity bundle，运行时解密进内存；真实数值的提取被 INCA（加壳+inline-svc反调试+混淆注册）挡住。**唯一高成功率路径**：在**原生 arm64 环境**（Apple Silicon Mac 的 arm64 模拟器，或可解锁的 arm64 真机如 Pixel）用 **Magisk+Zygisk + Zygisk-Il2CppDumper / 原生 arm64 Frida** 进程内 dump。**注意：x86 模拟器（雷电等）因 ARM 转译无法用 Frida/Zygisk 触达 arm64 il2cpp——此路不通。** |

### 其他已知问题
- 客户端资源里只找到 54 个 PC#### 角色编号（非 55）。
- `TGameConst` 实际 74 个可配置键（排除 value__/NONE/MAX_COUNT），初始值为 0。
- 聊天服为框架，战斗为 mock，均未完整实现。

---

## 8. 工具链位置

| 工具 | 路径 |
|------|------|
| .NET 8 SDK | `C:\Users\Administrator\dotnet8\dotnet.exe` |
| 雷电模拟器 | `C:\LDPlayer\LDPlayer9\`（adb: `C:\LDPlayer\LDPlayer9\adb.exe`，设备 emulator-5554）|
| Frida | `E:\game\tools\frida\`（server 已 push 到模拟器 /data/local/tmp/）|
| Il2CppDumper | `E:\game\tools\il2cppdumper\Il2CppDumper.exe` |
| apktool | `E:\game\tools\apktool\apktool.jar` |
| 7-Zip | `C:\Program Files\7-Zip\7z.exe` |
| Craft Anything | `E:\gameqifei\craft-anything\...\craft-anything-cli.exe` |
| plink/pscp (SSH) | `E:\gameqifei\plink.exe` / `pscp.exe`（服务器 hostkey: SHA256:zhSDYG+eS1cLENgarkxhlIonWn19I1J9oHsStOt06qc）|

---

## 9. 部署流程（草案）

```bash
# 1. 上传游戏服 + GM + 4GB资源到服务器
#    用 pscp 或 docker 镜像推送

# 2. 服务器上启动（docker-compose）
cd /root/starsailors
docker-compose up -d   # 自动拉起 PostgreSQL + 游戏服

# 3. 游戏服建表后，启动 GM 后台

# 4. 配置 Nginx HTTPS 反代（证书在 /root/sailor_certs/）

# 5. 模拟器改 hosts → 启动游戏 → 验证登录
```

> 当前 `103.146.124.205` 上已有一个 Python 请求记录器（`/root/sailor_server/request_logger.py`，占用 443/56727），部署前需先停掉它。
