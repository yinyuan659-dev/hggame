#!/usr/bin/env python3
"""Eternium 私服骨架 (FastAPI).

主 API: POST /api/json/v3  —— mfmessage/mfheader 信封。
body 两种编码：
  - application/x-www-form-urlencoded : `json=<urlencoded JSON>`
  - application/zlib                  : zlib 压缩的 JSON bytes
  - (兜底) 直接 JSON

方法: getTimeUTC / startup / updateProfile / popMessages / getSystemStatus / getGameEvents
存档: 按 UUID 存 sqlite (profiles 表)。首次返回 seed_profile.json。
checksum: 响应头=MD5(排序后的响应JSON+salt);请求头=SHA1(J+salt),见 REQCHK(ETERNIUM_CHECK_MODE=log|enforce)。
"""
import os, json, time, zlib, sqlite3, secrets, urllib.parse, logging, base64, hashlib

from fastapi import FastAPI, Request, Response
from fastapi.responses import JSONResponse, PlainTextResponse

HERE = os.path.dirname(os.path.abspath(__file__))
DB = os.path.join(HERE, "eternium.db")
SEED = os.path.join(HERE, "seed_profile.json")
LOG = os.path.join(HERE, "requests.log")

log = logging.getLogger("eternium")
log.setLevel(logging.INFO)
log.propagate = False
_fh = logging.FileHandler(LOG, encoding="utf-8")
_fh.setFormatter(logging.Formatter("%(asctime)s %(message)s"))
log.addHandler(_fh)

RAW = os.path.join(HERE, "raw.log")


def raw_log(line):
    with open(RAW, "a", encoding="utf-8") as f:
        f.write(line + "\n")

# ---------- 反作弊:请求 checksum 校验 + 数值合理性 ----------
# 模式:log = 只记录不拦截(默认);enforce = 校验不过直接拒收
CHECK_MODE = os.environ.get("ETERNIUM_CHECK_MODE", "log")


def _req_checksum_candidates(ct, raw):
    """请求 checksum = SHA1(J + salt),已用真实请求验证(2026-12-17 REQCHK 日志):
    - application/zlib(updateProfile 等):J = 压缩后的原始字节
    - x-www-form-urlencoded:J = url 解码后的 json 字段值"""
    ct = (ct or "").lower()
    try:
        if "zlib" in ct:
            return [("zlib原始字节", raw)]
        if "x-www-form-urlencoded" in ct:
            js = urllib.parse.parse_qs(raw.decode("utf-8", "replace")).get("json", [None])[0]
            return [("urlencoded-json值", js.encode("utf-8"))] if js is not None else []
        return [("原始body", raw)]
    except Exception as e:
        log.warning("REQCHK candidates failed ct=%s err=%s", ct, e)
        return []


def verify_req_checksum(ct, raw, given):
    if not given:
        return False, "缺少checksum头"
    g = given.strip().lower()
    for name, b in _req_checksum_candidates(ct, raw):
        if hashlib.sha1(b + CHECKSUM_SALT).hexdigest() == g:
            return True, name
    return False, "不匹配"


def _stats(p):
    r = (p or {}).get("resources", {}) or {}
    gold = ((r.get("goldWallets", {}) or {}).get("main", {}) or {}).get("balance") or 0
    heroes = ((p or {}).get("heroes", {}) or {}).values()
    lv = max([h.get("level") or 0 for h in heroes] or [0])
    xp = sum([h.get("xp") or 0 for h in heroes])
    return {"gems": r.get("gems") or 0, "gold": gold, "maxLevel": lv, "xp": xp,
            "heroes": len((p or {}).get("heroes", {}) or {})}


SANITY_MODE = os.environ.get("ETERNIUM_SANITY_MODE", "log")  # log | enforce(enforce=违规存档不入库,保留上一份)
MAX_HERO_LEVEL = 70  # gameParams.storyLevels 最高 70


