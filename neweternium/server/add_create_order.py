"""
add_create_order.py - add paid-order verification to the deployed server.py
============================================================================
Run on the server, in the same directory as server.py:

    python3 add_create_order.py           # patch server.py (backup first)
    python3 add_create_order.py --check   # only report whether it's patched

Then: docker restart eternium

What it adds
------------
  POST /pay/api/create    {sku, payload}  -> new order (status=created)
  POST /pay/api/simulate  {order_id}      -> mark paid (TEST ONLY, see PAY_ALLOW_SIMULATE)
  GET  /pay/api/status?order_id=...       -> order status
  createOrder RPC handler                 -> is_valid only for a PAID, undelivered
                                             order whose sku + player match;
                                             marks it delivered (one order = one delivery)

Real Alipay / WeChat: in their payment notify callback, after verifying the
signature, call  pay_mark_paid(order_id, "alipay", trade_no).

Env switches (set on the container, default shown):
  PAY_ALLOW_SIMULATE=1   test button may mark orders paid. SET TO 0 WHEN GOING LIVE.
  PAY_VERIFY=strict      strict = check orders; off = accept every createOrder (debug only)
"""

import os, sys, shutil, time

HERE = os.path.dirname(os.path.abspath(__file__))
SERVER_PY = os.path.join(HERE, 'server.py')
MARKER = '# ── PrivSrv paid orders'
ANCHOR = '@app.api_route("/api/{path:path}"'

