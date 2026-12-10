#!/usr/bin/env python3
"""Replay the real game-server (android-mm.makingfun.com) flow with the real
account's MMID to ground-truth our implementation."""
import urllib.request, urllib.parse, json, ssl, base64

APIKEY = "b976c97e628d51ba35c97b92a8fd4697b82c0f83c3aa71977a62af495648d011"
ctx = ssl.create_default_context(); ctx.check_hostname = False; ctx.verify_mode = ssl.CERT_NONE


def mfp(path, body):
    req = urllib.request.Request("https://mfp.makingfun.com/api/" + path, json.dumps(body).encode(), method="POST")
    req.add_header("X-API-KEY", APIKEY); req.add_header("Content-Type", "application/json"); req.add_header("Accept", "application/json")
    try:
        r = urllib.request.urlopen(req, timeout=15, context=ctx); return r.status, r.read().decode()
    except urllib.error.HTTPError as e: return e.code, e.read().decode()


# 1) real login -> real JWT -> real MMID
s, b = mfp("authenticationTokens", {"email": "yinyuan659@gmail.com", "password": "Yy172839@", "provider": "email"})
print("mfp auth:", s)
tok = json.loads(b)["token"]
pad = lambda x: x + "=" * (-len(x) % 4)
payload = json.loads(base64.urlsafe_b64decode(pad(tok.split(".")[1])))
print("JWT payload:", json.dumps(payload, ensure_ascii=False))
mmid = payload.get("legacy") or ""
print("legacy MMID:", repr(mmid))

if not mmid:
    print("no legacy mmid; stopping"); raise SystemExit

# 2) real game-server startup with that MMID
env = {"_t": "mfmessage",
       "body": {"_t": "startup",
                "data": {"UUID": mmid,
                         "device_info": {"architecture": "ARMv8-A_AARCH64", "client_build": "1.50.31",
                                         "distribution_channel": "Google Play Store", "os": "ANDROID",
                                         "osVerMajor": 28, "osVerStr": "ANDROID 28", "profile_ver": 384,
                                         "type": "no device id"},
                         "fresh_install": False},
                "sessionID": "probe-session"},
       "header": {"_t": "mfheader"}}
data = urllib.parse.urlencode({"json": json.dumps(env)}).encode()
req = urllib.request.Request("https://android-mm.makingfun.com/api/json/v3", data, method="POST")
req.add_header("Content-Type", "application/x-www-form-urlencoded")
req.add_header("userIdentifier", mmid)
req.add_header("clientVersion", "1.50.31")
req.add_header("User-Agent", "S3E/ANDROID/probe/4.40.0")
try:
    r = urllib.request.urlopen(req, timeout=20, context=ctx)
    body = r.read().decode("utf-8", "replace")
    print("\nSTARTUP status:", r.status, "len", len(body))
    print(body[:1500])
except urllib.error.HTTPError as e:
    print("\nSTARTUP HTTP", e.code, e.read().decode()[:600])
except Exception as e:
    print("\nSTARTUP ERR", e)
