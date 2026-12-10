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
import os, json, time, zlib, sqlite3, secrets, urllib.parse, logging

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
        profile = load_seed()
        save_profile(uuid, profile)
        log.info("startup: new player %s -> seeded", uuid)
    else:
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
