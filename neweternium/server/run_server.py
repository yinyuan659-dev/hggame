#!/usr/bin/env python3
"""Launch the Eternium server with a TLS context that accepts the game's OLD TLS
(s3e/Marmalade 2017 engine negotiates TLS 1.0/1.1 + legacy ciphers). Ubuntu 22.04
+ OpenSSL 3.0 reject those by default, so we explicitly lower minimum_version and
security level.
"""
import ssl, uvicorn

CERT = "/etc/letsencrypt/live/gamemm.scddcx.com/fullchain.pem"
KEY = "/etc/letsencrypt/live/gamemm.scddcx.com/privkey.pem"

ctx = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
# allow old TLS versions
try:
    ctx.minimum_version = ssl.TLSVersion.TLSv1
except Exception:
    pass
# @SECLEVEL=0 re-enables legacy ciphers AND TLS 1.0/1.1 on OpenSSL 3.0
for ciphers in ("ALL:@SECLEVEL=0", "DEFAULT@SECLEVEL=0", "ALL"):
    try:
        ctx.set_ciphers(ciphers)
        break
    except Exception:
        continue
# some old clients also need legacy renegotiation / no compression quirks
try:
    ctx.options &= ~ssl.OP_NO_TLSv1
    ctx.options &= ~ssl.OP_NO_TLSv1_1
except Exception:
    pass
ctx.load_cert_chain(CERT, KEY)

if __name__ == "__main__":
    config = uvicorn.Config("server:app", host="0.0.0.0", port=443, log_level="info")
    config.load()          # marks loaded, builds (ssl=None since no keyfile passed)
    config.ssl = ctx       # override with our permissive context
    uvicorn.Server(config).run()
