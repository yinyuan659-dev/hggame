# 08 · checksum 定论 + 存档同步验证 + 反作弊 + GM 后台(成果与踩坑)

> 承接 07。**07 里"响应 checksum = SHA1"的假设是错的,以本文为准。**
> 本阶段在 macOS(Apple Silicon)+ 原生 arm64 模拟器上完成,所有结论都有反汇编或实测证据,下面逐条注明。

---

## 一、一句话现状

- 私服与客户端的 checksum **双向对齐**,frida 实测所有响应 `[PASS]`;
- 存档**按账号**上传、入库、清空本机数据后用账号登录**完整取回**(实测);
- 请求 checksum 校验 + 存档合理性检查已上线(**默认只记日志,未拦截**);
- GM 发放两种方式都打通:**在线邮件(popMessages,实测到账且账本自洽)**、离线直改存档;
- Vue3 后台已上线:`https://gamemm.scddcx.com/admin`。

---

## 二、checksum 定论

| 方向 | 算法 | 被哈希的内容 | 证据 |
|---|---|---|---|
| 请求(客户端→服务器,`checksum` 请求头) | **SHA1**(J + salt) | urlencoded 请求:J = url 解码后的 `json=` 值;**zlib 请求(updateProfile 等):J = 压缩后的原始字节** | 服务器 REQCHK 日志,所有真实请求 `ok=True`(via 字段记录命中方式) |
| 响应(服务器→客户端,`checksum` 响应头) | **MD5**(J + salt) | J = 响应 JSON 按**键排序 + 紧凑分隔符 + 原样 UTF-8**(`sort_keys=True, separators=(",",":"), ensure_ascii=False`) | 反汇编(见下)+ frida 全部 `[PASS]` |

salt 两边相同:`QGgdcO)A(m13%gU.cV~D`(20 字节)。比较用 `strcasecmp`,大小写不敏感。

**响应校验的反汇编证据链(arm64 `libAPPmageandminions.so`,原版签名包里取出,不是改过的那份):**
1. 调用点 `0x626068`:`validate(x0=响应对象, x1="checksum", x2=[conn+80](salt), x3=[GOT 0xfab9b0](哈希函数))`;
2. 校验器 `0x61f330`:data=`[obj+16]`、len=`[obj+52]`;`computed = x3(data,len,salt,strlen(salt))`;取响应头;`strcasecmp` 不等 → `"checksum mismatch"`;**返回 1 = 通过**;
3. 哈希函数 `0x9e15f0`(GOT 重定位到这里):`Init → Update(data) → Update(salt) → Final → 十六进制(表 0xcb9428 = "0123456789abcdef")`,**摘要只读 16 字节**;
4. Init `0xb90528`:只设 4 个常量 `67452301 efcdab89 98badcfe 10325476`,**没有 SHA1 的第 5 个 c3d2e1f0 → MD5**;
5. salt:`0x620bdc` 把 `0xc8f620` 处 20 字节字面量拷进 `[conn+80]`。

**客户端是对"重新序列化后的规范 JSON"算哈希,不是对收到的原始字节。** 所以服务器响应必须按上面的规范格式输出,并对**同一份字节**算 MD5。服务器中间件 `_add_checksum` 就是这么做的。

frida 钩子:`neweternium/scripts/hook_checksum.js`,每次校验打印 `[PASS len=.. salt=..]` 或 `[FAIL ...]`,失败时打出完整数据。

---

## 三、存档同步(实测)

**两个 ID 别搞混(我第一次就认反了,幸好迁移脚本先做了核对):**
- `MMID-6378DF76…` 是**账号 ID**,在服务器 `accounts` 表里对应 2802469196@qq.com;
- `MMID-7F2D72B4…`、`MMID-59CD0CA5…` 是**本机 ID**,每次 `pm clear` 都会换。

登录流程(`requests.log` 实测):
```
startup  uuid=本机ID   → new player(返回空)       ← 还没登录账号
         ↓ 登录账号
startup  uuid=账号ID   → returning stored profile
updateProfile → 存在账号ID下
```
**验证:** `adb shell pm clear` 清空本机数据,再登录,存档完整取回(xp 251→451、金币、宝石、uploadCounter 都对),没有被新角色覆盖。

**存档"正本"在客户端:** `startup` 下载一次,之后客户端定时把**整份存档** `updateProfile` 上来,服务器原样保存,不做合并。因此**玩家在线时直接改数据库会被下一次上传覆盖**(GM 离线发放要求玩家先下线,原因就在这里)。

`MMID-B6D2C0EC`(3 个角色)和两份种子 Elek 是早期按设备 ID 存的旧数据,不属于任何账号,可以忽略。

---

## 四、反作弊(默认只记日志)

开关(重建容器时用 `-e` 传入):
- `ETERNIUM_CHECK_MODE=enforce`:请求 checksum 不对就返回 403;
- `ETERNIUM_SANITY_MODE=enforce`:存档违规就**不入库**,保留上一份(客户端照常收到"保存成功")。

**存档检查规则(`server.py` 的 `sanity_check`)与证据:**