BLOCK = r'''
# ── PrivSrv paid orders (in-game WebView payment) ─────────────────────────
import re as _re

PAY_ALLOW_SIMULATE = os.environ.get("PAY_ALLOW_SIMULATE", "1") == "1"
PAY_VERIFY = os.environ.get("PAY_VERIFY", "strict")  # strict | off

# sku -> (price CNY, title). Keep in sync with patch_billing.py / pay_page.html
PAY_PRODUCTS = {
    "gempack_5": (6, "500 宝石"),
    "gempack_10": (12, "1100 宝石"),
    "gempack_20": (25, "2500 宝石"),
    "gempack_50": (50, "6500 宝石"),
    "gempack_100": (98, "14000 宝石"),
    "buy_season": (30, "赛季通行证"),
    "cosmetic_points_pack_1": (6, "外观点100"),
    "cosmetic_points_pack_2": (12, "外观点250"),
    "cosmetic_points_pack_3": (25, "外观点600"),
    "cosmetic_points_pack_4": (50, "外观点1500"),
}
_ORDER_RE = _re.compile(r"PS\d{10}[0-9A-F]{8}")


def _pay_db():
    c = sqlite3.connect(DB)
    c.execute("CREATE TABLE IF NOT EXISTS pay_orders("
              "order_id TEXT PRIMARY KEY, sku TEXT, uuid TEXT, payload_id TEXT, "
              "amount REAL, status TEXT, channel TEXT, trade_no TEXT, "
              "created_at INTEGER, paid_at INTEGER, delivered_at INTEGER)")
    return c


def pay_mark_paid(order_id, channel, trade_no=""):
    """created -> paid. Call this from the real Alipay/WeChat notify handler."""
    c = _pay_db()
    cur = c.execute("UPDATE pay_orders SET status='paid', channel=?, trade_no=?, paid_at=? "
                    "WHERE order_id=? AND status='created'",
                    (channel, trade_no, int(time.time()), order_id))
    c.commit()
    ok = cur.rowcount == 1
    c.close()
    log.info("PAY mark_paid order=%s channel=%s ok=%s", order_id, channel, ok)
    return ok


async def _pay_json(request):
    try:
        return await request.json()
    except Exception:
        return {}


@app.post("/pay/api/create")
async def pay_api_create(request: Request):
    body = await _pay_json(request)
    sku = str(body.get("sku") or "")
    payload = str(body.get("payload") or "")
    if sku not in PAY_PRODUCTS:
        return JSONResponse({"ok": False, "error": "unknown sku"}, status_code=400)
    uuid, payload_id = "", ""
    try:
        pj = json.loads(payload) if payload else {}
        uuid = str(pj.get("UUID") or "")
        payload_id = str(pj.get("payloadID") or "")
    except Exception:
        pass
    order_id = "PS%d%s" % (int(time.time()), secrets.token_hex(4).upper())
    amount = PAY_PRODUCTS[sku][0]
    c = _pay_db()
    c.execute("INSERT INTO pay_orders(order_id, sku, uuid, payload_id, amount, status, created_at) "
              "VALUES(?,?,?,?,?,'created',?)",
              (order_id, sku, uuid, payload_id, amount, int(time.time())))
    c.commit()
    c.close()
    log.info("PAY create order=%s sku=%s amount=%s uuid=%s", order_id, sku, amount, uuid)
    return JSONResponse({"ok": True, "order_id": order_id, "amount": amount})


@app.post("/pay/api/simulate")
async def pay_api_simulate(request: Request):
    if not PAY_ALLOW_SIMULATE:
        return JSONResponse({"ok": False, "error": "simulate disabled"}, status_code=403)
    body = await _pay_json(request)
    order_id = str(body.get("order_id") or "")
    if not pay_mark_paid(order_id, "simulate"):
        return JSONResponse({"ok": False, "error": "order not payable"}, status_code=400)
    return JSONResponse({"ok": True})


@app.get("/pay/api/status")
async def pay_api_status(order_id: str = ""):
    c = _pay_db()
    row = c.execute("SELECT status FROM pay_orders WHERE order_id=?", (order_id,)).fetchone()
    c.close()
    return JSONResponse({"ok": bool(row), "status": row[0] if row else None})


def h_createOrder(data, uuid):
    """Game's receipt check after a purchase (Server::validateReceipt -> createOrder).
    is_valid=true makes the client put the product into the PurchaseVault."""
    data = data if isinstance(data, dict) else {}
    product_id = str(data.get("product_id") or "")
    log.info("createOrder uuid=%s data=%s", uuid,
             {k: (str(v)[:120]) for k, v in data.items()})

    def res(valid, why):
        log.info("createOrder %s uuid=%s product=%s (%s)",
                 "VALID" if valid else "REJECTED", uuid, product_id, why)
        return envelope({"_t": "createOrderRes", "is_valid": bool(valid)})

    if PAY_VERIFY == "off":
        return res(True, "PAY_VERIFY=off")

    blob = " ".join(str(v) for v in data.values())
    m = _ORDER_RE.search(blob)
    if not m:
        return res(False, "no order id in request")
    order_id = m.group(0)

    c = _pay_db()
    row = c.execute("SELECT sku, uuid, status FROM pay_orders WHERE order_id=?",
                    (order_id,)).fetchone()
    if not row:
        c.close()
        return res(False, "order %s not found" % order_id)
    sku, o_uuid, status = row
    if product_id and sku != product_id:
        c.close()
        return res(False, "sku mismatch order=%s has %s" % (order_id, sku))
    if o_uuid and uuid and uuid != "MMID-UNKNOWN" and o_uuid != uuid:
        c.close()
        return res(False, "player mismatch order=%s belongs to %s" % (order_id, o_uuid))
    cur = c.execute("UPDATE pay_orders SET status='delivered', delivered_at=? "
                    "WHERE order_id=? AND status='paid'", (int(time.time()), order_id))
    c.commit()
    c.close()
    if cur.rowcount != 1:
        return res(False, "order %s status=%s (not paid, or already delivered)" % (order_id, status))
    return res(True, "order %s delivered" % order_id)


HANDLERS["createOrder"] = h_createOrder
# ── end PrivSrv paid orders ───────────────────────────────────────────────

'''


def main():
    src = open(SERVER_PY, encoding='utf-8').read()
    if MARKER in src:
        print('[✓] already patched')
        return
    if '--check' in sys.argv:
        print('[·] not patched yet')
        return
    for need in ('HANDLERS = {', 'def envelope', 'DB', ANCHOR):
        if need not in src:
            print('[!] server.py does not look as expected, missing: %r' % need)
            sys.exit(1)
    bak = SERVER_PY + '.bak.createorder.%d' % int(time.time())
    shutil.copy2(SERVER_PY, bak)
    i = src.index(ANCHOR)
    src = src[:i] + BLOCK.lstrip('\n') + '\n' + src[i:]
    open(SERVER_PY, 'w', encoding='utf-8').write(src)
    print('[✓] createOrder + /pay/api/* added (backup: %s)' % os.path.basename(bak))
    print('    now run: docker restart eternium')


if __name__ == '__main__':
    main()
