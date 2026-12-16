#!/usr/bin/env python3
"""In-place patch the API server hostnames inside libAPPmageandminions.so.
Rewrites each full URL (scheme://host/path) that uses a makingfun API host to use
our own host, null-padding to the original length (new host is <= old, so safe).

Usage: patch_host.py <in.so> <out.so>
"""
import sys, re

NEW_HOST = b"gamemm.scddcx.com"
API_HOSTS = [b"android-mm.makingfun.com", b"eternium.makingfun.com", b"mfp.makingfun.com", b"status.mm.makingfun.com"]


def patch(data: bytearray):
    patched = 0
    for host in API_HOSTS:
        for m in re.finditer(re.escape(host), data):
            o = m.start()
            # walk back to scheme start (http:// or https://)
            start = data.rfind(b"http", max(0, o - 10), o)
            if start < 0:
                continue
            # walk forward to null terminator for full URL
            end = data.index(b"\x00", o)
            old_url = bytes(data[start:end])
            # rebuild: scheme + NEW_HOST + path(after host)
            host_pos = old_url.index(host)
            scheme = old_url[:host_pos]
            path = old_url[host_pos + len(host):]
            new_url = scheme + NEW_HOST + path
            if len(new_url) > len(old_url):
                print("  [!] skip (new longer):", old_url); continue
            # overwrite in place + null pad to old length
            region = new_url + b"\x00" * (len(old_url) - len(new_url))
            data[start:start + len(old_url)] = region
            print("  %-48s -> %s" % (old_url.decode(errors='replace'), new_url.decode(errors='replace')))
            patched += 1
    return patched


def main():
    inp, outp = sys.argv[1], sys.argv[2]
    data = bytearray(open(inp, "rb").read())
    n = patch(data)
    assert len(data) == __import__("os").path.getsize(inp), "size changed!"
    open(outp, "wb").write(data)
    print("[*] patched %d URLs -> %s" % (n, outp))


if __name__ == "__main__":
    main()