| 规则 | 证据 |
|---|---|
| 账本:`宝石 = totalGemsReceived − totalGemsSpent`;每个金币钱包 `balance = received − spent` | 服务器上 5 份真实存档全部成立,包括有消费的;GM 在线发放后客户端自己记账,仍然成立 |
| 客户端作弊标记 `memModDetected / usedCheats / tooManyGemsDetected / cheatFlags` | 正常存档全部为 0/False/None |
| 只增不减:`uploadCounter`、累计收支、金币 received/spent | — |
| 英雄进度按 **(等级, xp)** 一起比较 | **xp 是"当前等级内的进度",升级清零**(实测 L2/451 → L3/235),只比 xp 会误报 |
| 等级 ≤ 70 | `gameParams.storyLevels` 最高 70 |

日志里 `SANITY ... 变化=... 违规=[...]` 会记录每次存档的涨幅,以后定"每小时最多进账多少宝石"这类限速规则就用它。**定限速时要把 GM 发放排除**(对照 `admin_audit.log`)。

**英雄的 `checksum` 字段不挡改等级:** 它只在写存档时由 `0x5a0c1c` 计算,这个函数全库只有一个调用点(`0x5a79bc`,写入路径),读存档时不校验。

**还没堵的漏洞:** `updateProfile` 里写谁的 UUID 就能覆盖谁的存档,服务器没有核对请求者是不是这个账号的主人。

---

## 五、GM 发放

### 1. 在线邮件(推荐,实测到账)
服务器只能"回答"客户端的请求,不能主动推送。客户端在线时每 ~10 秒发一次 `popMessages`,**在这个回复里塞消息**,客户端收到后自己加宝石、自己记账,然后随存档上传。

**正确格式(顶层就是 RewardGems):**
```json
{"_id":{"$oid":"<24位hex>"}, "type":"RewardGems", "amount":10000, "amount_details":"GM",
 "uid":"<玩家MMID>", "time_received":<毫秒>, "from":"GM", "subject":"GM 奖励", "message":"..."}
```
依据:客户端自己构造的两条宝石消息(`0x58e2f0` 起,Trials of Valor 奖励 / Oracle 每日宝石)键顺序都是 `type:RewardGems → amount → … → from/subject/message`;处理函数 `0x474c..` 只认 `RewardGems / RewardGlory / RewardCosmeticPoints / Mail` 四种顶层 type。

**实测:** 下发后玩家打开邮箱领取,宝石 201 → 10201,`totalGemsReceived` 和 `maxGems` 都由客户端同步更新,SANITY `违规=[]`。

**队列:** 表 `gm_messages(uuid, msg, created, popped)`,每条只下发一次(下发即标记已取),不会重复到账。

### 2. 离线直改存档
`admin.py` 的 `grant()` / 命令行 `server/gm_grant.py`:同时改 `gems + totalGemsReceived`(金币改 `balance + received`),改之前和改之后都校验账本。要求玩家**彻底退出游戏**(后台检测 90 秒内有请求就判定在线并拒绝,可勾选强制)。玩家重新登录后生效。

---

## 六、Vue3 后台

- 地址:`https://gamemm.scddcx.com/admin`(和游戏共用 443,同一个进程)
- 密码:服务器目录 `admin_password.txt` 第一行(至少 8 位;没有这个文件或密码太短,后台就不开)。**不要提交到 git,也不要贴到聊天里。**
- 后端:`server/admin.py`。`/admin/api/*` 是 JSON 接口,`/admin/*` 托管打包好的前端 `server/admin_dist/`。会话保存在进程内存里(重启后要重新登录),用 httponly + Secure + SameSite=Strict 的 cookie,Path=/admin。
- 前端:`admin-web/`(Vue3 + Vite + Element Plus + Vue Router)。左侧分级菜单:**玩家管理**(存档列表、账号列表)、**GM 运营**(宝石发放、发放记录);列表都是**服务端分页 + 搜索**。
- 发放审计:`server/admin_audit.log`。

**打包与部署:**
```bash
# Mac
cd neweternium/admin-web && npm install && npm run build      # 输出到 ../server/admin_dist/
# 上传 server/server.py、server/admin.py、整个 server/admin_dist/ 到 /root/eternium_server/
# 服务器
cd /root/eternium_server && rm -rf __pycache__ && docker restart eternium
```

接口:`POST login / logout`、`GET me`、`GET profiles?page&size&q&online`、`GET profile?uuid`、`GET profile/raw?uuid`、`GET accounts?page&size&q`、`GET resolve?who=`、`POST grant`、`POST mail`、`GET audit?page&size&q`。

---

## 七、部署与排查速查

