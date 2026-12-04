# Star Sailors 逆向工程情报简报

## 游戏基础信息
- **游戏名**: Star Sailors: Turn-Based RPG  
- **开发商**: Com2uS Holdings
- **包名**: `com.com2usholdings.starsailors.android.google.global.normal`
- **版本**: 1.4.08
- **引擎**: Unity (IL2CPP编译)
- **Build GUID**: bd3878bae2f742128b81df6369b14e61

## 文件结构
### XAPK (360MB, 下载不完整)
```
├── com.com2usholdings.starsailors.android.google.global.normal.apk (12MB) - 主APK
└── base_assets.apk (349MB, 部分损坏) - 资源包
```

### 主APK内容 (已完整解包到 E:\gameqifei\apk_extract\)
```
├── classes.dex (7.88MB)     - Java字节码 #1
├── classes2.dex (8.54MB)    - Java字节码 #2
├── classes3.dex (5.09MB)    - Java字节码 #3
├── classes4.dex (1.81MB)    - Java字节码 #4
├── AndroidManifest.xml      - 应用清单
├── resources.arsc (1.55MB)  - 编译后资源
├── assets/appguard/         - AppGuard安全保护
├── res/                     - Android资源(布局/图片等)
└── kotlin/                  - Kotlin标准库
```

### base_assets 已提取内容 (372个文件, 到 E:\gameqifei\base_assets_full\)
```
├── assets/aa/catalog.json (4.9MB)           - ★ Unity Addressables资源目录
├── assets/aa/settings.json                   - AA配置
├── assets/aa/AddressablesLink/link.xml       - 资源链接
├── assets/aa/Android/*.bundle                - 本地化/音频资源包
├── assets/bin/Data/boot.config               - Unity启动配置
├── assets/bin/Data/level0.split* (21个)      - 场景数据
├── assets/bin/Data/level1.split* (2个)       - 场景数据
├── assets/bin/Data/ScriptingAssemblies.json  - ★ DLL引用列表
├── assets/bin/Data/Managed/Metadata/global-metadata.dat (19.26MB) - ★★★ IL2CPP元数据(核心)
└── assets/bin/Data/Managed/Resources/*.dat   - DLL资源数据
```

### 缺失文件 (XAPK下载不完整)
- **libil2cpp.so** - ARM64 native库 (IL2CPP编译的游戏逻辑)
- 可能的其他native .so库 (FMOD音频等)

## 技术栈分析

### 核心游戏程序集 (从ScriptingAssemblies.json)
| DLL名称 | 类型 | 说明 |
|---------|------|------|
| Assembly-CSharp.dll | 游戏逻辑 | ★ 主要游戏代码 |
| Assembly-CSharp-firstpass.dll | 游戏逻辑 | 插件/早期初始化代码 |
| Google.Protobuf.dll | 网络协议 | ★ 表明使用Protocol Buffers通信 |
| Newtonsoft.Json.dll | 数据序列化 | JSON处理 |
| FMODUnity.dll | 音频 | FMOD音频引擎 |
| Unity.Addressables.dll | 资源管理 | Addressables资源系统 |
| Unity.Localization.dll | 多语言 | 支持中/日/韩/英/泰/越/印尼 |
| DOTween.dll / DOTweenPro.dll | 动画 | 补间动画 |
| Cinemachine.dll | 相机 | Unity Cinemachine |
| MagicaClothV2.dll | 布料 | 布料物理模拟 |
| Unity.InputSystem.dll | 输入 | 新输入系统 |
| MCPForUnity.Runtime.dll | 未知 | MCP集成? |
| Coffee.SoftMaskForUGUI.dll | UI | 软遮罩UI |
| LeTai.TranslucentImage.dll | UI | 半透明图像效果 |
| Febucci.TextAnimator.dll | UI | 文字动画 |
| DemiLib.dll | 工具 | 开发辅助库 |
| MeshCombineStudio.Runtime.dll | 优化 | 网格合并 |

### 关键发现
1. **网络协议使用 Google Protobuf** - 这意味着客户端与服务器通信使用二进制protobuf编码
2. **IL2CPP编译** - C#代码编译为native代码，但global-metadata.dat保留了完整的类型信息
3. **AppGuard保护** - Com2uS自家的反作弊/防篡改系统
4. **多语言支持** - 中文简繁、日、韩、英、泰、越、印尼

## 服务器现状 (103.146.124.205)
- **OS**: Ubuntu 22.04 (5.15.0-30-generic), 16GB RAM, 29GB磁盘
- **现有部署**: Python3 HTTPS请求记录器 (MITM代理)
  - 监听 443 (HTTPS) + 56727 (HTTP)
  - 脚本: `/root/sailor_server/request_logger.py`
  - 日志: `/root/sailor_logs/requests.jsonl` (~1MB, 855条记录)
  - SSL证书: `/root/sailor_certs/server.crt` + `server.key`
- **当前流量**: 仅互联网扫描器探测，尚无实际游戏流量
- **注意**: 这是已有的测试服环境，新的自建服务器需要与之区分

## 分析重点

### global-metadata.dat (19.26MB)
这是逆向的核心。IL2CPP的global-metadata.dat包含:
- 所有C#类/结构体定义（类名、命名空间）
- 所有字段（名称、类型、偏移）
- 所有方法签名
- 所有字符串字面量
- 枚举定义
- 接口定义

### catalog.json (4.9MB)
Unity Addressables资源目录，包含:
- 所有AssetBundle的键名和路径
- 资源依赖关系
- 加载策略

### 4个DEX文件 (23.32MB total)
Android层Java/Kotlin代码，包含:
- 网络层初始化
- Google Play服务集成
- Firebase Analytics
- 推送通知
- 应用内购买
- AppGuard初始化
