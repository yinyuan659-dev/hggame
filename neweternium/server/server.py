#!/usr/bin/env python3
"""Eternium 私服骨架 (FastAPI).

主 API: POST /api/json/v3  —— mfmessage/mfheader 信封。
body 两种编码：
  - application/x-www-form-urlencoded : `json=<urlencoded JSON>`
  - application/zlib                  : zlib 压缩的 JSON bytes
  - (兜底) 直接 JSON

方法: getTimeUTC / startup / updateProfile / popMessages / getSystemStatus / getGameEvents
存档: 按 UUID 存 sqlite (profiles 表)。首次返回 seed_profile.json。
checksum 头: 忽略(放宽校验)。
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

app = FastAPI()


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
        save_profile(uuid, profile)
        log.info("updateProfile: saved %s", uuid)
    return envelope({"_t": "updateProfileRes", "id": {"$oid": oid()}})


def h_popMessages(data, uuid):
    return envelope({"_t": "popMessagesRes", "messages": []})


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
    h = dict(resp.headers)
    h.pop("content-length", None)
    h["checksum"] = hashlib.sha1(body + CHECKSUM_SALT).hexdigest()
    return _Resp(content=body, status_code=resp.status_code, headers=h, media_type=resp.media_type)
