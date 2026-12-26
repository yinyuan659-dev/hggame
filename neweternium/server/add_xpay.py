"""
add_xpay.py - real payment, player-selected channels, one adapter per payment platform
=====================================================================================
Run on the server next to server.py (after add_pvp.py):

    python3 add_xpay.py            # patch server.py (backup first)
    python3 add_xpay.py --check    # only report whether it is applied
    python3 add_xpay.py --upgrade  # replace an already applied block with this version
    rm -rf __pycache__ && docker restart eternium

No automatic rotation: channels are configured in the admin, the pay page lists them and the player
picks one (channel + alipay/wxpay). A failed create is reported to the player (and alerted), nothing
is retried elsewhere.

Platforms = XpayProvider subclasses in XPAY_PROVIDERS (code -> adapter): xingpay / epay2 (彩虹易支付 V2,
SHA256WithRSA), qihang (启航, MD5). An adapter declares its config fields (secret fields
are write-only), pay types and per-channel type codes, notify methods + reply text, health check and
whether the platform has an order list; see the XpayProvider docstring and 11_支付对接 §「新平台接入」.

Player flow (see 11_支付对接_主播包_设计与交接.md):
  GET  /pay/api/channels?sku=     options for this sku's amount: [{channel_id, type, label}]
  POST /pay/api/create {sku, payload, channel_id, type=alipay|wxpay}
       -> order row (amount from pay_products) -> provider.create on that channel
       <- {ok, order_id, amount, pay_type, pay_info}     (503 + error text when the platform refuses)
     pay_info of an http:// link becomes intent://...;scheme=http (system browser) unless open_mode=webview.
     channel_id may be omitted when exactly one enabled channel offers `type`.
     Without `type` the old behaviour is kept (order only, paid via /pay/api/simulate).
  GET|POST /pay/notify/<channel_id>   platform async notify: source IP whitelist (pay_channels.notify_ips,
       else env XPAY_NOTIFY_IPS) + method + provider.notify (sign, merchant, success) + order + amount
       -> pay_mark_paid -> the provider's reply text (星支付 success, 启航 OK)
  GET|POST /pay/return?order=... | /pay/return/<order>   return_url page (signed params handled like a notify)
  GET  /pay/api/status?order_id=  unpaid order with a channel -> provider.query first (rate limited)
  GET  /pay/api/pending?sku=&payload=  paid-but-not-delivered order of this player + sku (pay page
       offers "领取": player paid, then closed the page before the game got the purchase)
  POST /pay/api/simulate          test payment, only while setting simulate (or env PAY_ALLOW_SIMULATE) is on

Settings (table pay_settings, admin /admin/api/pay/settings; no container re-create needed):
  test_uuids (one MMID per line, + env PAY_TEST_UUIDS) pay test_amount (default env PAY_TEST_AMOUNT=1)
  simulate = 1 | 0 | '' ('' = env PAY_ALLOW_SIMULATE)

Background thread (every XPAY_TICK_SEC): reconciliation = query unpaid orders of the last
XPAY_RECON_WINDOW_MIN every XPAY_RECON_MIN (lost notifies). Alerts (create failed, bad notify sign,
notify from a non-whitelisted IP, amount mismatch) -> table pay_alerts (+ optional PAY_ALERT_WEBHOOK).

Secrets live only in pay_channels.config (JSON; 易支付 V2 keys also in their old columns so an older
add_xpay still works after a rollback), entered through the admin API; the admin only gets fingerprints.

Admin JSON API (admin cookie): /admin/api/pay/providers, /admin/api/pay/channels[/<id>/check|test|delete],
/admin/api/pay/orders[/<order_id>/query], /admin/api/pay/alerts[/ack], /admin/api/pay/summary,
/admin/api/pay/notify_log, /admin/api/pay/settings

Env:  XPAY_PUBLIC_BASE=https://gamemm.scddcx.com   XPAY_TIMEOUT=8
      XPAY_RECON_MIN=2   XPAY_RECON_WINDOW_MIN=30   XPAY_TICK_SEC=30   XPAY_BG=1 (0 = no thread)
      XPAY_NOTIFY_IPS= (default for channels without notify_ips; empty = any)   XPAY_QUERY_REQUIRE_SIGN=1
      XPAY_ITEM_NAME={title}   XPAY_TRUST_XFF=0   PAY_ALERT_WEBHOOK=
      PAY_TEST_UUIDS=MMID1,MMID2   PAY_TEST_AMOUNT=1
"""
import os, sys, shutil, time

HERE = os.path.dirname(os.path.abspath(__file__))
SERVER_PY = os.path.join(HERE, 'server.py')
MARKER = '# ── PrivSrv xpay'
END_MARKER = '# ── end PrivSrv xpay'
ANCHOR = '@app.api_route("/api/{path:path}"'

