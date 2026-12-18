"""
add_single_session.py - one active device per account ("顶号")
==============================================================
Run on the server next to server.py, AFTER add_create_order.py / add_pricing.py:

    python3 add_single_session.py          # patch server.py (backup first)
    python3 add_single_session.py --check
    docker restart eternium

How it works (uses mechanisms already in the 1.50.31 client):
  * startup      -> server issues a fresh sessionID in startupRes and records it
                    as the account's only valid session. The client stores it
                    (MFClient+0x58) and sends it as body.sessionID on every call.
  * updateProfile from an older session -> {"_t":"updateIgnored"}; the save is
                    NOT written. Client shows "NEWER PROFILE FOUND ... Please
                    restart the game" with Log Out / Exit Game.
  * popMessages  from an older session -> empty list, queue untouched (GM mail
                    is not handed to a device whose save will be refused).
  * createOrder  from an older session -> is_valid=false, order stays 'paid'
                    (not delivered) and is logged so it can be compensated.
The client's own "loggedOnAnotherDevice"/keepAlive path is dead code in this
build, so updateIgnored is how the old device finds out.

Env: SINGLE_SESSION=1 (default) enforce; 0 = only log, never block.
"""

import os, sys, shutil, time

HERE = os.path.dirname(os.path.abspath(__file__))
SERVER_PY = os.path.join(HERE, 'server.py')
MARKER = '# ── PrivSrv single session'
ANCHOR = '@app.api_route("/api/{path:path}"'
DISPATCH_OLD = '    method = body.get("_t", "?")\n    data = body.get("data")\n    uuid = None\n'
DISPATCH_NEW = ('    method = body.get("_t", "?")\n    data = body.get("data")\n'
                '    _REQ_SESSION.set(str(body.get("sessionID") or ""))  # PrivSrv single session\n'
                '    uuid = None\n')

BLOCK = r'''
# ── PrivSrv single session (one active device per account) ────────────────
import contextvars as _cv

SINGLE_SESSION = os.environ.get("SINGLE_SESSION", "1") == "1"
_REQ_SESSION = _cv.ContextVar("req_session", default="")


def _sess_db():
    c = sqlite3.connect(DB)
    c.execute("CREATE TABLE IF NOT EXISTS play_sessions("
              "uuid TEXT PRIMARY KEY, session_id TEXT, started_at INTEGER)")
    return c


def _sess_current(uuid):
    c = _sess_db()
    r = c.execute("SELECT session_id FROM play_sessions WHERE uuid=?", (uuid,)).fetchone()
    c.close()
    return r[0] if r else None


def _sess_new(uuid):
    sid = "S" + secrets.token_hex(16)
    c = _sess_db()
    c.execute("INSERT INTO play_sessions(uuid, session_id, started_at) VALUES(?,?,?) "
              "ON CONFLICT(uuid) DO UPDATE SET session_id=excluded.session_id, started_at=excluded.started_at",
              (uuid, sid, int(time.time())))
    c.commit(); c.close()
    return sid


def _sess_stale(uuid, what):
    """True when this request comes from a session that is no longer the active one."""
    if not uuid or uuid == "MMID-UNKNOWN":
        return False
    cur = _sess_current(uuid)
    if not cur:
        return False          # no session recorded yet (e.g. client started before this patch)
    got = _REQ_SESSION.get()
    if got == cur:
        return False
    log.warning("SESSION stale %s uuid=%s got=%s current=%s%s", what, uuid,
                (got or "-")[:12], cur[:12], "" if SINGLE_SESSION else " (log only)")
    return SINGLE_SESSION


_ss_startup = HANDLERS["startup"]
_ss_update = HANDLERS["updateProfile"]
_ss_pop = HANDLERS["popMessages"]
_ss_order = HANDLERS.get("createOrder")


def h_startup_session(data, uuid):
    resp = _ss_startup(data, uuid)
    if uuid and uuid != "MMID-UNKNOWN":
        sid = _sess_new(uuid)
        try:
            resp["body"]["sessionID"] = sid
        except Exception:
            pass
        log.info("SESSION new uuid=%s sid=%s", uuid, sid[:12])
    return resp


def h_updateProfile_session(data, uuid):
    if _sess_stale(uuid, "updateProfile"):
        return envelope({"_t": "updateIgnored", "reason": "loggedOnAnotherDevice"})
    return _ss_update(data, uuid)


def h_popMessages_session(data, uuid):
    if _sess_stale(uuid, "popMessages"):
        return envelope({"_t": "popMessagesRes", "messages": []})
    return _ss_pop(data, uuid)


def h_createOrder_session(data, uuid):
    if _sess_stale(uuid, "createOrder"):
        log.warning("createOrder REJECTED uuid=%s (stale session, order kept as paid - compensate manually) data=%s",
                    uuid, {k: str(v)[:80] for k, v in (data or {}).items()})
        return envelope({"_t": "createOrderRes", "is_valid": False})
    return _ss_order(data, uuid)


HANDLERS["startup"] = h_startup_session
HANDLERS["updateProfile"] = h_updateProfile_session
HANDLERS["popMessages"] = h_popMessages_session
if _ss_order:
    HANDLERS["createOrder"] = h_createOrder_session
# ── end PrivSrv single session ────────────────────────────────────────────

'''


def main():
    src = open(SERVER_PY, encoding='utf-8').read()
    if MARKER in src:
        print('[✓] already patched'); return
    if '--check' in sys.argv:
        print('[·] not patched yet'); return
    for need in (ANCHOR, DISPATCH_OLD, 'HANDLERS = {', '"popMessages": h_popMessages'):
        if src.count(need) != 1:
            print('[!] server.py does not look as expected (%d x %r)' % (src.count(need), need[:40])); sys.exit(1)
    if 'HANDLERS["createOrder"] = h_createOrder' not in src:
        print('[!] run add_create_order.py first'); sys.exit(1)
    bak = SERVER_PY + '.bak.session.%d' % int(time.time())
    shutil.copy2(SERVER_PY, bak)
    src = src.replace(DISPATCH_OLD, DISPATCH_NEW, 1)
    i = src.index(ANCHOR)
    src = src[:i] + BLOCK.lstrip('\n') + '\n' + src[i:]
    open(SERVER_PY, 'w', encoding='utf-8').write(src)
    print('[✓] single-session (顶号) added (backup: %s)' % os.path.basename(bak))
    print('    now run: docker restart eternium')


if __name__ == '__main__':
    main()
