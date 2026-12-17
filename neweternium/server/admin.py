"""Eternium 私服 admin 后台(挂在 /admin)。
- 登录密码:同目录 admin_password.txt 的第一行,或环境变量 ETERNIUM_ADMIN_PASSWORD;都没有则后台关闭。
- 功能:账号列表、存档列表/详情、发放宝石/金币(保持账本自洽)。
- 安全:玩家最近 90 秒内有请求(在线)则拒绝发放,避免客户端上传覆盖。
"""
import os, json, time, sqlite3, secrets, hmac

HERE = os.path.dirname(os.path.abspath(__file__))
DB = os.path.join(HERE, "eternium.db")
PW_FILE = os.path.join(HERE, "admin_password.txt")
AUDIT = os.path.join(HERE, "admin_audit.log")
ONLINE_WINDOW = 90          # 秒
MAX_GRANT = 1000000         # 单次上限,防手滑

LAST_SEEN = {}              # uuid -> 最近请求时间,由 server.py 的 api() 更新
_SESSIONS = {}              # token -> 过期时间


# ---------------- 纯逻辑(可单测) ----------------
def admin_password():
    pw = os.environ.get("ETERNIUM_ADMIN_PASSWORD", "").strip()
    if not pw and os.path.exists(PW_FILE):
        lines = open(PW_FILE, encoding="utf-8").read().strip().splitlines()
        pw = lines[0].strip() if lines else ""
    if len(pw) < 8:            # 太短的密码视为未设置,后台不开
        return None
    return pw


def _db():
    c = sqlite3.connect(DB)
    c.execute("CREATE TABLE IF NOT EXISTS profiles(uuid TEXT PRIMARY KEY, profile TEXT, updated_at INTEGER)")
    return c


def ledger_problems(p):
    r = (p or {}).get("resources", {}) or {}
    u = (p or {}).get("userdata", {}) or {}
    out = []
    g, gr, gs = r.get("gems"), u.get("totalGemsReceived"), u.get("totalGemsSpent")
    if None not in (g, gr, gs) and g != gr - gs:
        out.append("宝石账不平 %s!=%s-%s" % (g, gr, gs))
    for name, w in (r.get("goldWallets") or {}).items():
        b, rc, sp = (w or {}).get("balance"), (w or {}).get("received"), (w or {}).get("spent")
        if None not in (b, rc, sp) and b != rc - sp:
            out.append("金币[%s]账不平 %s!=%s-%s" % (name, b, rc, sp))
    return out


def summarize(p):
    r = (p or {}).get("resources", {}) or {}
    u = (p or {}).get("userdata", {}) or {}
    heroes = [((h or {}).get("name"), (h or {}).get("class"), (h or {}).get("level"))
              for h in ((p or {}).get("heroes") or {}).values()]
    gold = (((r.get("goldWallets") or {}).get("main") or {}).get("balance"))
    return {"gems": r.get("gems"), "gold": gold, "heroes": heroes,
            "uploadCounter": u.get("uploadCounter")}


def list_accounts():
    c = _db()
    try:
        rows = c.execute("SELECT email, mmid, verified FROM accounts ORDER BY email").fetchall()
    except sqlite3.OperationalError:
        rows = []
    c.close()
    return rows


def list_profiles():
    c = _db()
    emails = {}
    try:
        for e, m in c.execute("SELECT email, mmid FROM accounts WHERE mmid<>''"):
            emails[m] = e
    except sqlite3.OperationalError:
        pass
    out = []
    for uuid, prof, t in c.execute("SELECT uuid, profile, updated_at FROM profiles ORDER BY updated_at DESC"):
        try:
            s = summarize(json.loads(prof))
        except Exception:
            s = {"gems": None, "gold": None, "heroes": [], "uploadCounter": None}
        out.append(dict(uuid=uuid, email=emails.get(uuid, ""), updated_at=t or 0, **s))
    c.close()
    return out