BLOCK = r'''
# ── PrivSrv xpay (real payment, player-selected channel, platform adapters) ─
import threading as _xp_thr, ipaddress as _xp_ipa, socket as _xp_sock, calendar as _xp_cal
import urllib.request as _xp_req, urllib.error as _xp_uerr, hmac as _xp_hmac
from starlette.concurrency import run_in_threadpool as _xp_pool

XPAY_PUBLIC_BASE = os.environ.get("XPAY_PUBLIC_BASE", "https://gamemm.scddcx.com").rstrip("/")
XPAY_TIMEOUT = float(os.environ.get("XPAY_TIMEOUT", "8"))
XPAY_RECON_MIN = float(os.environ.get("XPAY_RECON_MIN", "2"))
XPAY_RECON_WINDOW_MIN = float(os.environ.get("XPAY_RECON_WINDOW_MIN", "30"))
XPAY_TICK_SEC = float(os.environ.get("XPAY_TICK_SEC", "30"))
XPAY_BG = os.environ.get("XPAY_BG", "1") == "1"
XPAY_NOTIFY_IPS = {s.strip() for s in os.environ.get("XPAY_NOTIFY_IPS", "").split(",") if s.strip()}
XPAY_QUERY_REQUIRE_SIGN = os.environ.get("XPAY_QUERY_REQUIRE_SIGN", "1") == "1"
XPAY_ITEM_NAME = os.environ.get("XPAY_ITEM_NAME", "{title}")
XPAY_TRUST_XFF = os.environ.get("XPAY_TRUST_XFF", "0") == "1"
XPAY_ALERT_WEBHOOK = os.environ.get("PAY_ALERT_WEBHOOK", "")
XPAY_ALERT_DEDUP_SEC = 600
PAY_TEST_UUIDS = {s.strip() for s in os.environ.get("PAY_TEST_UUIDS", "").split(",") if s.strip()}
PAY_TEST_AMOUNT = float(os.environ.get("PAY_TEST_AMOUNT", "1"))
XPAY_TYPES = {"alipay": "支付宝", "wxpay": "微信支付"}
_XP_TEST_SKU = "__chtest__"
_XP_OPENER = _xp_req.build_opener(_xp_req.ProxyHandler({}))


# ---- SHA256WithRSA (PKCS#1 v1.5), pure python: the container has no crypto library ----
class XpayError(Exception):
    pass


def _xp_der(b, i):
    tag = b[i]
    ln = b[i + 1]
    i += 2
    if ln & 0x80:
        nb = ln & 0x7F
        ln = int.from_bytes(b[i:i + nb], "big")
        i += nb
    return tag, b[i:i + ln], i + ln


def _xp_der_items(b):
    out, i = [], 0
    while i < len(b):
        t, v, i = _xp_der(b, i)
        out.append((t, v))
    return out


def _xp_key_bytes(text):
    s = _re.sub(r"-----[A-Z0-9 ]+-----", "", str(text or ""))
    s = "".join(s.split())
    if not s:
        raise XpayError("empty key")
    return base64.b64decode(s + "=" * (-len(s) % 4))


_XP_KEY_CACHE = {}


def xpay_load_public(text):
    """SubjectPublicKeyInfo (MIIBIj...) or PKCS#1 RSAPublicKey, PEM or bare base64 -> (n, e)."""
    k = ("pub", text)
    if k in _XP_KEY_CACHE:
        return _XP_KEY_CACHE[k]
    try:
        _, body, _ = _xp_der(_xp_key_bytes(text), 0)
        items = _xp_der_items(body)
        if items and items[0][0] == 0x30:
            _, body, _ = _xp_der(items[1][1][1:], 0)
            items = _xp_der_items(body)
        n, e = int.from_bytes(items[0][1], "big"), int.from_bytes(items[1][1], "big")
    except XpayError:
        raise
    except Exception as ex:
        raise XpayError("bad public key: %s" % ex)
    if n.bit_length() < 1024:
        raise XpayError("public key too short")
    _XP_KEY_CACHE[k] = (n, e)
    return n, e


def xpay_load_private(text):
    """PKCS#8 (MIIEv...) or PKCS#1 RSAPrivateKey (MIIEp...), PEM or bare base64."""
    k = ("priv", text)
    if k in _XP_KEY_CACHE:
        return _XP_KEY_CACHE[k]
    try:
        _, body, _ = _xp_der(_xp_key_bytes(text), 0)
        items = _xp_der_items(body)
        if len(items) >= 3 and items[1][0] == 0x30 and items[2][0] == 0x04:
            _, body, _ = _xp_der(items[2][1], 0)
            items = _xp_der_items(body)
        v = [int.from_bytes(x[1], "big") for x in items[:9]]
        if len(v) < 9:
            raise XpayError("bad private key: not an RSA private key")
        key = dict(zip(("ver", "n", "e", "d", "p", "q", "dp", "dq", "qi"), v))
    except XpayError:
        raise
    except Exception as ex:
        raise XpayError("bad private key: %s" % ex)
    if key["n"].bit_length() < 1024 or key["p"] * key["q"] != key["n"] or \
            pow(pow(7, key["e"], key["n"]), key["d"], key["n"]) != 7:
        raise XpayError("private key self-check failed")
    _XP_KEY_CACHE[k] = key
    return key


_XP_SHA256_DI = bytes.fromhex("3031300d060960864801650304020105000420")


def _xp_emsa(data, k):
    t = _XP_SHA256_DI + hashlib.sha256(data).digest()
    return b"\x00\x01" + b"\xff" * (k - len(t) - 3) + b"\x00" + t


def xpay_rsa_sign(priv_text, s):
    key = xpay_load_private(priv_text)
    n = key["n"]
    k = (n.bit_length() + 7) // 8
    m = int.from_bytes(_xp_emsa(s.encode("utf-8"), k), "big")
    m1, m2 = pow(m, key["dp"], key["p"]), pow(m, key["dq"], key["q"])
    sig = m2 + ((key["qi"] * (m1 - m2)) % key["p"]) * key["q"]
    if pow(sig, key["e"], n) != m:
        raise XpayError("rsa sign self-check failed")
    return base64.b64encode(sig.to_bytes(k, "big")).decode()


def xpay_rsa_verify(pub_text, s, sig_b64):
    n, e = xpay_load_public(pub_text)
    k = (n.bit_length() + 7) // 8
    try:
        sb = str(sig_b64 or "").strip().replace(" ", "+")   # '+' turned into ' ' by query decoding
        sig = base64.b64decode(sb + "=" * (-len(sb) % 4))
    except Exception:
        return False
    if len(sig) != k:
        return False
    si = int.from_bytes(sig, "big")
    if si >= n:
        return False
    return _xp_hmac.compare_digest(pow(si, e, n).to_bytes(k, "big"), _xp_emsa(s.encode("utf-8"), k))


def xpay_sign_str(params):
    """易支付 V2: non-empty scalar params except sign/sign_type, sorted by key, k=v joined by &."""
    out = []
    for key in sorted(params):
        if key in ("sign", "sign_type"):
            continue
        v = params[key]
        if v is None or isinstance(v, (list, dict, tuple, bytes, bytearray)):
            continue
        if isinstance(v, bool):
            v = "1" if v else ""
        v = str(v)
        if v == "":
            continue
        out.append("%s=%s" % (key, v))
    return "&".join(out)


def xpay_fees_parse(text):
    """'alipay:3,wxpay:4' -> {'alipay': 3.0, 'wxpay': 4.0} (percent of the paid amount)."""
    out = {}
    for part in str(text or "").replace(";", ",").split(","):
        if ":" in part:
            k, _, v = part.partition(":")
            out[k.strip()] = float(v)
    return out


def xpay_fees_norm(text):
    fees = xpay_fees_parse(text)
    if any(k not in XPAY_TYPES or not 0 <= v < 50 for k, v in fees.items()):
        raise ValueError("fees 格式 alipay:3,wxpay:4(百分比 0~50)")
    return ",".join("%s:%g" % (k, fees[k]) for k in XPAY_TYPES if k in fees)


def xpay_fingerprint(text, private=False):
    try:
        n = xpay_load_private(text)["n"] if private else xpay_load_public(text)[0]
    except Exception:
        return ""
    h = hashlib.sha256(n.to_bytes((n.bit_length() + 7) // 8, "big")).hexdigest()[:16]
    return "SHA256:" + ":".join(h[i:i + 2] for i in range(0, 16, 2))


# ---- provider adapters ----
def _xp_errstr(ex):
    if isinstance(ex, _xp_uerr.HTTPError):
        return "HTTP %s" % ex.code
    if isinstance(ex, (_xp_sock.timeout, TimeoutError)):
        return "timeout"
    if isinstance(ex, _xp_uerr.URLError):
        r = ex.reason
        return "timeout" if isinstance(r, (_xp_sock.timeout, TimeoutError)) else "network: %s" % r
    return str(ex)[:200] or ex.__class__.__name__


def _xp_cn_now():
    return time.strftime("%Y-%m-%d %H:%M:%S", time.gmtime(time.time() + 8 * 3600))


def _xp_cn_ts(s):
    """'2026-12-19 12:00:00' in Beijing time (platform clocks) -> unix ts."""
    try:
        return _xp_cal.timegm(time.strptime(str(s), "%Y-%m-%d %H:%M:%S")) - 8 * 3600
    except (TypeError, ValueError):
        return None


def _xp_post_form(url, params, raw_numbers=False):
    """Form POST, JSON answer (whatever Content-Type the platform claims). raw_numbers keeps numbers as
    the exact text the platform sent (they are part of MD5 sign strings)."""
    req = _xp_req.Request(url, data=urllib.parse.urlencode(params).encode(),
                          headers={"Content-Type": "application/x-www-form-urlencoded",
                                   "User-Agent": "Mozilla/5.0 (PrivSrv xpay)"})
    with _XP_OPENER.open(req, timeout=XPAY_TIMEOUT) as r:
        raw = r.read()
    try:
        txt = raw.decode("utf-8-sig")
        j = json.loads(txt, parse_float=str, parse_int=str) if raw_numbers else json.loads(txt)
    except Exception:
        raise XpayError("unparsable response: %r" % raw[:120])
    if not isinstance(j, dict):
        raise XpayError("unparsable response: %r" % raw[:120])
    return j


def xpay_secret_fp(text):
    """What the admin sees of a shared secret: sha256 prefix + length, never the value."""
    s = str(text or "")
    if not s:
        return ""
    h = hashlib.sha256(s.encode("utf-8")).hexdigest()[:16]
    return "SHA256:%s (%d 位)" % (":".join(h[i:i + 2] for i in range(0, 16, 2)), len(s))


class XpayProvider:
    """One payment platform. A channel row (pay_channels) has the common columns pid / api_base / types /
    fees / notify_ips / open_mode plus `config` (JSON) holding the `fields` declared here; secret fields
    are write-only (the admin only gets fingerprints).

    create(ch, o)    o = {order_id, type, amount, name, client_ip, uuid} -> {trade_no, pay_type: jump|html, pay_info}
    query(ch, oid)   -> {ok, state: paid|unpaid|refunded|missing|unknown, raw_status, signed, order_id,
                         merchant_ok, money, type, trade_no, api_trade_no, msg}
    notify(ch, p)    -> {order_id, sign_ok, merchant_ok, paid, status, ref_ok, money, type, trade_no, api_trade_no}
    health(ch)       -> message (raises on failure)
    list_orders(ch, since, until, max_pages) -> ({order_id: {state, raw_status, money, trade_no, addtime}}, pages, error)
                     only when supports_list; otherwise reconciliation queries our orders one by one."""
    code = ""
    name = ""
    types = tuple(XPAY_TYPES)
    fields = ()          # {key, label, kind: text|secret|typemap, required, multiline, placeholder, help, default}
    pid_label, api_base_label, default_api_base = "商户 ID", "接口地址", ""
    notify_methods = ("GET", "POST")
    notify_ok, notify_fail = "success", "fail"
    supports_list = False
    health_label = "检查"
    doc = ""

    def public(self):
        return {"code": self.code, "name": self.name, "types": [t for t in self.types if t in XPAY_TYPES],
                "fields": [dict(f) for f in self.fields], "pid_label": self.pid_label,
                "api_base_label": self.api_base_label, "default_api_base": self.default_api_base,
                "notify_methods": list(self.notify_methods), "notify_ok": self.notify_ok, "notify_fail": self.notify_fail,
                "supports_list": self.supports_list, "health_label": self.health_label, "doc": self.doc}

    def normalize_api_base(self, s):
        return str(s or "").strip().rstrip("/")

    def validate(self, cfg, changed):
        pass

    def fp(self, key, value):
        return xpay_secret_fp(value)

    def type_code(self, ch, ptype):
        """Platform code of one of our pay types (None = not offered). Without a typemap field: same name."""
        tm = [f for f in self.fields if f["kind"] == "typemap"]
        if not tm:
            return ptype if ptype in self.types else None
        v = ((ch.get("cfg") or {}).get(tm[0]["key"]) or {}).get(ptype)
        return str(v) if v not in (None, "") and ptype in self.types else None

    def notify_order_id(self, params):
        return ""

    def return_order_id(self, params):
        """Order id when the return_url request carries signed result params (handled like a notify)."""
        return ""

    def list_orders(self, ch, since, until, max_pages=60):
        raise XpayError("platform has no order list")


class _XpEpayV2(XpayProvider):
    """星支付 = 彩虹易支付 V2 (SHA256WithRSA). Any other 易支付 V2 platform works with the same adapter."""
    fields = ({"key": "merchant_private_key", "label": "商户私钥", "kind": "secret", "required": True, "multiline": True,
               "placeholder": "商户后台 → API 信息 → 生成 RSA 密钥对 时显示的私钥"},
              {"key": "platform_public_key", "label": "平台公钥", "kind": "secret", "required": True, "multiline": True,
               "placeholder": "商户后台 → API 信息 → 平台公钥"})
    supports_list = True
    health_label = "查商户状态"
    doc = "docs_pay_boweilan/"

    def __init__(self, code, name, default_api_base=""):
        self.code, self.name, self.default_api_base = code, name, default_api_base

    def validate(self, cfg, changed):
        if "merchant_private_key" in changed:
            xpay_load_private(cfg["merchant_private_key"])
        if "platform_public_key" in changed:
            xpay_load_public(cfg["platform_public_key"])

    def fp(self, key, value):
        return xpay_fingerprint(value, private=(key == "merchant_private_key"))

    def _call(self, ch, path, params):
        cfg = ch["cfg"]
        p = {k: v for k, v in params.items() if v not in (None, "")}
        p["pid"] = str(ch["pid"])
        p["timestamp"] = str(int(time.time()))
        p["sign"] = xpay_rsa_sign(cfg["merchant_private_key"], xpay_sign_str(p))
        p["sign_type"] = "RSA"
        j = _xp_post_form(ch["api_base"].rstrip("/") + path, p)
        j["_signed"] = False
        if j.get("sign"):
            if not xpay_rsa_verify(cfg["platform_public_key"], xpay_sign_str(j), j["sign"]):
                raise XpayError("response sign invalid")
            j["_signed"] = True
        return j

    def create(self, ch, o):
        j = self._call(ch, "/api/pay/create", {
            "method": "jump", "device": "mobile", "type": o["type"], "out_trade_no": o["order_id"],
            "notify_url": "%s/pay/notify/%s" % (XPAY_PUBLIC_BASE, ch["id"]),
            "return_url": "%s/pay/return?order=%s" % (XPAY_PUBLIC_BASE, o["order_id"]),
            "name": o["name"], "money": "%.2f" % float(o["amount"]), "clientip": o["client_ip"], "param": o["order_id"]})
        if str(j.get("code")) != "0":
            raise XpayError("code=%s %s" % (j.get("code"), str(j.get("msg") or "")[:120]))
        if not j.get("pay_info"):
            raise XpayError("no pay_info in response")
        return {"trade_no": str(j.get("trade_no") or ""), "pay_type": str(j.get("pay_type") or "jump"),
                "pay_info": str(j["pay_info"])}

    @staticmethod
    def _state(status):
        s = str(status)
        return "paid" if s == "1" else "refunded" if s in ("2", "3") else "unpaid" if s == "0" else "unknown"

    def query(self, ch, order_id):
        j = self._call(ch, "/api/pay/query", {"out_trade_no": order_id})
        ok = str(j.get("code")) == "0"
        return {"ok": ok, "state": self._state(j.get("status")) if ok else "unknown", "raw_status": j.get("status"),
                "signed": j["_signed"], "order_id": str(j.get("out_trade_no") or order_id),
                "merchant_ok": str(j.get("pid") or ch["pid"]) == str(ch["pid"]), "money": j.get("money"),
                "type": j.get("type"), "trade_no": j.get("trade_no"), "api_trade_no": j.get("api_trade_no"),
                "msg": str(j.get("msg") or "")}

    def notify(self, ch, params):
        oid_ = str(params.get("out_trade_no") or "")
        return {"order_id": oid_,
                "sign_ok": xpay_rsa_verify(ch["cfg"]["platform_public_key"], xpay_sign_str(params), params.get("sign")),
                "merchant_ok": str(params.get("pid") or "") == str(ch["pid"]),
                "paid": params.get("trade_status") == "TRADE_SUCCESS", "status": "trade_status=%s" % params.get("trade_status"),
                "ref_ok": not params.get("param") or params.get("param") == oid_, "money": params.get("money"),
                "type": params.get("type"), "trade_no": params.get("trade_no"), "api_trade_no": params.get("api_trade_no")}

    def notify_order_id(self, params):
        return str(params.get("out_trade_no") or "")

    def return_order_id(self, params):
        return str(params.get("out_trade_no") or "") if params.get("sign") else ""

    def info(self, ch):
        j = self._call(ch, "/api/merchant/info", {})
        if str(j.get("code")) != "0":
            raise XpayError("code=%s %s" % (j.get("code"), str(j.get("msg") or "")[:120]))
        if str(j.get("status")) != "1":
            raise XpayError("merchant status=%s" % j.get("status"))
        if str(j.get("pay_status")) != "1":
            raise XpayError("pay_status=%s" % j.get("pay_status"))
        return j

    def health(self, ch):
        j = self.info(ch)
        return "商户正常,余额 ¥%s" % j.get("money") if j.get("money") not in (None, "") else "商户正常"

    def orders(self, ch, offset=0, limit=50, status=None):
        j = self._call(ch, "/api/merchant/orders", {"offset": str(offset), "limit": str(limit),
                                                     "status": None if status is None else str(status)})
        if str(j.get("code")) != "0":
            raise XpayError("code=%s %s" % (j.get("code"), str(j.get("msg") or "")[:120]))
        return j.get("data") or []

    def list_orders(self, ch, since, until, max_pages=60):
        out, offset, pages, err = {}, 0, 0, ""
        while pages < max_pages:
            try:
                page = self.orders(ch, offset, 50)
            except Exception as ex:
                err = _xp_errstr(ex)
                break
            pages += 1
            if not page:
                break
            oldest = None
            for p in page:
                t = _xp_cn_ts(p.get("addtime"))
                oldest = t if oldest is None or (t is not None and t < oldest) else oldest
                if t is None or since - 3600 <= t < until + 3600:
                    out[str(p.get("out_trade_no") or "")] = {
                        "state": self._state(p.get("status")), "raw_status": p.get("status"), "money": p.get("money"),
                        "trade_no": p.get("trade_no"), "addtime": p.get("addtime")}
            if len(page) < 50 or (oldest is not None and oldest < since - 3600):
                break
            offset += 50
        return out, pages, err


def xpay_md5_sign(params, key, keys=None):
    """MD5 platforms: non-empty scalar params (only `keys` when given) sorted by name, k=v&..., + '&key=<secret>',
    MD5, upper case."""
    s = "&".join("%s=%s" % (k, params[k]) for k in sorted(params)
                 if (keys is None or k in keys) and k not in ("sign", "pay_md5sign") and params[k] is not None
                 and not isinstance(params[k], (dict, list, tuple)) and str(params[k]) != "")
    return hashlib.md5((s + "&key=" + str(key)).encode("utf-8")).hexdigest().upper()


def _xp_md5_ok(params, key, keys, unsigned=()):
    """Documented field set first; all received fields (minus documented unsigned ones) as fallback. Both need the key."""
    sig = str(params.get("sign") or "").strip().upper()
    if not sig or not key:
        return False
    rest = {k: v for k, v in params.items() if k not in unsigned and not str(k).startswith("_")}
    return any(_xp_hmac.compare_digest(sig, s) for s in (xpay_md5_sign(params, key, keys), xpay_md5_sign(rest, key)))


class _XpQihang(XpayProvider):
    """启航支付 (Pay_Index.html family, MD5). Pay links that come back as http:// are opened in the system
    browser by open_mode=auto (the game's WebView refuses cleartext)."""
    code, name = "qihang", "启航支付"
    types = ("wxpay", "alipay")
    pid_label, api_base_label = "商户号 (pay_memberid)", "网关"
    default_api_base = "https://chihang.wivueq.shop"
    fields = ({"key": "md5_key", "label": "MD5 秘钥", "kind": "secret", "required": True,
               "placeholder": "商户后台 → API 管理 → API 开发文档 里的秘钥"},
              {"key": "type_codes", "label": "支付产品编码", "kind": "typemap", "required": True, "default": {"wxpay": "201"},
               "help": "pay_bankcode:每种支付方式对应平台后台「支付产品」的编码,不填 = 不提供"})
    notify_methods = ("POST",)
    notify_ok = "OK"
    health_label = "查余额"
    doc = "docs_pay_qihang/doc.md"
    _CREATE_SIGN = ("pay_memberid", "pay_orderid", "pay_applydate", "pay_bankcode", "pay_notifyurl",
                    "pay_callbackurl", "pay_amount")
    _NOTIFY_SIGN = ("memberid", "orderid", "amount", "transaction_id", "datetime", "returncode")
    _QUERY_SIGN = ("memberid", "orderid", "amount", "time_end", "transaction_id", "returncode", "trade_state")
    _BALANCE_SIGN = ("memberid", "orderid", "time", "balance", "blockedbalance")

    def normalize_api_base(self, s):
        s = str(s or "").strip().rstrip("/")
        for suf in ("/Pay_Index.html", "/Pay_Trade_query.html", "/Pay_Trade_querymoney.html", "/user.html"):
            if s.endswith(suf):
                s = s[:-len(suf)]
        return s.rstrip("/")

    def validate(self, cfg, changed):
        if "md5_key" in changed and not _re.fullmatch(r"[\x21-\x7e]{8,128}", cfg["md5_key"]):
            raise XpayError("MD5 秘钥应为 8~128 位可见字符")
        for t, v in (cfg.get("type_codes") or {}).items():
            if t not in self.types or not _re.fullmatch(r"[0-9A-Za-z_]{1,32}", str(v)):
                raise XpayError("支付产品编码格式 wxpay:201")

    def _member_ok(self, ch, v):
        # the platform answers with its internal user id = 商户号 - 10000 (balance answer, 2026-12-19)
        v = str(v or "").strip()
        try:
            alt = str(int(ch["pid"]) - 10000)
        except (TypeError, ValueError):
            alt = None
        return v != "" and v in (str(ch["pid"]), alt)

    def _url(self, ch, path):
        return ch["api_base"].rstrip("/") + path

    def create(self, ch, o):
        if len(o["order_id"]) > 20:
            raise XpayError("order id longer than 20 (Pay_Trade_query limit)")
        code = self.type_code(ch, o["type"])
        if not code:
            raise XpayError("no pay_bankcode for %s" % o["type"])
        p = {"pay_memberid": str(ch["pid"]), "pay_orderid": o["order_id"], "pay_applydate": _xp_cn_now(),
             "pay_bankcode": code, "pay_notifyurl": "%s/pay/notify/%s" % (XPAY_PUBLIC_BASE, ch["id"]),
             "pay_callbackurl": "%s/pay/return/%s" % (XPAY_PUBLIC_BASE, o["order_id"]),
             "pay_amount": "%.2f" % float(o["amount"])}
        p["pay_md5sign"] = xpay_md5_sign(p, ch["cfg"]["md5_key"], self._CREATE_SIGN)
        p.update({"pay_productname": o["name"], "pay_ip": o["client_ip"], "pay_attach": o["order_id"]})
        if o.get("uuid"):
            p["pay_userid"] = hashlib.sha256(("qh:" + o["uuid"]).encode()).hexdigest()[:16]
        j = _xp_post_form(self._url(ch, "/Pay_Index.html"), p, raw_numbers=True)
        if str(j.get("status")) not in ("1", "success"):
            raise XpayError("status=%s %s" % (j.get("status"), str(j.get("msg") or "")[:120]))
        if j.get("order_id") and str(j["order_id"]) != o["order_id"]:
            raise XpayError("response order_id mismatch")
        ptype, url = "jump", str(j.get("h5_url") or "").strip()
        if not url:
            url = str(j.get("pay_url") or "").strip()
            if url.startswith("<"):
                ptype = "html"
        if not url:
            raise XpayError("no h5_url / pay_url in response")
        return {"trade_no": str(j.get("mch_order_id") or ""), "pay_type": ptype, "pay_info": url}

    def query(self, ch, order_id):
        key = ch["cfg"]["md5_key"]
        p = {"pay_memberid": str(ch["pid"]), "pay_orderid": order_id}
        p["pay_md5sign"] = xpay_md5_sign(p, key)
        j = _xp_post_form(self._url(ch, "/Pay_Trade_query.html"), p, raw_numbers=True)
        msg = str(j.get("msg") or "")
        if "returncode" not in j:
            missing = "不存在" in msg
            return {"ok": missing, "state": "missing" if missing else "unknown", "raw_status": j.get("status"),
                    "signed": False, "order_id": order_id, "merchant_ok": True, "msg": msg[:200]}
        ts = str(j.get("trade_state") or "")
        state = "unknown" if str(j.get("returncode")) != "00" else \
            {"SUCCESS": "paid", "NOTPAY": "unpaid"}.get(ts, "unknown")
        return {"ok": str(j.get("returncode")) == "00", "state": state, "raw_status": ts,
                "signed": _xp_md5_ok(j, key, self._QUERY_SIGN), "order_id": str(j.get("orderid") or ""),
                "merchant_ok": self._member_ok(ch, j.get("memberid")), "money": j.get("amount"), "type": None,
                "trade_no": None, "api_trade_no": j.get("transaction_id"), "msg": msg[:200]}

    def notify(self, ch, params):
        rc = str(params.get("returncode") or "")
        return {"order_id": str(params.get("orderid") or ""),
                "sign_ok": _xp_md5_ok(params, ch["cfg"]["md5_key"], self._NOTIFY_SIGN, unsigned=("attach",)),
                "merchant_ok": self._member_ok(ch, params.get("memberid")), "paid": rc == "00",
                "status": "returncode=%s" % rc, "ref_ok": True, "money": params.get("amount"), "type": None,
                "trade_no": None, "api_trade_no": params.get("transaction_id")}

    def notify_order_id(self, params):
        return str(params.get("orderid") or "")

    def return_order_id(self, params):
        return str(params.get("orderid") or "") if params.get("sign") else ""

    def health(self, ch):
        key = ch["cfg"]["md5_key"]
        p = {"pay_memberid": str(ch["pid"]), "pay_orderid": "PB%d%s" % (int(time.time()), secrets.token_hex(4).upper()),
             "pay_applydate": _xp_cn_now()}
        p["pay_md5sign"] = xpay_md5_sign(p, key)
        j = _xp_post_form(self._url(ch, "/Pay_Trade_querymoney.html"), p, raw_numbers=True)
        if "balance" not in j:
            raise XpayError("status=%s %s" % (j.get("status"), str(j.get("msg") or "")[:120]))
        if not _xp_md5_ok(j, key, self._BALANCE_SIGN):
            raise XpayError("response sign invalid (秘钥不对?)")
        if not self._member_ok(ch, j.get("memberid")):
            raise XpayError("memberid mismatch %s" % j.get("memberid"))
        return "余额 ¥%s,冻结 ¥%s" % (j.get("balance"), j.get("blockedbalance"))


XPAY_PROVIDERS = {p.code: p for p in (
    _XpEpayV2("xingpay", "星支付(易支付 V2)", "https://1.boweilan.cn"),
    _XpEpayV2("epay2", "易支付 V2(其他平台)"),
    _XpQihang(),
)}
XPAY_OPEN_MODES = {"auto": "自动(http 链接用系统浏览器)", "webview": "游戏内打开", "browser": "系统浏览器打开"}


def xpay_open_url(ch, pay_type, url):
    """Link the game opens. The WebView (targetSdk 34, no usesCleartextTraffic) refuses http:// pages, so those
    become intent:// links that PaymentWebClient hands to the system browser."""
    mode = ch.get("open_mode") or "auto"
    if pay_type != "jump" or not url.startswith(("http://", "https://")):
        return url
    if mode == "browser" or (mode == "auto" and url.startswith("http://")):
        scheme, rest = url.split("://", 1)
        return "intent://%s#Intent;scheme=%s;action=android.intent.action.VIEW;" \
               "category=android.intent.category.BROWSABLE;end" % (rest.split("#", 1)[0], scheme)
    return url


# ---- storage ----
_XP_CH_COLS = ("id", "name", "label", "provider", "api_base", "pid", "types", "fees", "sort", "enabled",
               "min_amount", "max_amount", "last_error", "last_ok_at", "last_fail_at", "last_check_at",
               "last_check_ok", "note", "notify_ips", "open_mode", "created_at", "updated_at")
_XP_CH_NEW_COLS = (("fees", "TEXT DEFAULT 'alipay:3,wxpay:4'"), ("config", "TEXT"), ("notify_ips", "TEXT"),
                   ("open_mode", "TEXT"))
_XP_LEGACY_KEYS = ("merchant_private_key", "platform_public_key")   # 易支付 V2 secrets, also kept in their old columns
_XP_ORDER_COLS = (("channel_id", "INTEGER"), ("pay_type", "TEXT"), ("api_trade_no", "TEXT"),
                  ("client_ip", "TEXT"), ("pay_url", "TEXT"), ("paid_amount", "REAL"),
                  ("notify_at", "INTEGER"), ("query_at", "INTEGER"), ("query_n", "INTEGER DEFAULT 0"),
                  ("test", "INTEGER DEFAULT 0"), ("note", "TEXT"))
_XP_INIT = {"done": False}


def _xp_db():
    c = sqlite3.connect(DB, timeout=15)
    c.row_factory = sqlite3.Row
    if not _XP_INIT["done"]:
        _pay_db().close()
        c.execute("CREATE TABLE IF NOT EXISTS pay_channels("
                  "id INTEGER PRIMARY KEY AUTOINCREMENT, name TEXT, label TEXT, provider TEXT DEFAULT 'xingpay', "
                  "api_base TEXT, pid TEXT, merchant_private_key TEXT, platform_public_key TEXT, "
                  "types TEXT DEFAULT 'alipay', sort INTEGER DEFAULT 0, enabled INTEGER DEFAULT 1, "
                  "min_amount REAL DEFAULT 0, max_amount REAL DEFAULT 0, fees TEXT DEFAULT 'alipay:3,wxpay:4', "
                  "last_error TEXT, last_ok_at INTEGER, "
                  "last_fail_at INTEGER, last_check_at INTEGER, last_check_ok INTEGER, note TEXT, "
                  "created_at INTEGER, updated_at INTEGER)")
        c.execute("CREATE TABLE IF NOT EXISTS pay_attempts(id INTEGER PRIMARY KEY AUTOINCREMENT, "
                  "order_id TEXT, channel_id INTEGER, action TEXT, ok INTEGER, error TEXT, ms INTEGER, created_at INTEGER)")
        c.execute("CREATE TABLE IF NOT EXISTS pay_notify_log(id INTEGER PRIMARY KEY AUTOINCREMENT, "
                  "channel_id TEXT, order_id TEXT, source TEXT, ip TEXT, params TEXT, verdict TEXT, created_at INTEGER)")
        c.execute("CREATE TABLE IF NOT EXISTS pay_alerts(id INTEGER PRIMARY KEY AUTOINCREMENT, "
                  "level TEXT, kind TEXT, channel_id INTEGER, message TEXT, created_at INTEGER, acked INTEGER DEFAULT 0)")
        c.execute("CREATE TABLE IF NOT EXISTS pay_settings(k TEXT PRIMARY KEY, v TEXT, updated_at INTEGER)")
        have = {r[1] for r in c.execute("PRAGMA table_info(pay_channels)")}
        for col, typ in _XP_CH_NEW_COLS:
            if col not in have:
                c.execute("ALTER TABLE pay_channels ADD COLUMN %s %s" % (col, typ))
        for r in c.execute("SELECT * FROM pay_channels WHERE COALESCE(config,'')=''").fetchall():
            cfg = {k: r[k] for k in _XP_LEGACY_KEYS if r[k]} if r["provider"] in ("xingpay", "epay2") else {}
            c.execute("UPDATE pay_channels SET config=? WHERE id=?", (json.dumps(cfg), r["id"]))
            log.info("XPAY migrate channel %s (%s) -> config %s", r["id"], r["provider"], sorted(cfg))
        have = {r[1] for r in c.execute("PRAGMA table_info(pay_orders)")}
        for col, typ in _XP_ORDER_COLS:
            if col not in have:
                c.execute("ALTER TABLE pay_orders ADD COLUMN %s %s" % (col, typ))
        c.execute("CREATE INDEX IF NOT EXISTS idx_pay_orders_status ON pay_orders(status, created_at)")
        c.execute("CREATE INDEX IF NOT EXISTS idx_pay_attempts_order ON pay_attempts(order_id)")
        c.commit()
        _XP_INIT["done"] = True
    return c


def _xp_one(c, sql, args=()):
    """Single-row read that drains the cursor, so no SHARED lock is left behind for pay_mark_paid."""
    r = c.execute(sql, args).fetchall()
    return r[0] if r else None


def _xp_channel(c, cid):
    try:
        r = _xp_one(c, "SELECT * FROM pay_channels WHERE id=?", (int(cid),))
    except (TypeError, ValueError):
        return None
    return _xp_row(r) if r else None


def _xp_row(r):
    """Channel row -> dict with ch['cfg'] = provider config (JSON column; legacy key columns as fallback)."""
    ch = dict(r)
    try:
        cfg = json.loads(ch.get("config") or "{}")
    except ValueError:
        cfg = {}
    cfg = cfg if isinstance(cfg, dict) else {}
    if ch.get("provider") in ("xingpay", "epay2"):
        for k in _XP_LEGACY_KEYS:
            if not cfg.get(k) and ch.get(k):
                cfg[k] = ch[k]
    ch["cfg"] = cfg
    return ch


def _xp_day_start(now=None):
    now = now or time.time()
    return int(now - ((now + 8 * 3600) % 86400))


def _xp_paid_today(c, cid):
    r = _xp_one(c, "SELECT COALESCE(SUM(COALESCE(paid_amount, amount)),0) FROM pay_orders WHERE channel_id=? "
                "AND status IN ('paid','delivered') AND paid_at>=?", (cid, _xp_day_start()))
    return float(r[0] or 0)


def _xp_attempt(c, order_id, cid, action, ok, err, ms):
    c.execute("INSERT INTO pay_attempts(order_id,channel_id,action,ok,error,ms,created_at) VALUES(?,?,?,?,?,?,?)",
              (order_id, cid, action, 1 if ok else 0, err or "", int(ms), int(time.time())))


# ---- alerts ----
def _xp_webhook_send(text):
    url = XPAY_ALERT_WEBHOOK
    try:
        if "api.telegram.org" in url:
            data, ct = urllib.parse.urlencode({"text": text}).encode(), "application/x-www-form-urlencoded"
        else:
            data, ct = json.dumps({"msgtype": "text", "text": {"content": text}}, ensure_ascii=False).encode(), "application/json"
        _XP_OPENER.open(_xp_req.Request(url, data=data, headers={"Content-Type": ct}), timeout=5).read()
    except Exception as ex:
        log.warning("XPAY alert webhook failed: %s", _xp_errstr(ex))


def xpay_alert(level, kind, cid, message, c=None):
    """Store an alert (same kind+channel at most once per 10 min) and push it to the webhook."""
    own = c is None
    c = c or _xp_db()
    try:
        dup = _xp_one(c, "SELECT 1 FROM pay_alerts WHERE kind=? AND COALESCE(channel_id,0)=? AND created_at>?",
                      (kind, cid or 0, int(time.time()) - XPAY_ALERT_DEDUP_SEC))
        if dup:
            return False
        c.execute("INSERT INTO pay_alerts(level,kind,channel_id,message,created_at) VALUES(?,?,?,?,?)",
                  (level, kind, cid, message, int(time.time())))
        c.commit()
    finally:
        if own:
            c.close()
    log.warning("XPAY ALERT [%s] %s ch=%s %s", level, kind, cid, message)
    if XPAY_ALERT_WEBHOOK:
        _xp_thr.Thread(target=_xp_webhook_send, args=("[Eternium支付][%s] %s" % (level, message),), daemon=True).start()
    return True


# ---- channels ----
def _xp_prov(ch):
    return XPAY_PROVIDERS.get((ch or {}).get("provider") or "")


def _xp_usable(ch, need_enabled=True):
    """Known provider, pid + api_base, every required config field filled (and enabled)."""
    prov = _xp_prov(ch)
    if not prov or not ch["api_base"] or not ch["pid"] or not (ch["enabled"] or not need_enabled):
        return False
    cfg = ch["cfg"] if "cfg" in ch else _xp_row(ch)["cfg"]
    return all(cfg.get(f["key"]) for f in prov.fields if f.get("required"))


def _xp_types(ch):
    """Pay types the channel offers: ticked in the admin, done by the platform, with a platform code."""
    prov = _xp_prov(ch)
    if not prov:
        return []
    ch = ch if "cfg" in ch else _xp_row(ch)
    return [t.strip() for t in (ch["types"] or "").split(",")
            if t.strip() in XPAY_TYPES and prov.type_code(ch, t.strip()) is not None]


def _xp_ips_list(text):
    return [x for x in _re.split(r"[\s,;]+", str(text or "")) if x]


def _xp_ips_norm(text):
    out = []
    for x in _xp_ips_list(text):
        try:
            out.append(str(_xp_ipa.ip_network(x, strict=False)) if "/" in x else str(_xp_ipa.ip_address(x)))
        except ValueError:
            raise ValueError("回调 IP 格式不对: %s" % x)
    return ",".join(dict.fromkeys(out))


def _xp_notify_ips(ch):
    """Allowed notify source IPs / networks of this channel; empty = env XPAY_NOTIFY_IPS; both empty = any."""
    return _xp_ips_list(ch.get("notify_ips")) or sorted(XPAY_NOTIFY_IPS)


def _xp_ip_allowed(ip, allow):
    try:
        a = _xp_ipa.ip_address(ip)
    except ValueError:
        return False
    for x in allow:
        try:
            if a in _xp_ipa.ip_network(x, strict=False):
                return True
        except ValueError:
            continue
    return False


def _xp_fits(ch, amount):
    return not ((ch["min_amount"] or 0) > 0 and amount < ch["min_amount"]) and \
        not ((ch["max_amount"] or 0) > 0 and amount > ch["max_amount"])


def xpay_options(c, amount=None):
    """What the pay page shows: one entry per (enabled channel, pay type), in admin sort order."""
    out = []
    for r in c.execute("SELECT * FROM pay_channels WHERE enabled=1 ORDER BY sort, id").fetchall():
        ch = _xp_row(r)
        if not _xp_usable(ch) or (amount is not None and not _xp_fits(ch, amount)):
            continue
        for t in _xp_types(ch):
            label = XPAY_TYPES[t] + (" · " + ch["label"] if ch["label"] else "")
            out.append({"channel_id": ch["id"], "type": t, "label": label})
    return out


def _xp_healthcheck(c, ch):
    """Manual check from the admin (provider.health); only recorded, never switches anything.
    Returns (ok, message)."""
    t0 = time.time()
    try:
        info = _xp_prov(ch).health(ch)
        ok, err = True, ""
    except Exception as ex:
        ok, err, info = False, _xp_errstr(ex), ""
    _xp_attempt(c, "", ch["id"], "check", ok, err or str(info or "")[:200], (time.time() - t0) * 1000)
    c.execute("UPDATE pay_channels SET last_check_at=?, last_check_ok=?%s WHERE id=?" % ("" if ok else ", last_error=?"),
              (int(time.time()), 1 if ok else 0) + (() if ok else ("check: " + err[:280],)) + (ch["id"],))
    c.commit()
    return ok, err or info


def xpay_create_sync(order_id, cid, ptype, amount, title, client_ip, admin_test=False):
    """Create the platform order on the channel the player picked (admin_test: disabled / limits ok)."""
    c = _xp_db()
    try:
        ch = _xp_channel(c, cid)
        if not _xp_usable(ch, not admin_test) or ptype not in _xp_types(ch) or \
                (not admin_test and not _xp_fits(ch, amount)):
            return {"ok": False, "error": "该支付通道不可用,请换一个"}
        name = XPAY_ITEM_NAME.format(title=title or "游戏充值", order=order_id)[:40]
        row = _xp_one(c, "SELECT uuid FROM pay_orders WHERE order_id=?", (order_id,))
        o = {"order_id": order_id, "type": ptype, "amount": amount, "name": name, "client_ip": client_ip,
             "uuid": (row[0] if row else "") or ""}
        t0 = time.time()
        try:
            res = _xp_prov(ch).create(ch, o)
        except Exception as ex:
            err = _xp_errstr(ex)
            now = int(time.time())
            _xp_attempt(c, order_id, ch["id"], "create", False, err, (now - t0) * 1000)
            c.execute("UPDATE pay_orders SET channel_id=?, pay_type=?, note=? WHERE order_id=?",
                      (ch["id"], ptype, "create failed: " + err[:200], order_id))
            c.execute("UPDATE pay_channels SET last_error=?, last_fail_at=? WHERE id=?", (err[:300], now, ch["id"]))
            c.commit()
            log.warning("XPAY create order=%s ch=%s type=%s FAIL %s", order_id, ch["id"], ptype, err)
            xpay_alert("error", "create_failed", ch["id"], "通道 %s(#%s) 下单失败:%s" % (ch["name"], ch["id"], err), c)
            return {"ok": False, "error": "支付通道暂时不可用,请换一个通道或稍后再试"}
        _xp_attempt(c, order_id, ch["id"], "create", True, "", (time.time() - t0) * 1000)
        c.execute("UPDATE pay_orders SET channel_id=?, pay_type=?, trade_no=?, pay_url=?, client_ip=? WHERE order_id=?",
                  (ch["id"], ptype, res["trade_no"], res["pay_info"][:2000], client_ip, order_id))
        c.execute("UPDATE pay_channels SET last_ok_at=? WHERE id=?", (int(time.time()), ch["id"]))
        c.commit()
        open_url = xpay_open_url(ch, res["pay_type"], res["pay_info"])
        log.info("XPAY create order=%s ch=%s type=%s amount=%s trade_no=%s%s", order_id, ch["id"], ptype, amount,
                 res["trade_no"], " (open in browser)" if open_url != res["pay_info"] else "")
        return {"ok": True, "channel_id": ch["id"], "pay_type": res["pay_type"],
                "pay_info": res["pay_info"] if admin_test else open_url, "open_url": open_url, "trade_no": res["trade_no"]}
    finally:
        c.close()


# ---- paid confirmation (notify / return / query) ----
def _xp_cents(v):
    return int(round(float(v) * 100))


def _xp_confirm(c, ch, order_id, money, ptype, trade_no, api_trade_no, how):
    """Checks shared by notify and query. Returns (verdict, acked)."""
    row = _xp_one(c, "SELECT * FROM pay_orders WHERE order_id=?", (order_id,))
    if not row:
        return "order not found", False
    try:
        if _xp_cents(money) != _xp_cents(row["amount"]):
            xpay_alert("error", "amount_mismatch", ch["id"], "订单 %s 金额不一致:平台 %s,订单 %s(%s)"
                       % (order_id, money, row["amount"], how), c)
            return "amount mismatch %s != %s" % (money, row["amount"]), False
    except (TypeError, ValueError):
        return "bad money %r" % money, False
    if row["status"] in ("paid", "delivered"):
        return "already %s" % row["status"], True
    if row["status"] != "created":
        return "status %s" % row["status"], False
    if row["channel_id"] and int(row["channel_id"]) != int(ch["id"]):
        log.warning("XPAY order=%s paid on channel %s but created on %s", order_id, ch["id"], row["channel_id"])
    if not pay_mark_paid(order_id, ptype or row["pay_type"] or ch["provider"], trade_no or row["trade_no"] or ""):
        return "mark_paid failed", False
    # === 推广返现 hook ===
    for _hook in XPAY_PAID_HOOKS:
        try:
            _hook(order_id, DB)
        except Exception as _ex:
            log.warning("XPAY paid hook %s failed: %s", getattr(_hook, "__name__", _hook), _ex)
    now = int(time.time())
    c.execute("UPDATE pay_orders SET channel_id=?, api_trade_no=?, paid_amount=?, notify_at=COALESCE(notify_at, ?) "
              "WHERE order_id=?", (ch["id"], api_trade_no or "", float(money), now if how != "query" else None, order_id))
    c.execute("UPDATE pay_channels SET last_ok_at=? WHERE id=?", (now, ch["id"]))
    c.commit()
    log.info("XPAY paid order=%s ch=%s money=%s trade_no=%s via %s", order_id, ch["id"], money, trade_no, how)
    return "paid via %s" % how, True


def xpay_handle_notify(channel_id, params, ip, source="notify", method=None):
    """Platform async notify (or signed return_url params). Returns (verdict, acked)."""
    c = _xp_db()
    try:
        ch = _xp_channel(c, channel_id)
        prov = _xp_prov(ch)
        order_id = prov.notify_order_id(params) if prov else ""
        verdict, ok = _xp_notify_inner(c, ch, channel_id, params, ip, order_id, source, method)
        c.execute("INSERT INTO pay_notify_log(channel_id,order_id,source,ip,params,verdict,created_at) VALUES(?,?,?,?,?,?,?)",
                  (str(channel_id), order_id, source, ip, json.dumps(params, ensure_ascii=False)[:4000], verdict, int(time.time())))
        c.commit()
        log.info("XPAY %s ch=%s ip=%s order=%s -> %s (%s)", source, channel_id, ip, order_id, "ok" if ok else "fail", verdict)
        return verdict, ok
    finally:
        c.close()


def xpay_notify_reply(channel_id, ok):
    """Text the platform expects back (星支付 success, 启航 OK, ...)."""
    c = _xp_db()
    try:
        prov = _xp_prov(_xp_channel(c, channel_id))
    finally:
        c.close()
    if not prov:
        return "fail"
    return prov.notify_ok if ok else prov.notify_fail


def _xp_notify_inner(c, ch, channel_id, params, ip, order_id, source, method):
    prov = _xp_prov(ch)
    if not ch or not prov:
        return "unknown channel", False
    if source == "notify":
        allow = _xp_notify_ips(ch)
        if allow and not _xp_ip_allowed(ip, allow):
            xpay_alert("warn", "bad_ip", ch["id"], "通道 %s(#%s) 收到白名单外 IP %s 的回调,已拒绝" % (ch["name"], ch["id"], ip), c)
            return "source ip %s not allowed" % ip, False
        if method and method not in prov.notify_methods:
            return "method %s not accepted" % method, False
    if not _xp_usable(ch, need_enabled=False):
        return "channel config incomplete", False
    try:
        n = prov.notify(ch, params)
    except Exception as ex:
        n = {"sign_ok": False}
        log.warning("XPAY verify error ch=%s %s", channel_id, ex)
    if not n.get("sign_ok"):
        if source == "notify":
            xpay_alert("warn", "bad_sign", ch["id"], "通道 %s(#%s) 收到验签失败的回调(来源 %s),检查密钥" % (ch["name"], ch["id"], ip), c)
        return "bad sign", False
    if not n.get("merchant_ok"):
        return "pid mismatch", False
    if not n.get("paid"):
        return "%s ignored" % n.get("status"), True
    if not n.get("ref_ok", True):
        return "param mismatch", False
    return _xp_confirm(c, ch, order_id, n.get("money"), n.get("type"), n.get("trade_no"), n.get("api_trade_no"), source)


def xpay_platform_query(ch, order_id):
    """provider.query + the trust checks (signature, order / merchant match). No side effects.
    -> (result, verdict, trusted_paid)."""
    r = _xp_prov(ch).query(ch, order_id)
    verdict = "platform state=%s%s" % (r["state"], "" if r.get("raw_status") in (None, "") else " (%s)" % r["raw_status"])
    if r["state"] != "paid":
        return r, verdict, False
    if XPAY_QUERY_REQUIRE_SIGN and not r.get("signed"):
        return r, "paid but response unsigned (XPAY_QUERY_REQUIRE_SIGN=1)", False
    if str(r.get("order_id") or order_id) != order_id or not r.get("merchant_ok", True):
        return r, "query result does not match order", False
    return r, verdict, True


def xpay_query_order(order_id, how="query"):
    """Ask the platform about an unpaid order; marks it paid when the platform says so."""
    c = _xp_db()
    try:
        row = _xp_one(c, "SELECT * FROM pay_orders WHERE order_id=?", (order_id,))
        if not row:
            return {"ok": False, "msg": "order not found"}
        if row["status"] != "created" or not row["channel_id"]:
            return {"ok": True, "status": row["status"], "msg": "nothing to query"}
        ch = _xp_channel(c, row["channel_id"])
        if not _xp_usable(ch, need_enabled=False):
            return {"ok": False, "msg": "channel missing"}
        c.execute("UPDATE pay_orders SET query_at=?, query_n=COALESCE(query_n,0)+1 WHERE order_id=?",
                  (int(time.time()), order_id))
        c.commit()
        t0 = time.time()
        try:
            r, verdict, paid = xpay_platform_query(ch, order_id)
        except Exception as ex:
            _xp_attempt(c, order_id, ch["id"], "query", False, _xp_errstr(ex), (time.time() - t0) * 1000)
            c.commit()
            return {"ok": False, "msg": _xp_errstr(ex)}
        _xp_attempt(c, order_id, ch["id"], "query", r.get("ok"), r.get("msg") or "", (time.time() - t0) * 1000)
        c.commit()
        if paid:
            verdict, _ = _xp_confirm(c, ch, order_id, r.get("money"), r.get("type"), r.get("trade_no"),
                                     r.get("api_trade_no"), how)
        log.info("XPAY query order=%s ch=%s via %s -> %s", order_id, ch["id"], how, verdict)
        st = _xp_one(c, "SELECT status FROM pay_orders WHERE order_id=?", (order_id,))[0]
        return {"ok": True, "status": st, "msg": verdict, "platform_state": r["state"]}
    finally:
        c.close()


# ---- background: reconciliation of unpaid orders (lost notifies) ----
_XP_BG = {"started": False, "recon_at": 0, "lock": _xp_thr.Lock()}


def xpay_tick(force=False):
    """One round of background work; also callable from tests / admin."""
    if not _XP_BG["lock"].acquire(blocking=False):
        return {"skipped": True}
    try:
        now = time.time()
        done = {"queried": []}
        if force or now - _XP_BG["recon_at"] >= XPAY_RECON_MIN * 60:
            _XP_BG["recon_at"] = now
            c = _xp_db()
            try:
                rows = c.execute("SELECT order_id FROM pay_orders WHERE status='created' AND channel_id IS NOT NULL "
                                 "AND (COALESCE(trade_no,'')!='' OR COALESCE(pay_url,'')!='') AND created_at>=? AND COALESCE(query_at,0)<=? "
                                 "ORDER BY created_at LIMIT 50",
                                 (int(now - XPAY_RECON_WINDOW_MIN * 60), int(now if force else now - 60))).fetchall()
            finally:
                c.close()
            for (oid_,) in rows:
                done["queried"].append((oid_, xpay_query_order(oid_, "recon").get("status")))
        return done
    finally:
        _XP_BG["lock"].release()


def _xp_bg_loop():
    time.sleep(5)
    while True:
        try:
            xpay_tick()
        except Exception as ex:
            log.warning("XPAY tick error: %s", ex)
        time.sleep(XPAY_TICK_SEC)


def xpay_start_bg():
    if XPAY_BG and not _XP_BG["started"]:
        _XP_BG["started"] = True
        _xp_thr.Thread(target=_xp_bg_loop, name="xpay-bg", daemon=True).start()
        log.info("XPAY background thread started (tick %ss)", XPAY_TICK_SEC)


# ---- player endpoints ----
def _xp_client_ip(request):
    ip = ""
    if XPAY_TRUST_XFF:
        ip = (request.headers.get("x-forwarded-for") or "").split(",")[0].strip()
    ip = ip or (request.client.host if request.client else "")
    try:
        _xp_ipa.ip_address(ip)
        return ip
    except ValueError:
        return "127.0.0.1"


_XP_SETTING_KEYS = ("test_uuids", "test_amount", "simulate")


def xpay_setting(key, default=""):
    c = _xp_db()
    try:
        r = _xp_one(c, "SELECT v FROM pay_settings WHERE k=?", (key,))
    finally:
        c.close()
    return r[0] if r and r[0] is not None else default


def xpay_test_uuids():
    return PAY_TEST_UUIDS | {s.strip() for s in _re.split(r"[\s,]+", xpay_setting("test_uuids")) if s.strip()}


def xpay_test_amount():
    try:
        return float(xpay_setting("test_amount") or PAY_TEST_AMOUNT)
    except ValueError:
        return PAY_TEST_AMOUNT


def xpay_simulate_on():
    v = xpay_setting("simulate")
    return v == "1" if v in ("0", "1") else PAY_ALLOW_SIMULATE


def xpay_amount_for(sku, payload):
    """(amount, is_test) a player pays for sku: test accounts pay test_amount."""
    if _xp_payload_uuid(payload) in xpay_test_uuids():
        return xpay_test_amount(), True
    return float(PAY_PRODUCTS[sku][0]), False


def _xp_payload_uuid(payload):
    try:
        return str((json.loads(payload) if payload else {}).get("UUID") or "")
    except Exception:
        return ""


XPAY_ORDER_HOOKS = []   # fn(order_id, uuid, sku, extra) after an order row is inserted (add_anchor.py)
XPAY_PAID_HOOKS = []   # fn(order_id, db_path) after pay_mark_paid succeeds


def xpay_new_order(sku, payload, test=False, amount=None, extra=None):
    uuid, payload_id = "", ""
    try:
        pj = json.loads(payload) if payload else {}
        uuid = str(pj.get("UUID") or "")
        payload_id = str(pj.get("payloadID") or "")
    except Exception:
        pass
    order_id = "PS%d%s" % (int(time.time()), secrets.token_hex(4).upper())
    title = sku
    if amount is None:
        title = PAY_PRODUCTS[sku][1]
        amount, test = xpay_amount_for(sku, payload)
    c = _xp_db()
    c.execute("INSERT INTO pay_orders(order_id, sku, uuid, payload_id, amount, status, created_at, test) "
              "VALUES(?,?,?,?,?,'created',?,?)", (order_id, sku, uuid, payload_id, amount, int(time.time()), 1 if test else 0))
    c.commit()
    c.close()
    log.info("PAY create order=%s sku=%s amount=%s uuid=%s%s", order_id, sku, amount, uuid, " TEST" if test else "")
    for hook in XPAY_ORDER_HOOKS:
        try:
            hook(order_id, uuid, sku, extra or {})
        except Exception as ex:
            log.warning("XPAY order hook %s failed: %s", getattr(hook, "__name__", hook), ex)
    return order_id, float(amount), title


async def xpay_api_create(request: Request):
    body = await _pay_json(request)
    sku = str(body.get("sku") or "")
    ptype = str(body.get("type") or "")
    if sku not in PAY_PRODUCTS:
        return JSONResponse({"ok": False, "error": "unknown sku"}, status_code=400)
    if ptype and ptype not in XPAY_TYPES:
        return JSONResponse({"ok": False, "error": "unknown pay type"}, status_code=400)
    cid = body.get("channel_id")
    if ptype and not cid:
        c = _xp_db()
        try:
            amt, _ = xpay_amount_for(sku, str(body.get("payload") or ""))
            ids = {o["channel_id"] for o in xpay_options(c, amt) if o["type"] == ptype}
        finally:
            c.close()
        if len(ids) != 1:
            return JSONResponse({"ok": False, "error": "请选择支付通道"}, status_code=400)
        cid = ids.pop()
    order_id, amount, title = xpay_new_order(sku, str(body.get("payload") or ""), extra={"a": str(body.get("a") or "")})
    if not ptype:
        return JSONResponse({"ok": True, "order_id": order_id, "amount": amount})
    r = await _xp_pool(xpay_create_sync, order_id, cid, ptype, amount, title, _xp_client_ip(request))
    if not r["ok"]:
        return JSONResponse({"ok": False, "order_id": order_id, "error": r["error"]}, status_code=503)
    return JSONResponse({"ok": True, "order_id": order_id, "amount": amount, "pay_type": r["pay_type"],
                         "pay_info": r["pay_info"]})


async def xpay_api_channels(sku: str = "", payload: str = ""):
    amount = None
    if sku:
        if sku not in PAY_PRODUCTS:
            return JSONResponse({"ok": False, "error": "unknown sku"}, status_code=400)
        amount, _ = xpay_amount_for(sku, payload)
    c = _xp_db()
    try:
        opts = xpay_options(c, amount)
    finally:
        c.close()
    return JSONResponse({"ok": True, "amount": amount, "options": opts, "simulate": xpay_simulate_on()})


async def xpay_api_pending(sku: str = "", payload: str = ""):
    uuid = _xp_payload_uuid(payload)
    if not sku or not uuid:
        return JSONResponse({"ok": True, "order_id": None})
    c = _xp_db()
    try:
        r = _xp_one(c, "SELECT order_id, amount, paid_at FROM pay_orders WHERE uuid=? AND sku=? AND status='paid' "
                       "AND paid_at>=? ORDER BY paid_at DESC LIMIT 1", (uuid, sku, int(time.time()) - 7 * 86400))
    finally:
        c.close()
    if r:
        log.info("XPAY pending paid order=%s uuid=%s sku=%s offered again", r[0], uuid, sku)
    return JSONResponse({"ok": True, "order_id": r[0] if r else None, "amount": r[1] if r else None})


async def xpay_api_simulate(request: Request):
    if not xpay_simulate_on():
        return JSONResponse({"ok": False, "error": "simulate disabled"}, status_code=403)
    body = await _pay_json(request)
    order_id = str(body.get("order_id") or "")
    if not pay_mark_paid(order_id, "simulate"):
        return JSONResponse({"ok": False, "error": "order not payable"}, status_code=400)
    # === 推广返现 hook ===
    for _hook in XPAY_PAID_HOOKS:
        try:
            _hook(order_id, DB)
        except Exception as _ex:
            log.warning("XPAY paid hook %s failed: %s", getattr(_hook, "__name__", _hook), _ex)
    return JSONResponse({"ok": True})


async def xpay_api_status(order_id: str = ""):
    c = _xp_db()
    row = _xp_one(c, "SELECT * FROM pay_orders WHERE order_id=?", (order_id,))
    c.close()
    if row and row["status"] == "created" and row["channel_id"] and \
            time.time() - (row["created_at"] or 0) < XPAY_RECON_WINDOW_MIN * 60 * 4 and \
            time.time() - (row["query_at"] or 0) >= 5:
        await _xp_pool(xpay_query_order, order_id, "status")
        c = _xp_db()
        row = _xp_one(c, "SELECT * FROM pay_orders WHERE order_id=?", (order_id,))
        c.close()
    if not row:
        return JSONResponse({"ok": False, "status": None})
    return JSONResponse({"ok": True, "status": row["status"], "sku": row["sku"], "amount": row["amount"]})


async def _xp_params(request):
    p = dict(request.query_params)
    if request.method == "POST":
        try:
            raw = (await request.body()).decode("utf-8", "replace")
            if "json" in (request.headers.get("content-type") or "") or raw.lstrip().startswith("{"):
                j = json.loads(raw)
                p.update({str(k): v if isinstance(v, str) else json.dumps(v) if isinstance(v, (dict, list)) else str(v)
                          for k, v in j.items() if v is not None})
            else:
                p.update({k: v[0] for k, v in urllib.parse.parse_qs(raw, keep_blank_values=True).items()})
        except Exception:
            pass
    return p


async def xpay_notify(channel_id: str, request: Request):
    ip = request.client.host if request.client else ""
    verdict, ok = await _xp_pool(xpay_handle_notify, channel_id, await _xp_params(request), ip, "notify", request.method)
    return PlainTextResponse(await _xp_pool(xpay_notify_reply, channel_id, ok))


_XP_RETURN_PAGE = """<!DOCTYPE html><html lang="zh-CN"><head><meta charset="utf-8">
<meta name="viewport" content="width=device-width,initial-scale=1,maximum-scale=1,user-scalable=no"><title>支付结果</title>
<style>*{box-sizing:border-box;margin:0;padding:0}body{font-family:-apple-system,Roboto,sans-serif;color:#fff;min-height:100vh;
background:linear-gradient(135deg,#1a1a2e,#16213e 50%,#0f3460);display:flex;justify-content:center;padding:20px}
.card{background:rgba(255,255,255,.08);border:1px solid rgba(255,255,255,.15);border-radius:16px;padding:24px;width:100%;max-width:400px;margin-top:20px;text-align:center}
h2{font-size:20px;margin:8px 0 10px}p{color:rgba(255,255,255,.65);font-size:14px;margin-bottom:18px;line-height:1.6}
.sp{width:36px;height:36px;border:3px solid rgba(255,255,255,.2);border-top-color:#e2b550;border-radius:50%;animation:s .8s linear infinite;margin:6px auto}
@keyframes s{to{transform:rotate(360deg)}}button{display:block;width:100%;padding:14px;border:none;border-radius:12px;font-size:16px;margin-top:10px}
.a{background:linear-gradient(135deg,#e2b550,#f0d38a);color:#1a1a2e;font-weight:700}.b{background:rgba(255,255,255,.12);color:#fff}
.c{background:transparent;color:rgba(255,255,255,.5);font-size:14px}.ok{color:#07c160}.no{color:#ff4d4f}small{color:rgba(255,255,255,.35)}</style></head>
<body><div class="card"><div class="sp" id="sp"></div><h2 id="t">正在确认支付结果…</h2>
<p id="d">完成付款后会自动返回游戏。<br>如果还没付款,可以重新选择支付方式。</p>
<button class="a" id="b1" onclick="poll(true)">我已完成支付</button>
<button class="b" id="b2" onclick="again()">重新选择支付方式</button>
<button class="c" id="b3" onclick="quit()">取消并返回游戏</button><br><small id="o"></small></div><script>
var q=new URLSearchParams(location.search),o=q.get("order")||q.get("out_trade_no")||q.get("orderid")||
decodeURIComponent((location.pathname.split("/pay/return/")[1]||"").split("/")[0]),last={};
try{last=JSON.parse(localStorage.getItem("xp_last")||"{}")}catch(e){}
document.getElementById("o").textContent=o?"订单 "+o:"";var n=0,done=false,timer=null;
function $(i){return document.getElementById(i)}
function bridge(){return typeof PrivSrvBridge!=="undefined"?PrivSrvBridge:null}
function poll(now){if(done)return;if(timer)clearTimeout(timer);
fetch("/pay/api/status?order_id="+encodeURIComponent(o)).then(function(r){return r.json()}).then(function(j){
if(j.status==="paid"||j.status==="delivered"){done=true;$("sp").style.display="none";$("t").textContent="支付成功";$("t").className="ok";
$("d").textContent="正在返回游戏…";$("b1").style.display=$("b2").style.display=$("b3").style.display="none";
try{localStorage.removeItem("xp_last")}catch(e){}var b=bridge();if(b)b.onPaymentSuccess(j.sku,o);return}
if(now){$("d").innerHTML="还没有查到付款结果。<br>如果刚付完款,请稍等几秒再点一次。"}
if(++n<300)timer=setTimeout(poll,2000);else{$("sp").style.display="none";$("t").textContent="暂未确认到付款";
$("d").innerHTML="如果已经付款,请把订单号发给客服处理。"}}).catch(function(){if(++n<300)timer=setTimeout(poll,3000)})}
function again(){var b=bridge();if(b&&b.setOrder)b.setOrder("");
if(last.sku){location.href="/pay?sku="+encodeURIComponent(last.sku)+"&payload="+encodeURIComponent(last.payload||"")+(last.a?"&a="+encodeURIComponent(last.a):"")}else{history.back()}}
function quit(){var b=bridge();if(b)b.onPaymentCancel();else{$("t").textContent="已取消"}}
poll(false);</script></body></html>"""


async def xpay_return(request: Request, order_id: str = ""):
    """return_url page (/pay/return?order= or /pay/return/<order>). Signed result params on it are checked like a
    notify (the provider says which param carries the order id)."""
    p = await _xp_params(request)
    oid_ = str(order_id or p.get("order") or p.get("out_trade_no") or p.get("orderid") or "")
    if p.get("sign") and oid_:
        c = _xp_db()
        row = _xp_one(c, "SELECT channel_id FROM pay_orders WHERE order_id=?", (oid_,))
        ch = _xp_channel(c, row[0]) if row and row[0] else None
        c.close()
        prov = _xp_prov(ch)
        sig = {k: v for k, v in p.items() if k != "order"}
        if prov and prov.return_order_id(sig) == oid_:
            ip = request.client.host if request.client else ""
            await _xp_pool(xpay_handle_notify, str(ch["id"]), sig, ip, "return")
    log.info("XPAY return page order=%s", oid_)
    return HTMLResponse(_XP_RETURN_PAGE)


async def xpay_return_path(order_id: str, request: Request):
    return await xpay_return(request, order_id)


# ---- admin JSON API ----
def _xp_ch_public(c, ch):
    """Channel for the admin: secrets replaced by fingerprints (config_public)."""
    d = {k: ch.get(k) for k in _XP_CH_COLS}
    prov, cfg = _xp_prov(ch), ch.get("cfg") or {}
    pub = {}
    for f in (prov.fields if prov else ()):
        v = cfg.get(f["key"])
        pub[f["key"]] = (prov.fp(f["key"], v) if v else "") if f["kind"] == "secret" else v
    d["config_public"] = pub
    d["provider_name"] = prov.name if prov else ch.get("provider")
    d["usable"] = _xp_usable(ch, need_enabled=False)
    d["notify_ips_effective"] = _xp_notify_ips(ch)
    d["notify_methods"] = list(prov.notify_methods) if prov else []
    d["notify_reply"] = prov.notify_ok if prov else ""
    if ch.get("provider") in ("xingpay", "epay2"):
        d["merchant_key_fp"] = pub.get("merchant_private_key", "")
        d["platform_key_fp"] = pub.get("platform_public_key", "")
    d["paid_today"] = _xp_paid_today(c, ch["id"])
    d["notify_url"] = "%s/pay/notify/%s" % (XPAY_PUBLIC_BASE, ch["id"])
    return d


def _xp_unauth():
    return JSONResponse({"ok": False, "msg": "未登录"}, status_code=401)


async def xpay_admin_channels(request: Request):
    if not _admin_ok(request):
        return _xp_unauth()
    c = _xp_db()
    try:
        rows = [_xp_ch_public(c, _xp_row(r)) for r in c.execute("SELECT * FROM pay_channels ORDER BY sort, id").fetchall()]
    finally:
        c.close()
    return JSONResponse({"ok": True, "channels": rows, "providers": sorted(XPAY_PROVIDERS), "types": XPAY_TYPES})


async def xpay_admin_providers(request: Request):
    """Field definitions for the channel form (one entry per adapter)."""
    if not _admin_ok(request):
        return _xp_unauth()
    return JSONResponse({"ok": True, "providers": [p.public() for p in XPAY_PROVIDERS.values()], "types": XPAY_TYPES,
                         "open_modes": XPAY_OPEN_MODES, "public_base": XPAY_PUBLIC_BASE})


def _xp_typemap_norm(v):
    """{'wxpay': '201'} or 'wxpay:201,alipay:202' -> {'wxpay': '201', ...} (empty codes dropped)."""
    if isinstance(v, str):
        v = dict(part.split(":", 1) for part in v.replace(";", ",").split(",") if ":" in part)
    if not isinstance(v, dict):
        raise ValueError("编码映射格式 wxpay:201")
    return {str(k).strip(): str(x).strip() for k, x in v.items() if str(x or "").strip()}


async def xpay_admin_channel_save(request: Request):
    if not _admin_ok(request):
        return _xp_unauth()
    b = await _pay_json(request)
    f = {}
    try:
        for k in ("name", "label", "provider", "api_base", "pid", "types", "note"):
            if k in b:
                f[k] = str(b[k] or "").strip()
        for k in ("sort", "enabled"):
            if k in b:
                f[k] = int(b[k] or 0)
        if "fees" in b:
            f["fees"] = xpay_fees_norm(b["fees"])
        for k in ("min_amount", "max_amount"):
            if k in b:
                f[k] = float(b[k] or 0)
        if "notify_ips" in b:
            f["notify_ips"] = _xp_ips_norm(b["notify_ips"])
        if "open_mode" in b:
            f["open_mode"] = str(b["open_mode"] or "auto")
            if f["open_mode"] not in XPAY_OPEN_MODES:
                raise ValueError("open_mode 只能是 %s" % "/".join(XPAY_OPEN_MODES))
    except (ValueError, XpayError) as ex:
        return JSONResponse({"ok": False, "msg": "参数错误: %s" % ex}, status_code=400)
    if "provider" in f and f["provider"] not in XPAY_PROVIDERS:
        return JSONResponse({"ok": False, "msg": "未知 provider"}, status_code=400)
    if "api_base" in f and f["api_base"] and not f["api_base"].startswith(("https://", "http://")):
        return JSONResponse({"ok": False, "msg": "api_base 必须以 http(s):// 开头"}, status_code=400)
    now = int(time.time())
    c = _xp_db()
    try:
        cid = b.get("id")
        old = _xp_channel(c, cid) if cid else None
        if cid and not old:
            return JSONResponse({"ok": False, "msg": "通道不存在"}, status_code=404)
        prov = XPAY_PROVIDERS[f.get("provider") or (old["provider"] if old else "xingpay")]
        cfg = dict(old["cfg"]) if old and old["provider"] == prov.code else {}
        incoming = dict(b["config"]) if isinstance(b.get("config"), dict) else {}
        for k in _XP_LEGACY_KEYS:            # top-level keys of the old admin page / scripts
            if k in b and k not in incoming:
                incoming[k] = b[k]
        changed = set()
        try:
            for fd in prov.fields:
                k = fd["key"]
                if k not in incoming:
                    if k not in cfg and fd.get("default") is not None:
                        cfg[k] = fd["default"]
                    continue
                if fd["kind"] == "secret":
                    v = str(incoming[k] or "").strip()
                    if not v:
                        continue                 # write-only: empty = keep
                elif fd["kind"] == "typemap":
                    v = _xp_typemap_norm(incoming[k])
                else:
                    v = str(incoming[k] or "").strip()
                cfg[k] = v
                changed.add(k)
            prov.validate(cfg, changed)
            if "api_base" in f:
                f["api_base"] = prov.normalize_api_base(f["api_base"])
            if "types" in f:
                ts = [t.strip() for t in f["types"].split(",") if t.strip()]
                if not ts or any(t not in XPAY_TYPES for t in ts):
                    raise ValueError("types 只能是 %s" % ",".join(XPAY_TYPES))
                bad = [t for t in ts if prov.type_code({"cfg": cfg}, t) is None]
                if bad:
                    raise ValueError("%s 不支持 / 没有填平台编码: %s" % (prov.name, ",".join(bad)))
                f["types"] = ",".join(ts)
        except (ValueError, XpayError) as ex:
            return JSONResponse({"ok": False, "msg": "参数错误: %s" % ex}, status_code=400)
        if changed or not old or "provider" in f:
            f["config"] = json.dumps(cfg, ensure_ascii=False)
            if prov.code in ("xingpay", "epay2"):    # old add_xpay versions read these columns (rollback)
                for k in _XP_LEGACY_KEYS:
                    if k in changed:
                        f[k] = cfg[k]
        if old:
            if f:
                f["updated_at"] = now
                c.execute("UPDATE pay_channels SET %s WHERE id=?" % ",".join("%s=?" % k for k in f),
                          list(f.values()) + [int(cid)])
        else:
            f.setdefault("provider", prov.code)
            f.setdefault("api_base", prov.default_api_base)
            f.update({"created_at": now, "updated_at": now})
            cur = c.execute("INSERT INTO pay_channels(%s) VALUES(%s)" % (",".join(f), ",".join("?" * len(f))), list(f.values()))
            cid = cur.lastrowid
        c.commit()
        ch = _xp_ch_public(c, _xp_channel(c, cid))
    finally:
        c.close()
    log.info("XPAY admin channel save id=%s fields=%s config=%s", cid, sorted(k for k in f if "key" not in k and k != "config"),
             sorted(changed))
    return JSONResponse({"ok": True, "channel": ch})


async def xpay_admin_channel_action(cid: str, action: str, request: Request):
    if not _admin_ok(request):
        return _xp_unauth()
    c = _xp_db()
    try:
        ch = _xp_channel(c, cid)
        if not ch:
            return JSONResponse({"ok": False, "msg": "通道不存在"}, status_code=404)
        if action == "delete":
            c.execute("DELETE FROM pay_channels WHERE id=?", (ch["id"],))
            c.commit()
            log.info("XPAY admin channel delete id=%s", ch["id"])
            return JSONResponse({"ok": True})
    finally:
        c.close()
    if action == "check":
        if not _xp_usable(ch, need_enabled=False):
            return JSONResponse({"ok": False, "msg": "通道配置不完整"}, status_code=400)
        return JSONResponse(await _xp_pool(_xp_check_sync, ch["id"]))
    if action == "test":
        b = await _pay_json(request)
        ptype = str(b.get("type") or "alipay")
        amount = float(b.get("amount") or 1)
        if ptype not in XPAY_TYPES or not (0 < amount <= 10):
            return JSONResponse({"ok": False, "msg": "测试单 type 须为 alipay/wxpay,金额 0~10"}, status_code=400)
        order_id, amount, _ = xpay_new_order(_XP_TEST_SKU, "", test=True, amount=amount)
        r = await _xp_pool(xpay_create_sync, order_id, int(cid), ptype, amount, "测试", _xp_client_ip(request), True)
        r.update({"order_id": order_id, "amount": amount})
        return JSONResponse(r)
    return JSONResponse({"ok": False, "msg": "unknown action"}, status_code=404)


def _xp_check_sync(cid):
    c = _xp_db()
    try:
        ok, err = _xp_healthcheck(c, _xp_channel(c, cid))
        return {"ok": ok, "msg": err or "正常", "channel": _xp_ch_public(c, _xp_channel(c, cid))}
    finally:
        c.close()


def xpay_order_filter(q):
    """Shared by the order list and CSV export: status, channel_id, pay_type, anchor ('-' = none),
    q (order / uuid / trade numbers), since / until (created_at), real=1 (real payments only), test=0|1."""
    where, args = [], []
    if q.get("status"):
        where.append("o.status=?"); args.append(q["status"])
    if q.get("channel_id"):
        where.append("o.channel_id=?"); args.append(int(q["channel_id"]))
    if q.get("pay_type"):
        where.append("o.pay_type=?"); args.append(q["pay_type"])
    if q.get("anchor") and _XP_HAS_ANCHOR():
        if q["anchor"] == "-":
            where.append("o.anchor IS NULL")
        else:
            where.append("o.anchor=?"); args.append(q["anchor"])
    if q.get("q"):
        where.append("(o.order_id LIKE ? OR o.uuid LIKE ? OR o.trade_no LIKE ? OR o.api_trade_no LIKE ?)")
        args += ["%" + q["q"] + "%"] * 4
    if q.get("since"):
        where.append("o.created_at>=?"); args.append(int(q["since"]))
    if q.get("until"):
        where.append("o.created_at<?"); args.append(int(q["until"]))
    if q.get("real") == "1":
        where.append("o.channel_id IS NOT NULL")
    if q.get("test") in ("0", "1"):
        where.append("COALESCE(o.test,0)=?"); args.append(int(q["test"]))
    return ("FROM pay_orders o LEFT JOIN pay_channels ch ON ch.id=o.channel_id" +
            (" WHERE " + " AND ".join(where) if where else "")), args


def _XP_HAS_ANCHOR():
    c = _xp_db()
    try:
        return "anchor" in {r[1] for r in c.execute("PRAGMA table_info(pay_orders)")}
    finally:
        c.close()


_XP_CSV_COLS = ("order_id", "created_at", "paid_at", "delivered_at", "status", "sku", "amount", "paid_amount", "uuid",
                "channel_id", "channel_name", "pay_type", "trade_no", "api_trade_no", "anchor", "anchor_pkg", "test", "note")


async def xpay_admin_orders_csv(request: Request):
    if not _admin_ok(request):
        return _xp_unauth()
    import csv as _csv, io as _io
    sql, args = xpay_order_filter(request.query_params)
    c = _xp_db()
    try:
        rows = [dict(r) for r in c.execute("SELECT o.*, ch.name AS channel_name " + sql +
                                           " ORDER BY o.created_at DESC LIMIT 100000", args).fetchall()]
    finally:
        c.close()
    buf = _io.StringIO()
    w = _csv.writer(buf)
    w.writerow(_XP_CSV_COLS)
    ts = lambda v: time.strftime("%Y-%m-%d %H:%M:%S", time.gmtime(v + 8 * 3600)) if v else ""   # UTC+8
    for r in rows:
        w.writerow([ts(r.get(k)) if k.endswith("_at") else ("" if r.get(k) is None else r.get(k)) for k in _XP_CSV_COLS])
    log.info("XPAY admin orders csv rows=%d", len(rows))
    return Response(content="\ufeff" + buf.getvalue(), media_type="text/csv; charset=utf-8",
                    headers={"Content-Disposition": "attachment; filename=orders_%s.csv" % time.strftime("%Y%m%d_%H%M")})


async def xpay_admin_order_deliver(order_id: str, request: Request):
    """Manual: paid -> delivered after the player got the goods another way (GM mail etc.)."""
    if not _admin_ok(request):
        return _xp_unauth()
    b = await _pay_json(request)
    note = ("manual: " + str(b.get("note") or "").strip())[:200]
    c = _xp_db()
    try:
        cur = c.execute("UPDATE pay_orders SET status='delivered', delivered_at=?, note=? WHERE order_id=? AND status='paid'",
                        (int(time.time()), note, order_id))
        c.commit()
    finally:
        c.close()
    log.info("XPAY admin deliver order=%s ok=%s %s", order_id, cur.rowcount == 1, note)
    if cur.rowcount != 1:
        return JSONResponse({"ok": False, "msg": "只有已付款未发货的订单可以手动标记"}, status_code=400)
    return JSONResponse({"ok": True})


async def xpay_admin_orders(request: Request):
    if not _admin_ok(request):
        return _xp_unauth()
    q = request.query_params
    sql, args = xpay_order_filter(q)
    limit = min(int(q.get("limit") or 50), 500)
    offset = int(q.get("offset") or 0)
    c = _xp_db()
    try:
        total = _xp_one(c, "SELECT COUNT(*) " + sql, args)[0]
        rows = [dict(r) for r in c.execute("SELECT o.*, ch.name AS channel_name " + sql +
                                           " ORDER BY o.created_at DESC LIMIT ? OFFSET ?", args + [limit, offset])]
    finally:
        c.close()
    for r in rows:
        r.pop("pay_url", None)
    return JSONResponse({"ok": True, "total": total, "orders": rows})


async def xpay_admin_order_query(order_id: str, request: Request):
    if not _admin_ok(request):
        return _xp_unauth()
    r = await _xp_pool(xpay_query_order, order_id, "admin")
    log.info("XPAY admin query order=%s -> %s", order_id, r)
    return JSONResponse(r)


async def xpay_admin_alerts(request: Request):
    if not _admin_ok(request):
        return _xp_unauth()
    show_all = request.query_params.get("all") == "1"
    c = _xp_db()
    try:
        rows = [dict(r) for r in c.execute("SELECT * FROM pay_alerts" + ("" if show_all else " WHERE acked=0") +
                                           " ORDER BY id DESC LIMIT 200")]
    finally:
        c.close()
    return JSONResponse({"ok": True, "alerts": rows})


async def xpay_admin_alerts_ack(request: Request):
    if not _admin_ok(request):
        return _xp_unauth()
    b = await _pay_json(request)
    c = _xp_db()
    try:
        if b.get("all"):
            c.execute("UPDATE pay_alerts SET acked=1 WHERE acked=0")
        else:
            for i in b.get("ids") or []:
                c.execute("UPDATE pay_alerts SET acked=1 WHERE id=?", (int(i),))
        c.commit()
    finally:
        c.close()
    return JSONResponse({"ok": True})


async def xpay_admin_summary(request: Request):
    if not _admin_ok(request):
        return _xp_unauth()
    c = _xp_db()
    try:
        d0 = _xp_day_start()
        today = _xp_one(c, "SELECT COUNT(*), SUM(CASE WHEN status IN ('paid','delivered') THEN 1 ELSE 0 END), "
                        "COALESCE(SUM(CASE WHEN status IN ('paid','delivered') THEN COALESCE(paid_amount,amount) END),0) "
                        "FROM pay_orders WHERE created_at>=? AND COALESCE(test,0)=0", (d0,))
        stuck = _xp_one(c, "SELECT COUNT(*) FROM pay_orders WHERE status='paid' AND paid_at<?",
                        (int(time.time()) - 600,))[0]
        alerts = _xp_one(c, "SELECT COUNT(*), SUM(CASE WHEN level='error' THEN 1 ELSE 0 END) FROM pay_alerts WHERE acked=0")
        chans = [{"id": r["id"], "name": r["name"], "enabled": r["enabled"], "last_ok_at": r["last_ok_at"],
                  "last_fail_at": r["last_fail_at"], "last_error": r["last_error"]}
                 for r in c.execute("SELECT * FROM pay_channels ORDER BY sort, id").fetchall()]
    finally:
        c.close()
    return JSONResponse({"ok": True, "today": {"orders": today[0], "paid": today[1] or 0, "amount": today[2]},
                         "paid_not_delivered": stuck, "alerts_open": alerts[0], "alerts_error": alerts[1] or 0,
                         "channels": chans, "simulate_enabled": xpay_simulate_on()})


async def xpay_admin_notify_log(request: Request):
    if not _admin_ok(request):
        return _xp_unauth()
    oid_ = request.query_params.get("order_id") or ""
    c = _xp_db()
    try:
        rows = [dict(r) for r in c.execute("SELECT * FROM pay_notify_log" + (" WHERE order_id=?" if oid_ else "") +
                                           " ORDER BY id DESC LIMIT 100", (oid_,) if oid_ else ())]
    finally:
        c.close()
    return JSONResponse({"ok": True, "logs": rows})


async def xpay_admin_channel_check(cid: str, request: Request):
    return await xpay_admin_channel_action(cid, "check", request)


async def xpay_admin_channel_test(cid: str, request: Request):
    return await xpay_admin_channel_action(cid, "test", request)


async def xpay_admin_channel_delete(cid: str, request: Request):
    return await xpay_admin_channel_action(cid, "delete", request)


async def xpay_admin_settings(request: Request):
    if not _admin_ok(request):
        return _xp_unauth()
    if request.method == "POST":
        b = await _pay_json(request)
        c = _xp_db()
        try:
            for k in _XP_SETTING_KEYS:
                if k in b:
                    v = str(b[k] if b[k] is not None else "").strip()
                    if k == "simulate" and v not in ("", "0", "1"):
                        return JSONResponse({"ok": False, "msg": "simulate 只能是 1 / 0 / 空"}, status_code=400)
                    if k == "test_amount" and v:
                        try:
                            if not 0 < float(v) <= 10:
                                raise ValueError
                        except ValueError:
                            return JSONResponse({"ok": False, "msg": "test_amount 须在 0~10"}, status_code=400)
                    c.execute("INSERT INTO pay_settings(k,v,updated_at) VALUES(?,?,?) ON CONFLICT(k) DO UPDATE SET "
                              "v=excluded.v, updated_at=excluded.updated_at", (k, v, int(time.time())))
            c.commit()
        finally:
            c.close()
        log.info("XPAY admin settings %s", {k: b[k] for k in _XP_SETTING_KEYS if k in b})
    return JSONResponse({"ok": True, "settings": {k: xpay_setting(k) for k in _XP_SETTING_KEYS},
                         "effective": {"test_uuids": sorted(xpay_test_uuids()), "test_amount": xpay_test_amount(),
                                       "simulate": xpay_simulate_on()}})


_XPAY_ROUTES = [
    ("/pay/api/create", xpay_api_create, ["POST"]),
    ("/pay/api/channels", xpay_api_channels, ["GET"]),
    ("/pay/api/pending", xpay_api_pending, ["GET"]),
    ("/pay/api/simulate", xpay_api_simulate, ["POST"]),
    ("/pay/api/status", xpay_api_status, ["GET"]),
    ("/pay/notify/{channel_id}", xpay_notify, ["GET", "POST"]),
    ("/pay/return", xpay_return, ["GET", "POST"]),
    ("/pay/return/{order_id}", xpay_return_path, ["GET", "POST"]),
    ("/admin/api/pay/providers", xpay_admin_providers, ["GET"]),
    ("/admin/api/pay/channels", xpay_admin_channels, ["GET"]),
    ("/admin/api/pay/channels", xpay_admin_channel_save, ["POST"]),
    ("/admin/api/pay/channels/{cid}/check", xpay_admin_channel_check, ["POST"]),
    ("/admin/api/pay/channels/{cid}/test", xpay_admin_channel_test, ["POST"]),
    ("/admin/api/pay/channels/{cid}/delete", xpay_admin_channel_delete, ["POST"]),
    ("/admin/api/pay/orders", xpay_admin_orders, ["GET"]),
    ("/admin/api/pay/orders/{order_id}/query", xpay_admin_order_query, ["POST"]),
    ("/admin/api/pay/orders.csv", xpay_admin_orders_csv, ["GET"]),
    ("/admin/api/pay/orders/{order_id}/deliver", xpay_admin_order_deliver, ["POST"]),
    ("/admin/api/pay/alerts", xpay_admin_alerts, ["GET"]),
    ("/admin/api/pay/alerts/ack", xpay_admin_alerts_ack, ["POST"]),
    ("/admin/api/pay/summary", xpay_admin_summary, ["GET"]),
    ("/admin/api/pay/notify_log", xpay_admin_notify_log, ["GET"]),
    ("/admin/api/pay/settings", xpay_admin_settings, ["GET", "POST"]),
]
for _p, _f, _m in _XPAY_ROUTES:
    app.add_api_route(_p, _f, methods=_m)
# in front of everything (old /pay/api/create|status, /admin/{path}, /{path} catch-alls)
_xp_mine = [r for r in app.router.routes if getattr(r, "endpoint", None) in {f for _, f, _ in _XPAY_ROUTES}]
for _r in _xp_mine:
    app.router.routes.remove(_r)
for _r in reversed(_xp_mine):
    app.router.routes.insert(0, _r)
_xp_db().close()
# === 推广返现桥接 ===
try:
    from services.referral_bridge import referral_on_paid
    if referral_on_paid not in XPAY_PAID_HOOKS:
        XPAY_PAID_HOOKS.append(referral_on_paid)
    log.info("XPAY referral paid hook registered")
except ImportError:
    log.info("XPAY referral_bridge not found, skipping")
xpay_start_bg()
# ── end PrivSrv xpay ──────────────────────────────────────────────────────
'''


