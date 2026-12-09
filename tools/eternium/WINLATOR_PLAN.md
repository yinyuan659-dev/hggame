# Eternium PC → Android (Winlator) 跑通计划

目标：**先在 Android 上把 Steam PC 版跑起来**。协议已确认等同手机，后做。

## 已确认事实

| 项 | 值 |
|---|---|
| 路径 | `F:\game\steam\steamapps\common\Eternium` (~1.56 GB) |
| 入口 | `MageAndMinions.exe` + `MageAndMinions.s86` |
| 引擎 | Marmalade 8.6.1 / GLES2 / ANGLE |
| Steam | appid **981600**，`steam_api.dll` 在场，无 3rd-party DRM |
| 主 API | `gameserverurl.txt` = `https://android-mm.makingfun.com/api/json/v3`（与手机一致） |
| CDN | `cdnrepo.txt` = `http://eternium.cachefly.net/eternium/steam1` |
| pairip | **无**（仅 Play 安卓包有） |

切私服 = 改 `gameserverurl.txt` 一行明文。协议复用 A 线成果。

## 步骤（按序）

### 0. PC 本机冒烟（可选但推荐）
在 Windows 上先确认能进主菜单，排除“包坏了 / Steam 依赖硬卡死”。
- 写 `steam_appid.txt` 内容 `981600`
- 若无 Steam 客户端在跑：换 Goldberg / steam_api stub，或保持 Steam 开着再开 exe
- 期望：窗口起来、能进标题/登录

### 1. 准备 Winlator 宿主
- 装官方 Winlator（普通 App，MagicOS 不拦）到华为 FNE-AN00 或雷电
- 参考 Noita 包结构：Wine 前缀 + Box64 + DXVK/Turnip + Proton 可选
- 推荐：Winlator 7.1+ / Frost / Bionic 新分支（GLES2 老游戏用 WineD3D 或 ANGLE 透传均可试）

### 2. 拷游戏进容器
把整个 `Eternium` 目录放进容器：
`.../drive_c/Eternium/`（或 `drive_c/Program Files/Eternium/`）
启动快捷方式指向：`C:\Eternium\MageAndMinions.exe`

### 3. 处理 Steam 依赖
- 容器内放 `steam_appid.txt` = `981600`
- 用 **Goldberg Emulator** 替换 `steam_api.dll`（x86，注意是 32-bit 游戏）
- 或 Winlator 自带 Steam 兼容层 / 环境变量关掉强制校验

### 4. 容器推荐设置（起步）
- 架构：x86（Box86）或 x86_64（若 exe 是 32-bit 则 Box86）
- 图形：Vulkan → DXVK **或** WineD3D（GLES2/ANGLE 游戏优先试 WineD3D / VirGL）
- 分辨率：1280x720 或 960x540
- 内存：游戏 `MemSize0≈830MB`，容器给 ≥2–3GB
- 输入：先外接键鼠验证；再配屏幕虚拟按键（点击流）

### 5. 验收标准（本阶段）
- [ ] 容器内启动无立刻崩溃
- [ ] 进到标题 / 登录 UI
- [ ] 能连上官方 `android-mm.makingfun.com`（证明网络栈 OK）
- [ ] （下一步）改 `gameserverurl.txt` 指本机/私服仍能握手

## 不在本阶段做的
- 私服实现、checksum 逆向、触摸手势还原、打成独立分发 APK（可后仿 Noita 打包）