```bash
# 容器
docker restart eternium                          # 改完代码必须重启,uvicorn 没开 reload
docker inspect -f '{{.State.StartedAt}}' eternium; stat -c %y server.py   # 启动时间要晚于文件修改时间
# 日志:应用日志在 requests.log,不在 docker logs
grep -E "REQCHK|SANITY" requests.log | grep -v popMessages | tail
grep "SANITY" requests.log | grep "违规=\[" | grep -v "违规=\[\]"      # 只看真正有违规的
grep -E "new player|returning stored|saved" requests.log | tail
# 响应 checksum 自检
curl -sk -D /tmp/h -X POST https://gamemm.scddcx.com/api/json/v3 -H 'Content-Type: application/json' --data '{"body":{"_t":"getTimeUTC"}}' -o /tmp/b
grep -i checksum /tmp/h; python3 -c "import hashlib;b=open('/tmp/b','rb').read();print(hashlib.md5(b+b'QGgdcO)A(m13%gU.cV~D').hexdigest())"
```

**本机 arm64 模拟器 + frida(Mac):**
```bash
emulator -avd eter -gpu swiftshader_indirect -no-snapshot-load -no-boot-anim     # 窗口别关
adb wait-for-device; until [ "$(adb shell getprop sys.boot_completed | tr -d '\r')" = 1 ]; do sleep 1; done
adb root; adb shell "nohup /data/local/tmp/fs >/dev/null 2>&1 &"
frida -U -f com.makingfun.mageandminions -l neweternium/scripts/hook_checksum.js
```

---

## 八、踩过的坑

1. **把请求侧的算法套到响应侧。** 请求是 SHA1,我就默认响应也是 SHA1,结果所有响应全部 FAIL。后来顺着调用点找到哈希函数,才发现响应侧用的是 MD5(摘要 16 字节、Init 只有 4 个常量)。**每个方向都要单独找证据。**
2. **文件换了,进程没换。** 服务器上的 `server.py` 早就是新版,但容器跑了 4 个小时没重启,uvicorn 没开 reload,内存里一直是旧代码。判断方法:容器启动时间晚于文件修改时间,并且日志里出现了只有新代码才会写的标记(比如 `REQCHK`)。
3. **`/tmp/build` 里的 `.so` 是改过的。** 反汇编一定要从实际安装的签名包里重新解出原版。
4. **雷电(x86_64 + libhoudini)hook 不了 arm64 的 so。** 换成 Mac 上的原生 arm64 模拟器。AVD 选择:`Eternium32` 是 armv7 镜像,启动直接 FATAL;`Small_Phone` 带 Play 商店,拿不到 root;用 `eter`。画面出现 `ColorBuffer` 报错、卡死时,加 `-gpu swiftshader_indirect` 改用软件渲染。
5. **frida 输出刷屏**会看不到提示符,其实照样可以直接输入 `exit` 回车;不行就按 Ctrl+D。
6. **账号 ID 和本机 ID 认反。** 迁移脚本先核对了账号表,对不上就什么都不改,这才没出事。**改数据的脚本一律先备份、先核对。**
7. **xp 不是累计值**,升级会清零,只增不减的规则必须按 (等级, xp) 一起比较。
8. **日志格式改过之后,旧行会被 grep 误伤。** `grep -v "违规=\[\]"` 会把旧代码写的(根本没有"违规="这个字段的)行也筛出来,应该先 `grep "违规=\["` 再排除空的。
9. **`log.info` 写的是 `requests.log`,不进 `docker logs`;** `popMessages` 每 10 秒一条,看日志时要先把它过滤掉。
10. **GM 邮件用了 `type:"Mail"` + 宝石附件**,客户端显示 unknown、领不到。`Mail` 的 attachments 是**物品**;发宝石要用**顶层** `type:"RewardGems"`。这次那封 5 万宝石的无效邮件留在了测试号邮箱里,不会到账。
11. **在线时直接改数据库会被覆盖**,原因是存档正本在客户端。要么让玩家下线,要么走 popMessages。
12. **后台登录后又被踢回去**(两个问题叠在一起):
    - 旧版 HTML 后台留下了 `Path=/` 的同名 cookie `eadm`,浏览器两个都发,服务器只取最后一个(旧的)→ 现在同名 cookie 逐个检查,登录/退出时顺手删掉旧的;
    - checksum 中间件用 `dict(resp.headers)` 复制响应头,**多个 `set-cookie` 被合并成一个**,真正的会话 cookie 丢了 → 改成直接复制 `raw_headers`。**这个中间件经过所有游戏响应,改动后必须用 curl 复核游戏的 checksum。**
13. **密码泄露:** 有一次把命令里的占位文字原样写成了后台密码,也有密码被贴到聊天里。密码只在服务器上设置。

---

## 九、下一步(未做)

- 用另一个号把 SANITY 跑一段时间,确认没有误报后,再打开 `ETERNIUM_CHECK_MODE` / `ETERNIUM_SANITY_MODE` 拦截;
- 宝石/金币涨速上限(排除 GM 发放);
- **UUID 归属校验**:`updateProfile` 必须核对请求者就是这个账号的主人;
- 在线发放补上 `RewardGlory`、`RewardCosmeticPoints`;
- 排行榜接口 `/api/leaderboards/` 还没实现(客户端里有这个地址,域名已经替换成私服);
- 商店内购(Google Play)在私服上不可用,本阶段**不处理**。
