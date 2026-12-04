# -*- coding: utf-8 -*-
import re, sys, io
sys.stdout = io.TextIOWrapper(sys.stdout.buffer, encoding="utf-8")
data = open(r"E:\gameqifei\dumped\global-metadata-decrypted.dat","rb").read()
# extract ascii strings
strings = re.findall(rb"[\x20-\x7e]{3,200}", data)
strs = [s.decode("ascii","replace") for s in strings]
def show(label, pred, limit=60):
    hits=[s for s in strs if pred(s)]
    print(f"==== {label}: {len(hits)} ====")
    seen=set()
    for s in hits:
        if s in seen: continue
        seen.add(s)
        print("   ", s)
        if len(seen)>=limit: break
show("tabledata", lambda s:"tabledata" in s.lower())
show("version.json / *.json filenames (short)", lambda s: s.lower().endswith(".json") and len(s)<40)
show("contains 'table' (<=40)", lambda s: "table" in s.lower() and len(s)<40)
show("{0}_{1} format patterns", lambda s: "{0}" in s and "{1}" in s)
show("manifest/hash/filelist", lambda s: any(k in s.lower() for k in ["manifest","filelist","file_list","tablelist","table_list","tableversion","datatable"]) and len(s)<60)
