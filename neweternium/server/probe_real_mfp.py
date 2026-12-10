#!/usr/bin/env python3
"""Query the REAL mfp.makingfun.com with the captured X-API-KEY to learn the exact
response schemas, so we can replicate them on our private server."""
import urllib.request, json, ssl, time, random

APIKEY = "b976c97e628d51ba35c97b92a8fd4697b82c0f83c3aa71977a62af495648d011"
BASE = "https://mfp.makingfun.com/api/"
ctx = ssl.create_default_context()
ctx.check_hostname = False
ctx.verify_mode = ssl.CERT_NONE

email = "etern_probe_%d@example.com" % random.randint(10000, 99999)
pw = "Yy172839@"


def call(method, path, body=None):
    url = BASE + path
    data = json.dumps(body).encode() if body is not None else None
    req = urllib.request.Request(url, data, method=method)
    req.add_header("X-API-KEY", APIKEY)
    req.add_header("Content-Type", "application/json")
    req.add_header("Accept", "application/json")
    try:
        r = urllib.request.urlopen(req, timeout=15, context=ctx)
        return r.status, dict(r.headers), r.read().decode("utf-8", "replace")
    except urllib.error.HTTPError as e:
        return e.code, dict(e.headers), e.read().decode("utf-8", "replace")
    except Exception as e:
        return "ERR", {}, str(e)


print("email:", email)
print("\n=== POST /api/players ===")
s, h, b = call("POST", "players", {"authTokens": [{"email": email, "password": pw, "provider": "email"}], "username": "Probe"})
print(s, b[:800])

print("\n=== POST /api/authenticationTokens (unverified) ===")
s, h, b = call("POST", "authenticationTokens", {"email": email, "password": pw, "provider": "email"})
print(s, b[:800])

print("\n=== GET verify wrong code ===")
s, h, b = call("GET", "players/emailProfiles/%s/verificationCode/WWWWWW" % email)
print(s, b[:800])
