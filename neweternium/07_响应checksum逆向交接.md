# 07 · 响应 checksum 逆向交接（给雷电/Windows 侧 AI 直接执行）

> ⚠️ **已过时**:本文"响应 checksum = SHA1"的假设是错的,实际是 **MD5(排序后的响应 JSON + salt)**。结论与证据见 `08_checksum定论_存档同步_GM后台.md`。本文仅保留 frida 抓取方法作为历史记录。

> 目标一句话：**用 frida 钩住客户端的"响应 checksum 校验器"，把它实际喂给哈希函数的那段字节原样打印出来**，回传给主线，主线据此在私服精确复制该 checksum，让客户端校验通过。**不要改客户端**（不能短路校验，否则分发出去完整性校验就废了）。

---

## 一、背景：现在到哪一步了

Eternium（`com.makingfun.mageandminions` 1.50.31，Marmalade/s3e）无壳包 + 自建私服。以下**全部已通**：

1. 无壳包、账户系统（mfp 登录）、`getSystemStatus` 重定向（status.mm→gamemm）、`startup` 已能打到私服。
2. **请求方向的 checksum 已 100% 逆清并用真实抓包验证**：
   - 算法：`checksum = SHA1(J + SALT)`，**SHA-1**，输出为 40 位小写十六进制。
   - `J` = 请求体里 `json=` 后 **url-decode 出来的 JSON 字符串**（即客户端序列化出的完整 mfmessage 信封字符串）。
   - `SALT = QGgdcO)A(m13%gU.cV~D`（20 字节，硬编码在 so 里，连接对象字段 `+0x30`）。
   - 已用两条真实请求（getTimeUTC / startup）验证完全吻合。
3. 私服已给**响应**也加了 `checksum` 响应头，值 = `SHA1(服务器发出的响应体 + SALT)`，且已自检"算的=发的"一致。

## 二、卡点（唯一剩余问题）

客户端对**主接口（`/api/json/v3`）的响应**会校验 `checksum` 响应头，报：
- 大响应（87KB 的 startup）→ `Server response error: missing checksum`
- 小响应 → `Server response error: checksum mismatch`

关键结论：私服响应头里的值 = `SHA1(实际发出的响应体字节 + SALT)`，**如果客户端是对"收到的原始响应体"做哈希，就该一致**。既然仍 mismatch，**证明客户端哈希的不是原始响应体，而是某种变形**（解析后重排/取子串/加料等）。服务端自己猜不出这个变形 —— 所以要 frida 抓实际喂给哈希的字节。

（注：试过 sorted-key 重序列化，不对。不要再猜，直接抓。）

## 三、已逆到的函数位置（证据，供钩子用）

响应 checksum 校验器（内部含 "missing checksum"/"checksum mismatch"/"Null data received" 三条报错，全库唯一调用点）：

| ABI | 校验器入口 | 被哈希数据指针 `[obj+X]` | 长度 `[obj+Y]` | 校验器签名 |
|---|---|---|---|---|
| armeabi-v7a | `0x50fe98` | `[r0+8]` | `[r0+28]` | `validate(r0=respobj, r1="checksum", r2=SALT, r3=hashfn)` |
| arm64-v8a | `0x61f330` | `[x0+16]` | `[x0+52]` | `validate(x0=respobj, x1="checksum", x2=SALT, x3=hashfn)` |

- 这些偏移是**库内文件偏移 = 加载基址相对偏移**（`.so` 里 vaddr==fileoff）。
- 哈希函数本身：`SHA1(data[0:len] ‖ salt)`，salt 用 `strlen` 取长度。
- 库名：`libAPPmageandminions.so`（无壳干净版，可直接 attach，无 pairip 反调试）。

## 四、要做的事：frida 抓"客户端实际哈希的数据"

### 1. 环境
- **rooted 雷电**（当年那套 frida 环境），装**主线产出的签名 apk**：
  `Eternium_1.50.31_privsrv_universal_signed.apk`（host 已改 gamemm，手动拷过去）。