def _ledger_violations(p):
    """账本:余额 = 收入 - 支出。2026-12-17 在服务器 5 份真实存档(含有消费记录的)上验证全部成立。"""
    v = []
    r = (p or {}).get("resources", {}) or {}
    u = (p or {}).get("userdata", {}) or {}
    gems, gr, gs = r.get("gems"), u.get("totalGemsReceived"), u.get("totalGemsSpent")
    if None not in (gems, gr, gs) and gems != gr - gs:
        v.append("宝石账不平 余额%s!=收入%s-支出%s" % (gems, gr, gs))
    for name, w in (r.get("goldWallets") or {}).items():
        b, rc, sp = (w or {}).get("balance"), (w or {}).get("received"), (w or {}).get("spent")
        if None not in (b, rc, sp) and b != rc - sp:
            v.append("金币[%s]账不平 余额%s!=收入%s-支出%s" % (name, b, rc, sp))
    return v


def _flag_violations(p):
    """客户端自己写入的作弊标记(正常存档里都是 0/False/None)。"""
    u = (p or {}).get("userdata", {}) or {}
    v = []
    if u.get("memModDetected"):
        v.append("memModDetected=%s" % u.get("memModDetected"))
    if u.get("usedCheats"):
        v.append("usedCheats")
    if u.get("tooManyGemsDetected"):
        v.append("tooManyGemsDetected")
    if u.get("cheatFlags"):
        v.append("cheatFlags=%s" % u.get("cheatFlags"))
    return v


def _monotonic_violations(old, new):
    """只增不减的计数;英雄可能被删除,所以只比较两边都存在的英雄。"""
    v = []
    ou, nu = (old.get("userdata") or {}), (new.get("userdata") or {})
    for k in ("uploadCounter", "totalGemsReceived", "totalGemsSpent"):
        a, b = ou.get(k), nu.get(k)
        if isinstance(a, (int, float)) and isinstance(b, (int, float)) and b < a:
            v.append("%s回退 %s->%s" % (k, a, b))
    ow = ((old.get("resources") or {}).get("goldWallets") or {})
    nw = ((new.get("resources") or {}).get("goldWallets") or {})
    for name in set(ow) & set(nw):
        for k in ("received", "spent"):
            a, b = (ow[name] or {}).get(k), (nw[name] or {}).get(k)
            if isinstance(a, (int, float)) and isinstance(b, (int, float)) and b < a:
                v.append("金币[%s].%s回退 %s->%s" % (name, k, a, b))
    # 英雄 xp 是"当前等级内的进度",升级会清零(2026-12-17 实测:2级xp451 -> 3级xp235),
    # 所以按 (等级, xp) 一起比较:等级降了,或同级 xp 变少,才算回退
    oh, nh = (old.get("heroes") or {}), (new.get("heroes") or {})
    for hid in set(oh) & set(nh):
        a = ((oh[hid] or {}).get("level") or 0, (oh[hid] or {}).get("xp") or 0)
        b = ((nh[hid] or {}).get("level") or 0, (nh[hid] or {}).get("xp") or 0)
        if b < a:
            v.append("英雄%s 进度回退 L%s/xp%s->L%s/xp%s" % ((nh[hid] or {}).get("name"), a[0], a[1], b[0], b[1]))
    return v


def sanity_check(uuid, new_profile):
    """返回违规列表(空=正常),并记录本次存档相对上一份的变化量。"""
    c = db()
    row = c.execute("SELECT profile, updated_at FROM profiles WHERE uuid=?", (uuid,)).fetchone()
    c.close()
    v = _ledger_violations(new_profile) + _flag_violations(new_profile)
    for h in ((new_profile or {}).get("heroes") or {}).values():
        if (h or {}).get("level") and h["level"] > MAX_HERO_LEVEL:
            v.append("英雄%s等级%s>%s" % (h.get("name"), h["level"], MAX_HERO_LEVEL))
    n = _stats(new_profile)
    if not row:
        log.info("SANITY uuid=%s 首次存档 %s 违规=%s", uuid, n, v)
        return v
    old = json.loads(row[0])
    v += _monotonic_violations(old, new_profile)
    o = _stats(old)
    dt = int(time.time()) - (row[1] or 0)
    d = {k: n[k] - o[k] for k in n}
    log.info("SANITY uuid=%s dt=%ss 变化=%s 新值=%s 违规=%s", uuid, dt, d, n, v)
    return v