def get_profile(uuid):
    c = _db()
    row = c.execute("SELECT profile, updated_at FROM profiles WHERE uuid=?", (uuid,)).fetchone()
    c.close()
    return (json.loads(row[0]), row[1]) if row else (None, None)


def is_online(uuid, now=None):
    t = LAST_SEEN.get(uuid)
    return t is not None and (now or time.time()) - t < ONLINE_WINDOW


def grant(uuid, gems=0, gold=0, wallet="main", force=False, who="admin"):
    """返回 (ok, 信息)。保持账本:宝石同时加 gems 与 totalGemsReceived;金币同时加 balance 与 received。"""
    if gems < 0 or gold < 0:
        return False, "只支持加正数"
    if gems == 0 and gold == 0:
        return False, "宝石和金币都是 0"
    if gems > MAX_GRANT or gold > MAX_GRANT * 100:
        return False, "数量超过单次上限"
    if is_online(uuid) and not force:
        return False, "该玩家 %d 秒内有请求,可能在线。请让玩家退出游戏后再发放" % ONLINE_WINDOW
    c = _db()
    row = c.execute("SELECT profile FROM profiles WHERE uuid=?", (uuid,)).fetchone()
    if not row:
        c.close(); return False, "找不到存档 %s" % uuid
    p = json.loads(row[0])
    pre = ledger_problems(p)
    if pre:
        c.close(); return False, "发放前账本就不平,已拒绝:%s" % pre
    r = p.setdefault("resources", {}); u = p.setdefault("userdata", {})
    before = summarize(p)
    if gems:
        r["gems"] = (r.get("gems") or 0) + gems
        u["totalGemsReceived"] = (u.get("totalGemsReceived") or 0) + gems
        if r["gems"] > (u.get("maxGems") or 0):
            u["maxGems"] = r["gems"]
    if gold:
        w = r.setdefault("goldWallets", {}).setdefault(wallet, {"balance": 0, "received": 0, "spent": 0})
        w["balance"] = (w.get("balance") or 0) + gold
        w["received"] = (w.get("received") or 0) + gold
    post = ledger_problems(p)
    if post:
        c.close(); return False, "发放后账本不平,已放弃:%s" % post
    c.execute("UPDATE profiles SET profile=?, updated_at=? WHERE uuid=?",
              (json.dumps(p, ensure_ascii=False), int(time.time()), uuid))
    c.commit(); c.close()
    after = summarize(p)
    msg = "宝石 %s→%s,金币 %s→%s" % (before["gems"], after["gems"], before["gold"], after["gold"])
    with open(AUDIT, "a", encoding="utf-8") as f:
        f.write("%s %s GRANT uuid=%s gems=+%d gold=+%d force=%s %s\n" %
                (time.strftime("%Y-%m-%d %H:%M:%S"), who, uuid, gems, gold, force, msg))
    return True, msg


# ---------------- 消息队列(popMessages 下发,在线即时到账) ----------------
MAX_MAIL_GEMS = 100000


def _mq():
    c = _db()
    c.execute("CREATE TABLE IF NOT EXISTS gm_messages(id INTEGER PRIMARY KEY AUTOINCREMENT, uuid TEXT, msg TEXT, "
              "created INTEGER, popped INTEGER DEFAULT 0)")
    return c


