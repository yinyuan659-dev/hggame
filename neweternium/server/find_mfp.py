#!/usr/bin/env python3
import re
P = r"C:\Users\Administrator\AppData\Local\Temp\eternium_hostpatch\libAPP_arm64.patched.so"
d = open(P, "rb").read()
cands = [b"authenticationToken", b"playerId", b"player", b"verificationCode",
         b"emailProfiles", b"authTokens", b"provider", b"verified", b"accessToken",
         b'"token"', b"expires", b"mfpId", b"userId", b"accountId", b"displayName",
         b"username", b"emailVerified", b"isVerified"]
for c in cands:
    i = d.find(c)
    print(c.decode(errors="replace"), "->", ("@%d" % i) if i >= 0 else "absent")

print("\n=== ascii strings near 'authenticationTokens' ===")
for m in re.finditer(rb"authenticationTokens", d):
    seg = d[m.start() - 300:m.start() + 300]
    toks = re.findall(rb"[ -~]{4,}", seg)
    print("---")
    for s in toks:
        print("  ", s.decode(errors="replace"))
    break

print("\n=== ascii strings near 'emailProfiles' ===")
for m in re.finditer(rb"emailProfiles", d):
    seg = d[m.start() - 200:m.start() + 300]
    for s in re.findall(rb"[ -~]{4,}", seg):
        print("  ", s.decode(errors="replace"))
    break

print("\n=== near 'authenticationToken' @12961576 ===")
seg = d[12961576 - 200:12961576 + 300]
for s in re.findall(rb"[ -~]{4,}", seg):
    print("  ", s.decode(errors="replace"))

print("\n=== near 'accessToken' @13173828 ===")
seg = d[13173828 - 300:13173828 + 300]
for s in re.findall(rb"[ -~]{4,}", seg):
    print("  ", s.decode(errors="replace"))

print("\n=== X-API-KEY region ===")
for m in re.finditer(rb"X-API-KEY", d):
    seg = d[m.start():m.start() + 200]
    for s in re.findall(rb"[ -~]{6,}", seg):
        print("  ", s.decode(errors="replace"))
    break