app = FastAPI()

# ---------- admin 后台(admin.py 缺失或出错时不影响游戏服务) ----------
try:
    from admin import router as admin_router, LAST_SEEN as ADMIN_LAST_SEEN
    app.include_router(admin_router)
except Exception as _e:
    admin_router, ADMIN_LAST_SEEN = None, None
    log.warning("admin 后台未加载: %s", _e)


# ---------- storage ----------
def db():
    c = sqlite3.connect(DB)
    c.execute("CREATE TABLE IF NOT EXISTS profiles(uuid TEXT PRIMARY KEY, profile TEXT, updated_at INTEGER)")
    return c


def load_seed():
    return json.load(open(SEED, encoding="utf-8"))


def get_profile(uuid):
    c = db()
    row = c.execute("SELECT profile FROM profiles WHERE uuid=?", (uuid,)).fetchone()
    c.close()
    if row:
        return json.loads(row[0])
    return None


def save_profile(uuid, profile):
    c = db()
    c.execute("INSERT INTO profiles(uuid, profile, updated_at) VALUES(?,?,?) "
              "ON CONFLICT(uuid) DO UPDATE SET profile=excluded.profile, updated_at=excluded.updated_at",
              (uuid, json.dumps(profile, ensure_ascii=False), int(time.time())))
    c.commit(); c.close()


# ---------- envelope helpers ----------
def envelope(body, et=0):
    return {"_t": "mfmessage", "header": {"_t": "mfheader", "et": et}, "body": body}


def oid():
    return secrets.token_hex(12)  # 24 hex chars like Mongo ObjectId


def parse_body(content_type: str, raw: bytes):
    ct = (content_type or "").lower()
    try:
        if "zlib" in ct:
            return json.loads(zlib.decompress(raw).decode("utf-8"))
        if "x-www-form-urlencoded" in ct:
            form = urllib.parse.parse_qs(raw.decode("utf-8", "replace"))
            js = form.get("json", [None])[0]
            if js is not None:
                return json.loads(js)
            # some clients send raw json in urlencoded body
            return json.loads(raw.decode("utf-8", "replace"))
        # fallback: try json, then zlib, then urlencoded
        try:
            return json.loads(raw.decode("utf-8"))
        except Exception:
            pass
        try:
            return json.loads(zlib.decompress(raw).decode("utf-8"))
        except Exception:
            pass
        form = urllib.parse.parse_qs(raw.decode("utf-8", "replace"))
        return json.loads(form.get("json", ["{}"])[0])
    except Exception as e:
        log.warning("parse_body failed ct=%s err=%s head=%r", ct, e, raw[:80])
        return None


# ---------- method handlers ----------
def h_getTimeUTC(data, uuid):
    return envelope({"time": int(time.time() * 1000)})


def h_startup(data, uuid):
    profile = get_profile(uuid)
    if profile is None:
        # 新账户:无云存档 -> 返回空 startupRes(小响应),客户端用本地角色,随后 updateProfile 上传
        log.info("startup: new player %s -> no remote profile (use local)", uuid)
        return envelope({"_t": "startupRes"})
    log.info("startup: returning stored profile %s", uuid)
    return envelope({"_t": "startupRes", "profile": profile})


def h_updateProfile(data, uuid):
    profile = (data or {}).get("profile")
    if profile is not None:
        bad = sanity_check(uuid, profile)
        if bad and SANITY_MODE == "enforce":
            # 不入库:服务器保留上一份正常存档,下次登录下发的就是它
            log.warning("updateProfile: REJECTED %s 违规=%s", uuid, bad)
        else:
            save_profile(uuid, profile)
            log.info("updateProfile: saved %s", uuid)
    return envelope({"_t": "updateProfileRes", "id": {"$oid": oid()}})


