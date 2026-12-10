#!/usr/bin/env python3
"""Smoke-test the Eternium private server like the game would."""
import json, zlib, urllib.parse, urllib.request

BASE = "http://127.0.0.1:8000"
UUID = "MMID-TEST-0001"


def env(method, data=None):
    return {"_t": "mfmessage",
            "body": {"_t": method, "data": data, "sessionID": "test-session"},
            "header": {"_t": "mfheader"}}


def post_urlenc(method, data=None):
    payload = urllib.parse.urlencode({"json": json.dumps(env(method, data))}).encode()
    req = urllib.request.Request(BASE + "/api/json/v3", payload,
                                 {"Content-Type": "application/x-www-form-urlencoded",
                                  "userIdentifier": UUID, "clientVersion": "1.50.31"})
    return json.loads(urllib.request.urlopen(req).read())


def post_zlib(method, data=None):
    payload = zlib.compress(json.dumps(env(method, data)).encode())
    req = urllib.request.Request(BASE + "/api/json/v3", payload,
                                 {"Content-Type": "application/zlib",
                                  "userIdentifier": UUID})
    return json.loads(urllib.request.urlopen(req).read())


def main():
    print("getTimeUTC   :", post_urlenc("getTimeUTC"))
    print("getSystemStat:", post_urlenc("getSystemStatus", {"UUID": UUID, "clientVersion": "1.50.31"}))
    print("popMessages  :", post_urlenc("popMessages", {"UUID": UUID}))
    print("getGameEvents:", post_urlenc("getGameEvents", {"UUID": UUID, "events": {}}))
    r = post_urlenc("startup", {"UUID": UUID, "fresh_install": False})
    prof = r["body"]["profile"]
    print("startup      : _t=%s heroes=%d keys=%s" % (
        r["body"]["_t"], len(prof.get("heroes", {})), list(prof.keys())))
    # modify + updateProfile via zlib (like the game)
    prof["resources"] = prof.get("resources", {})
    r2 = post_zlib("updateProfile", {"UUID": UUID, "profile": prof})
    print("updateProfile:", r2["body"])
    # startup again -> should now return stored profile
    r3 = post_urlenc("startup", {"UUID": UUID})
    print("startup#2    : heroes=%d (stored)" % len(r3["body"]["profile"].get("heroes", {})))


if __name__ == "__main__":
    main()