def queue_gem_mail(uuid, gems, subject="GM 奖励", message="来自管理员的奖励,请领取附件。", frm="GM", who="admin"):
    """往玩家消息队列放一封带宝石附件的邮件。格式依据客户端 0x58e0e4 Mail 分支与 0x58e4b8 RewardGems 模板。"""
    if not isinstance(gems, int) or gems <= 0 or gems > MAX_MAIL_GEMS:
        return False, "宝石数量需在 1~%d 之间" % MAX_MAIL_GEMS
    c = _mq()
    if not c.execute("SELECT 1 FROM profiles WHERE uuid=?", (uuid,)).fetchone():
        c.close(); return False, "找不到存档 %s" % uuid
    # 顶层 type=RewardGems + amount,依据客户端自造的两封宝石消息(0x58e2f0 起:Trials of Valor / Oracle 每日宝石)
    # 注意:type=Mail 的 attachments 是"物品",放宝石会显示 unknown 且领不到(2026-12-17 实测)
    msg = {"_id": {"$oid": secrets.token_hex(12)}, "type": "RewardGems", "amount": gems,
           "amount_details": "GM", "uid": uuid, "time_received": int(time.time() * 1000),
           "from": frm, "subject": subject, "message": message}
    c.execute("INSERT INTO gm_messages(uuid,msg,created) VALUES(?,?,?)",
              (uuid, json.dumps(msg, ensure_ascii=False), int(time.time())))
    c.commit(); c.close()
    with open(AUDIT, "a", encoding="utf-8") as f:
        f.write("%s %s MAIL uuid=%s gems=+%d oid=%s\n" % (time.strftime("%Y-%m-%d %H:%M:%S"), who, uuid, gems, msg["_id"]["$oid"]))
    return True, "已放入消息队列:宝石 %d(玩家在线时约 10 秒内收到邮件,领取附件到账)" % gems


def pop_messages(uuid):
    """popMessages 调用:取出该玩家未下发的消息并标记已下发(每条只发一次)。"""
    c = _mq()
    rows = c.execute("SELECT id, msg FROM gm_messages WHERE uuid=? AND popped=0 ORDER BY id", (uuid,)).fetchall()
    if rows:
        c.executemany("UPDATE gm_messages SET popped=? WHERE id=?", [(int(time.time()), r[0]) for r in rows])
        c.commit()
    c.close()
    return [json.loads(r[1]) for r in rows]


def list_messages(uuid, limit=20):
    c = _mq()
    rows = c.execute("SELECT id, msg, created, popped FROM gm_messages WHERE uuid=? ORDER BY id DESC LIMIT ?",
                     (uuid, limit)).fetchall()
    c.close()
    return rows


# ---------------- 发放记录 ----------------
def read_audit(limit=200):
    if not os.path.exists(AUDIT):
        return []
    lines = open(AUDIT, encoding="utf-8").read().splitlines()[-limit:]
    out = []
    for l in reversed(lines):
        parts = l.split(" ", 4)
        if len(parts) >= 4:
            out.append({"time": parts[0] + " " + parts[1], "who": parts[2], "action": parts[3],
                        "detail": parts[4] if len(parts) > 4 else ""})
    return out


def profile_detail(uuid):
    p, t = get_profile(uuid)
    if p is None:
        return None
    u = p.get("userdata", {}) or {}
    r = p.get("resources", {}) or {}
    heroes = [{"id": hid, "name": (h or {}).get("name"), "class": (h or {}).get("class"),
               "level": (h or {}).get("level"), "xp": (h or {}).get("xp")}
              for hid, h in ((p.get("heroes") or {}).items())]
    wallets = {k: {"balance": (w or {}).get("balance"), "received": (w or {}).get("received"),
                   "spent": (w or {}).get("spent")} for k, w in (r.get("goldWallets") or {}).items()}
    msgs = []
    for mid, m, cr, pp in list_messages(uuid):
        mm = json.loads(m)
        msgs.append({"id": mid, "type": mm.get("type"), "amount": mm.get("amount"), "subject": mm.get("subject"),
                     "created": cr, "popped": pp or 0})
    return {"uuid": uuid, "updated_at": t or 0, "online": is_online(uuid), "heroes": heroes,
            "gems": r.get("gems"), "totalGemsReceived": u.get("totalGemsReceived"),
            "totalGemsSpent": u.get("totalGemsSpent"), "wallets": wallets,
            "uploadCounter": u.get("uploadCounter"), "ledger": ledger_problems(p), "messages": msgs,
            "flags": {k: u.get(k) for k in ("memModDetected", "usedCheats", "tooManyGemsDetected", "cheatFlags")}}