def h_popMessages(data, uuid):
    msgs = []
    try:
        from admin import pop_messages
        msgs = pop_messages(uuid)
        if msgs:
            log.info("popMessages: 下发 %d 条给 %s: %s", len(msgs), uuid, [m.get("_id") for m in msgs])
    except Exception as e:
        log.warning("popMessages 队列读取失败: %s", e)
    return envelope({"_t": "popMessagesRes", "messages": msgs})


def h_getSystemStatus(data, uuid):
    # 官方抓到的是 404,客户端能容忍;这里回一个空的有效信封
    return envelope({"_t": "getSystemStatusRes"})


def h_getGameEvents(data, uuid):
    return envelope({"_t": "events", "events": [], "token": uuid})


HANDLERS = {
    "getTimeUTC": h_getTimeUTC,
    "startup": h_startup,
    "updateProfile": h_updateProfile,
    "popMessages": h_popMessages,
    "getSystemStatus": h_getSystemStatus,
    "getGameEvents": h_getGameEvents,
}


@app.post("/api/json/v3")
@app.post("/fun/api/json/v3")
async def api(request: Request):
    raw = await request.body()
    ct = request.headers.get("content-type", "")
    msg = parse_body(ct, raw)
    # raw debug: content-type + size + head + parsed method
    _m = (msg.get("body", {}) or {}).get("_t") if isinstance(msg, dict) else None
    raw_log("POST ct=%r len=%d parsed_method=%r head=%r" % (ct, len(raw), _m, raw[:120]))
    raw_log("  REQ checksum=%r body=%r" % (request.headers.get("checksum"), raw[:2000]))
    if not msg:
        raw_log("  !! parse FAILED, returning errorRes")
        return JSONResponse(envelope({"_t": "errorRes"}))
    body = msg.get("body", {}) if isinstance(msg, dict) else {}
    method = body.get("_t", "?")
    data = body.get("data")
    uuid = None
    if isinstance(data, dict):
        uuid = data.get("UUID")
    uuid = uuid or request.headers.get("userIdentifier") or "MMID-UNKNOWN"

    if ADMIN_LAST_SEEN is not None and uuid and uuid != "MMID-UNKNOWN":
        ADMIN_LAST_SEEN[uuid] = time.time()
    ok, how = verify_req_checksum(ct, raw, request.headers.get("checksum"))
    log.info("REQCHK method=%s ok=%s via=%s mode=%s uuid=%s", method, ok, how, CHECK_MODE, uuid)
    if not ok and CHECK_MODE == "enforce":
        return JSONResponse(envelope({"_t": "errorRes"}), status_code=403)

    handler = HANDLERS.get(method)
    if handler:
        resp = handler(data, uuid)
    else:
        log.info("UNHANDLED method=%s uuid=%s data_keys=%s", method, uuid,
                 list(data.keys()) if isinstance(data, dict) else data)
        resp = envelope({"_t": method + "Res"})
    log.info("method=%s uuid=%s", method, uuid)
    return JSONResponse(resp)


# analytics sink (fire-and-forget, 204)
@app.post("/api/ddna/forward")
async def ddna(request: Request):
    return Response(status_code=204)


# ---------- Making Fun Platform (mfp) accounts ----------
def mfp_db():
    c = sqlite3.connect(DB)
    c.execute("CREATE TABLE IF NOT EXISTS accounts(email TEXT PRIMARY KEY, player_id TEXT, "
              "username TEXT, password TEXT, token TEXT, verified INTEGER, mmid TEXT)")
    try:
        c.execute("ALTER TABLE accounts ADD COLUMN mmid TEXT")
    except Exception:
        pass
    return c


def gen_mmid():
    h = secrets.token_hex(28).upper()  # 56 hex chars
    return "MMID-%s-%s-%s-%s" % (h[0:8], h[8:16], h[16:24], h[24:56])


def get_account(email):
    c = mfp_db()
    row = c.execute("SELECT email,player_id,username,password,token,verified,mmid FROM accounts WHERE email=?", (email,)).fetchone()
    c.close()
    if not row:
        return None
    return dict(email=row[0], player_id=row[1], username=row[2], password=row[3],
                token=row[4], verified=row[5], mmid=row[6])