def main():
    src = open(SERVER_PY, encoding='utf-8').read()
    if '--check' in sys.argv:
        print('applied' if MARKER in src else 'NOT applied'); return
    if '# ── PrivSrv paid orders' not in src or '# ── PrivSrv product catalog' not in src:
        sys.exit('server.py has no paid-orders / catalog blocks (add_create_order.py, add_pricing.py first)')
    if MARKER in src:
        if '--upgrade' not in sys.argv:
            print('already applied (use --upgrade to replace the block)'); return
        i = src.index(MARKER)
        j = src.index('\n', src.index(END_MARKER)) + 1
        bak = SERVER_PY + '.bak.xpay.%d' % int(time.time())
        shutil.copy(SERVER_PY, bak)
        src = src[:i] + BLOCK.strip('\n') + '\n' + src[j:]
    else:
        if ANCHOR not in src:
            sys.exit('anchor not found: ' + ANCHOR)
        bak = SERVER_PY + '.bak.xpay.%d' % int(time.time())
        shutil.copy(SERVER_PY, bak)
        src = src.replace(ANCHOR, BLOCK + ANCHOR, 1)
    open(SERVER_PY, 'w', encoding='utf-8').write(src)
    compile(src, SERVER_PY, 'exec')
    print('patched server.py (backup %s)' % os.path.basename(bak))
    print('next: rm -rf __pycache__ && docker restart eternium ; then  grep XPAY requests.log | tail')


if __name__ == '__main__':
    main()