def paginate(rows, page=1, size=20):
    try:
        page = max(1, int(page)); size = min(200, max(1, int(size)))
    except (TypeError, ValueError):
        page, size = 1, 20
    total = len(rows)
    return {"total": total, "page": page, "size": size, "items": rows[(page - 1) * size: page * size]}


def _match(q, *fields):
    q = (q or "").strip().lower()
    return not q or any(q in str(f or "").lower() for f in fields)


def resolve_player(who):
    """邮箱或 UUID -> uuid(必须有存档)。返回 (uuid, 错误信息)"""
    who = (who or "").strip()
    if not who:
        return None, "请输入邮箱或 UUID"
    c = _db()
    uuid = who
    if not who.startswith("MMID-"):
        try:
            row = c.execute("SELECT mmid FROM accounts WHERE email=?", (who,)).fetchone()
        except sqlite3.OperationalError:
            row = None
        if not row or not row[0]:
            c.close(); return None, "找不到邮箱 %s 对应的玩家(可能还没在私服登录过)" % who
        uuid = row[0]
    ok = c.execute("SELECT 1 FROM profiles WHERE uuid=?", (uuid,)).fetchone()
    c.close()
    return (uuid, None) if ok else (None, "该玩家还没有存档:%s" % uuid)


# ---------------- Web:JSON 接口 + Vue 静态页(FastAPI 薄包装) ----------------
DIST = os.path.join(HERE, "admin_dist")      # Vue 打包产物(vite build 输出到这里)

try:
    from fastapi import APIRouter, Request
    from fastapi.responses import JSONResponse, FileResponse, PlainTextResponse
    router = APIRouter()
except ImportError:          # 本地单测时没有 fastapi
    router = None


def _cookie_values(request, name):
    """同名 cookie 可能有多个(旧版后台设过 Path=/ 的 eadm),request.cookies 只保留最后一个,这里全部取出。"""
    vals = []
    for part in (request.headers.get("cookie") or "").split(";"):
        k, _, v = part.strip().partition("=")
        if k == name and v:
            vals.append(v)
    return vals


def _authed(request):
    now = time.time()
    return any((_SESSIONS.get(t) or 0) > now for t in _cookie_values(request, "eadm"))


def _who(request):
    return "admin@%s" % (request.client.host if request.client else "?")


def _err(msg, code=400):
    return JSONResponse({"ok": False, "msg": msg}, status_code=code)


async def _json(request):
    try:
        b = await request.json()
        return b if isinstance(b, dict) else {}
    except Exception:
        return {}