def put_account(a):
    c = mfp_db()
    c.execute("INSERT INTO accounts(email,player_id,username,password,token,verified,mmid) VALUES(?,?,?,?,?,?,?) "
              "ON CONFLICT(email) DO UPDATE SET player_id=excluded.player_id, username=excluded.username, "
              "password=excluded.password, token=excluded.token, verified=excluded.verified, mmid=excluded.mmid",
              (a["email"], a["player_id"], a["username"], a["password"], a["token"], a["verified"], a.get("mmid")))
    c.commit(); c.close()


def _b64url(b):
    return base64.urlsafe_b64encode(b).rstrip(b"=").decode()


def make_jwt(player_id, username, mmid, legacy=""):
    # legacy = MMID of a PRE-EXISTING game to migrate. For a fresh private-server
    # account there is no prior game, so legacy is empty -> client uploads the
    # current local character to bind it to the account.
    header = {"alg": "RS512"}
    payload = {"iss": "makingfun.com", "aud": "56e9b3fae4b09957c0e0f9a6",
               "jti": secrets.token_urlsafe(16), "iat": int(time.time()),
               "sub": player_id, "username": username, "legacy": legacy}
    h = _b64url(json.dumps(header, separators=(",", ":")).encode())
    p = _b64url(json.dumps(payload, separators=(",", ":")).encode())
    sig = _b64url(secrets.token_bytes(256))   # client decodes, does not verify RS512
    return "%s.%s.%s" % (h, p, sig)


def player_obj(a):
    return {
        "id": a["player_id"],
        "username": a["username"],
        "authTokens": [{"email": a["email"], "provider": "email",
                        "verified": bool(a["verified"])}],
    }


@app.post("/api/players")
async def mfp_create_player(request: Request):
    raw = await request.body()
    raw_log("MFP POST /api/players body=%r xapikey=%r" % (raw[:400], request.headers.get("x-api-key")))
    try:
        body = json.loads(raw)
    except Exception:
        body = {}
    toks = body.get("authTokens") or [{}]
    email = toks[0].get("email", "")
    password = toks[0].get("password", "")
    username = body.get("username", "")
    a = get_account(email)
    if not a:
        # mmid empty = no game linked yet (set when client links its local game)
        a = dict(email=email, player_id=oid(), username=username,
                 password=password, token="", verified=0, mmid="")
    else:
        a["username"] = username or a["username"]
        a["password"] = password or a["password"]
    put_account(a)
    log.info("mfp create player email=%s id=%s", email, a["player_id"])
    # real mfp returns 201 with EMPTY body
    return Response(status_code=201)


@app.get("/api/players/emailProfiles/{email}/verificationCode/{code}")
async def mfp_verify(email: str, code: str):
    raw_log("MFP GET verify email=%s code=%s" % (email, code))
    a = get_account(email)
    if not a:
        # auto-create if we somehow missed the POST
        a = dict(email=email, player_id=oid(), username=email.split("@")[0],
                 password="", token="", verified=0, mmid="")
    a["verified"] = 1          # accept ANY code (private server)
    put_account(a)
    # real mfp returns 204 No Content on successful verification
    return Response(status_code=204)


@app.post("/api/authenticationTokens")
async def mfp_auth(request: Request):
    raw = await request.body()
    raw_log("MFP POST /api/authenticationTokens body=%r" % raw[:300])
    try:
        body = json.loads(raw)
    except Exception:
        body = {}
    email = body.get("email", "")
    a = get_account(email)
    if not a:
        a = dict(email=email, player_id=oid(),
                 username=(email.split("@")[0] if email else "player"),
                 password=body.get("password", ""), token="", verified=1, mmid="")
    a["verified"] = 1
    # legacy = the linked local game MMID (empty on first login -> client links its
    # local game; non-empty on relogin -> client loads that game from our server)
    legacy = a.get("mmid") or ""
    jwt = make_jwt(a["player_id"], a["username"], a["mmid"], legacy=legacy)
    a["token"] = jwt
    put_account(a)
    log.info("mfp auth email=%s legacy=%r", email, legacy)
    return JSONResponse({"token": jwt}, status_code=200)


