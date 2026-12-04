# -*- coding: utf-8 -*-
import re, sys, io
sys.stdout = io.TextIOWrapper(sys.stdout.buffer, encoding="utf-8")

paths = {
    "metadata": r"E:\gameqifei\dumped\global-metadata-decrypted.dat",
    "libil2cpp": r"E:\gameqifei\dumped\lib\arm64-v8a\libil2cpp.so",
}

for label, p in paths.items():
    try:
        data = open(p, "rb").read()
    except Exception as e:
        print(label, "ERR", e); continue
    strs = [s.decode("ascii","replace") for s in re.findall(rb"[\x20-\x7e]{4,120}", data)]
    uniq = []
    seen = set()
    for s in strs:
        if s not in seen:
            seen.add(s); uniq.append(s)
    print(f"\n########## {label}: {len(uniq)} unique strings ##########")

    print("---- crypto-related keywords ----")
    kw = re.compile(r"(aes|rijndael|\bkey\b|\biv\b|secret|hercules|decrypt|encrypt|password|passphrase|salt|cipher|crypto)", re.I)
    for s in uniq:
        if kw.search(s) and len(s) < 80:
            print("   ", repr(s))

    print("---- candidate key-length strings (16/24/32, keyish) ----")
    for s in uniq:
        if len(s) in (16, 24, 32):
            # keyish: mixed/alnum, not a normal word/path
            if re.fullmatch(r"[A-Za-z0-9+/=_\-!@#$%^&*().]{16,32}", s) and not s.endswith(".dll"):
                print("   ", len(s), repr(s))

    print("---- tabledata filename-ish (near base url / short files) ----")
    for s in uniq:
        ls = s.lower()
        if (ls.endswith(".json") or ls.endswith(".bytes") or ls.endswith(".dat") or ls.endswith(".txt") or ls.endswith(".bundle")) and len(s) < 40:
            print("   ", repr(s))