if router is not None:
    def need_auth(fn):
        import functools
        @functools.wraps(fn)
        async def w(request: Request, *a, **k):
            if not admin_password():
                return _err("后台未启用:服务器目录创建 admin_password.txt(至少 8 位)", 403)
            if not _authed(request):
                return _err("未登录", 401)
            return await fn(request, *a, **k)
        return w

    @router.post("/admin/api/login")
    async def api_login(request: Request):
        pw = admin_password()
        if not pw:
            return _err("后台未启用:服务器目录创建 admin_password.txt(至少 8 位)", 403)
        b = await _json(request)
        if not hmac.compare_digest(str(b.get("password", "")), pw):
            time.sleep(1)
            return _err("密码错误", 401)
        tok = secrets.token_urlsafe(32)
        _SESSIONS[tok] = time.time() + 12 * 3600
        resp = JSONResponse({"ok": True})
        resp.delete_cookie("eadm", path="/")          # 清掉旧版后台留下的同名 cookie
        resp.set_cookie("eadm", tok, httponly=True, samesite="strict", secure=True, max_age=12 * 3600, path="/admin")
        return resp

    @router.post("/admin/api/logout")
    async def api_logout(request: Request):
        for t in _cookie_values(request, "eadm"):
            _SESSIONS.pop(t, None)
        resp = JSONResponse({"ok": True})
        resp.delete_cookie("eadm", path="/admin")
        resp.delete_cookie("eadm", path="/")
        return resp

    @router.get("/admin/api/me")
    @need_auth
    async def api_me(request: Request):
        return {"ok": True}

    @router.get("/admin/api/profiles")
    @need_auth
    async def api_profiles(request: Request, page: int = 1, size: int = 20, q: str = "", online: str = ""):
        now = time.time()
        rows = []
        for r in list_profiles():
            r["online"] = is_online(r["uuid"], now)
            if online == "1" and not r["online"]:
                continue
            if not _match(q, r["uuid"], r["email"], *[h[0] for h in r["heroes"]]):
                continue
            r["heroes"] = [{"name": n, "class": c, "level": l} for n, c, l in r["heroes"]]
            rows.append(r)
        return {"ok": True, "data": paginate(rows, page, size)}

    @router.get("/admin/api/profile")
    @need_auth
    async def api_profile(request: Request, uuid: str):
        d = profile_detail(uuid)
        return {"ok": True, "data": d} if d else _err("找不到存档", 404)

    @router.get("/admin/api/profile/raw")
    @need_auth
    async def api_profile_raw(request: Request, uuid: str):
        p, _ = get_profile(uuid)
        return {"ok": True, "data": p} if p is not None else _err("找不到存档", 404)

    @router.get("/admin/api/accounts")
    @need_auth
    async def api_accounts(request: Request, page: int = 1, size: int = 20, q: str = ""):
        rows = [{"email": e, "mmid": m, "verified": bool(v)} for e, m, v in list_accounts() if _match(q, e, m)]
        return {"ok": True, "data": paginate(rows, page, size)}

    @router.get("/admin/api/resolve")
    @need_auth
    async def api_resolve(request: Request, who: str = ""):
        uuid, err = resolve_player(who)
        if err:
            return _err(err, 404)
        return {"ok": True, "data": profile_detail(uuid)}

    @router.post("/admin/api/grant")
    @need_auth
    async def api_grant(request: Request):
        b = await _json(request)
        try:
            gems, gold = int(b.get("gems") or 0), int(b.get("gold") or 0)
        except (TypeError, ValueError):
            return _err("数量必须是整数")
        ok, info = grant(str(b.get("uuid", "")), gems, gold, force=bool(b.get("force")), who=_who(request))
        return {"ok": ok, "msg": info}

    @router.post("/admin/api/mail")
    @need_auth
    async def api_mail(request: Request):
        b = await _json(request)
        try:
            gems = int(b.get("gems") or 0)
        except (TypeError, ValueError):
            return _err("数量必须是整数")
        ok, info = queue_gem_mail(str(b.get("uuid", "")), gems,
                                  subject=str(b.get("subject") or "GM 奖励")[:60],
                                  message=str(b.get("message") or "来自管理员的奖励,请领取。")[:300],
                                  who=_who(request))
        return {"ok": ok, "msg": info}

    @router.get("/admin/api/audit")
    @need_auth
    async def api_audit(request: Request, page: int = 1, size: int = 20, q: str = ""):
        rows = [a for a in read_audit(limit=5000) if _match(q, a["who"], a["action"], a["detail"])]
        return {"ok": True, "data": paginate(rows, page, size)}

    # ---- Vue 单页应用:/admin 与 /admin/<前端路由或静态资源> ----
    def _spa(path=""):
        if not os.path.isdir(DIST):
            return PlainTextResponse("admin 前端未部署:把 admin-web 打包产物放到 server/admin_dist/", status_code=404)
        real = os.path.realpath(os.path.join(DIST, path))
        if path and real.startswith(os.path.realpath(DIST) + os.sep) and os.path.isfile(real):
            return FileResponse(real)
        return FileResponse(os.path.join(DIST, "index.html"))

    @router.get("/admin")
    async def spa_root():
        return _spa()

    @router.get("/admin/{path:path}")
    async def spa_any(path: str):
        if path.startswith("api/"):
            return _err("接口不存在", 404)
        return _spa(path)