@app.post("/api/players/{player_id}/authTokens")
async def mfp_link_token(player_id: str, request: Request):
    raw = await request.body()
    raw_log("MFP link player=%s body=%r" % (player_id, raw[:300]))
    try:
        body = json.loads(raw)
    except Exception:
        body = {}
    if body.get("provider") == "legacy" and body.get("token"):
        c = mfp_db()
        c.execute("UPDATE accounts SET mmid=? WHERE player_id=?", (body["token"], player_id))
        c.commit(); c.close()
        log.info("mfp LINK legacy player=%s mmid=%s", player_id, body["token"])
    return JSONResponse({}, status_code=200)


# catch-all for other mfp endpoints (players/{id}/authTokens linking, etc.)
@app.api_route("/api/{path:path}", methods=["GET", "POST", "PUT", "DELETE", "PATCH"])
async def mfp_other(path: str, request: Request):
    raw = await request.body()
    raw_log("MFP %s /api/%s body=%r" % (request.method, path, raw[:400]))
    return JSONResponse({}, status_code=200)


# PvP / leaderboards — 先回最小/空,按需补
@app.get("/api/pvp/seasons/current")
async def pvp_current():
    return JSONResponse({"id": "s1", "leaderboardId": "lb1"})


@app.get("/healthz")
async def healthz():
    return PlainTextResponse("ok")


# NOTE: keep this catch-all LAST — it swallows every unmatched GET.
@app.get("/{path:path}")
async def catch_all_get(path: str):
    log.info("GET /%s (unhandled)", path)
    return PlainTextResponse("", status_code=404)


@app.post("/fun/api/json/v2")
async def api_status(request: Request):
    raw = await request.body()
    msg = parse_body(request.headers.get("content-type", ""), raw)
    body = msg.get("body", {}) if isinstance(msg, dict) else {}
    method = body.get("_t", "?")
    raw_log("STATUS v2 method=%r len=%d" % (method, len(raw)))
    if method == "getSystemStatus":
        return JSONResponse({
            "_t": "mfmessage",
            "header": {"_t": "mfheader", "et": int(time.time() * 1000)},
            "body": {
                "_t": "systemStatusRes",
                "status": {"code": 0},
                "config": {
                    "server_type": "prod",
                    "server_URL": "https://gamemm.scddcx.com/api/json/v3",
                    "CDN_URL": "http://eternium.cachefly.net/eternium/prod",
                },
            },
        })
    h = HANDLERS.get(method)
    uuid = request.headers.get("userIdentifier") or "MMID-UNKNOWN"
    return JSONResponse(h(body.get("data"), uuid) if h else envelope({"_t": method + "Res"}))


# ===== response checksum (客户端校验;盐待定,先用空) =====
from starlette.responses import Response as _Resp
CHECKSUM_SALT = b"QGgdcO)A(m13%gU.cV~D"

@app.middleware("http")
async def _add_checksum(request: Request, call_next):
    resp = await call_next(request)
    try:
        body = b""
        async for chunk in resp.body_iterator:
            body += chunk if isinstance(chunk, (bytes, bytearray)) else str(chunk).encode()
    except Exception:
        return resp
    ct = resp.headers.get("content-type", "")
    if "json" in ct and body:
        try:
            body = json.dumps(json.loads(body), sort_keys=True, separators=(",", ":"), ensure_ascii=False).encode()
        except Exception:
            pass
    new = _Resp(content=body, status_code=resp.status_code)
    new.raw_headers = _rebuild_headers(resp.raw_headers, body)
    return new


def _rebuild_headers(raw_headers, body):
    """保留原响应的全部头(含多个同名 set-cookie;用 dict 复制会只剩一个),
    重算 content-length,并加响应校验头 checksum = MD5(body + salt)(libAPP 0x61f330/0x9e15f0)。"""
    out = [(k, v) for (k, v) in raw_headers if k.lower() not in (b"content-length", b"checksum")]
    out.append((b"content-length", str(len(body)).encode("latin-1")))
    out.append((b"checksum", hashlib.md5(body + CHECKSUM_SALT).hexdigest().encode("latin-1")))
    return out
