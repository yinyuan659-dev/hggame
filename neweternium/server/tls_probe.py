#!/usr/bin/env python3
"""Probe which TLS versions our local server (127.0.0.1:443) actually accepts."""
import ssl, socket

HOST, PORT = "127.0.0.1", 443
vers = [("TLSv1.0", ssl.TLSVersion.TLSv1),
        ("TLSv1.1", ssl.TLSVersion.TLSv1_1),
        ("TLSv1.2", ssl.TLSVersion.TLSv1_2)]
for name, v in vers:
    ctx = ssl.SSLContext(ssl.PROTOCOL_TLS_CLIENT)
    ctx.check_hostname = False
    ctx.verify_mode = ssl.CERT_NONE
    try:
        ctx.minimum_version = v
        ctx.maximum_version = v
    except Exception as e:
        print(name, "ctx-fail", e); continue
    try:
        ctx.set_ciphers("ALL:@SECLEVEL=0")
    except Exception:
        pass
    try:
        s = socket.create_connection((HOST, PORT), timeout=6)
        ss = ctx.wrap_socket(s)
        print(name, "-> OK negotiated", ss.version())
        ss.close()
    except Exception as e:
        print(name, "-> FAIL", type(e).__name__, str(e)[:90])
