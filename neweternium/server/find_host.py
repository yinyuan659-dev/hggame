#!/usr/bin/env python3
"""Locate server hostname strings inside libAPPmageandminions.so (arm64 + v7a).
Prints each occurrence with surrounding bytes so we can plan a safe in-place patch.
"""
import zipfile, re, sys

ARM64 = r"C:\Users\Administrator\AppData\Local\Temp\eternium_arm64\split_config.arm64_v8a.apk"
V7A = r"C:\Users\Administrator\AppData\Local\Temp\eternium_cleanhost\config.v7a.aligned.apk"
TARGETS = [b"android-mm.makingfun.com", b"eternium.makingfun.com", b"mfp.makingfun.com"]


def scan(apk, libpath):
    z = zipfile.ZipFile(apk)
    names = [n for n in z.namelist() if n.endswith("libAPPmageandminions.so")]
    if not names:
        print(apk, "-> no libAPP"); return
    d = z.read(names[0])
    print("\n==== %s (%s, %d bytes) ====" % (apk.split("\\")[-1], names[0], len(d)))
    for t in TARGETS:
        offs = [m.start() for m in re.finditer(re.escape(t), d)]
        print("  %-28s count=%d offs=%s" % (t.decode(), len(offs), offs[:8]))
        for o in offs[:3]:
            before = d[max(0, o-16):o]
            after = d[o+len(t):o+len(t)+8]
            print("     @%d before=%r [HOST] after=%r" % (o, before, after))


if __name__ == "__main__":
    scan(ARM64, "arm64")
    scan(V7A, "v7a")