- apk 已把 API 域名 native 改成 `gamemm.scddcx.com`，走正常 DNS 即连私服（`gamemm.scddcx.com → 103.146.124.205`）。确认雷电能解析到私服（`ping gamemm.scddcx.com` 或浏览器开 `https://gamemm.scddcx.com/healthz` 回 `ok`）。
- 私服已在线。

### 2. frida 脚本 `hook_checksum.js`
```js
var base = Module.findBaseAddress("libAPPmageandminions.so");
console.log("base=" + base + " arch=" + Process.arch);
var arm64   = (Process.arch === 'arm64');
var off     = arm64 ? 0x61f330 : 0x50fe98;  // 校验器入口
var dataOff = arm64 ? 16 : 8;               // [obj+?] 被哈希数据指针
var lenOff  = arm64 ? 52 : 28;              // [obj+?] 长度
Interceptor.attach(base.add(off), {
  onEnter: function (args) {
    try {
      var obj  = args[0];
      var dptr = obj.add(dataOff).readPointer();
      var dlen = obj.add(lenOff).readS32();
      console.log("\n==== 客户端实际哈希的数据 (len=" + dlen + ") ====");
      // 先按 utf8 打印；再附带 hex（防不可见字符）
      try { console.log(dptr.readUtf8String(dlen)); } catch (e) { console.log("(utf8 fail)"); }
      console.log("---- HEX ----");
      console.log(hexdump(dptr, { length: Math.min(dlen, 4096), ansi: false }));
      try { console.log("---- SALT: " + args[2].readUtf8String()); } catch (e) {}
      console.log("==== END ====\n");
    } catch (e) { console.log("hook err: " + e); }
  }
});
```

### 3. 运行
```
# 先起 frida-server（当年那套，注意 32/64 位要和雷电一致）
# attach（游戏已在前台）：
frida -U -n com.makingfun.mageandminions -l hook_checksum.js
# 或 spawn（从头拦，更稳）：
frida -U -f com.makingfun.mageandminions -l hook_checksum.js
```
然后在游戏里**登录到触发 startup**（会弹 checksum 报错），让脚本至少打印出 **getTimeUTC 和 startup 两次** `==== 客户端实际哈希的数据 ====` 块。

### 4. 回传什么（关键）
把 console 里**每个 `==== 客户端实际哈希的数据 ====` 到 `==== END ====` 的完整块**原样贴回主线，尤其要：
- `len=` 的值；
- utf8 文本（那段 JSON 到底长什么样 —— 字段顺序？有没有去掉某字段？有没有多包一层？带不带空格？）；
- HEX（确认首尾有无不可见字符）；
- `SALT:` 行（确认盐就是 `QGgdcO)A(m13%gU.cV~D`）。

主线拿到后，会把私服的响应改成与之**逐字节一致**的形态再算 SHA1，从而让 `checksum` 响应头对上。

## 五、排错
- **attach 不上 / base 为 null**：游戏还没加载 so，用 spawn 方式（`-f`），或等进主菜单再 attach。
- **ABI 不符**：脚本已按 `Process.arch` 自动选偏移。若雷电是 32 位 → 用 v7a 偏移（`0x50fe98`）；64 位 → arm64（`0x61f330`）。打印的 `arch=` 先确认。
- **frida 版本**：当年用的是 frida 17 + 隐身版思路；本 so 无壳无 pairip 反调试，普通 frida 即可，不需要隐身版。
- **偏移对不上**（打印的数据不像 JSON）：说明该雷电加载的 so 版本/ABI 与主线分析的 v7a/arm64 不一致，把 `arch=`、`base=`、以及 `libAPPmageandminions.so` 的大小/md5 回传，主线重新定位偏移。

## 六、参考
- 私服：`103.146.124.205`（整机 Eternium 独占，443，Docker 容器 `eternium`，LE 证书，TLS1.0）。健康检查 `https://gamemm.scddcx.com/healthz`。
- 私服代码：`neweternium/server/server.py`（FastAPI；`/api/json/v3` 主接口、`/fun/api/json/v2` 状态接口、mfp 账户接口；响应 checksum 中间件 `_add_checksum`）。
- 请求/响应 checksum 算法与盐见上文第一节。
- 协议信封：`mfmessage`/`mfheader`，详见 `neweternium/protocol/CAPTURE_RESULTS.md`。
