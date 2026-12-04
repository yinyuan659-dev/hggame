# -*- coding: utf-8 -*-
import json, sys, io
sys.stdout = io.TextIOWrapper(sys.stdout.buffer, encoding="utf-8")
c=json.load(open(r'E:\gameqifei\cdn_mirror\from_emulator\catalog_starsailors.json',encoding='utf-8'))
print("top keys:", list(c.keys()))
ids = c.get("m_InternalIds", [])
keys = c.get("m_Keys", []) if "m_Keys" in c else []
print("m_InternalIds:", len(ids), " m_Keys:", len(keys))
def show(label, arr):
    hits=[x for x in arr if isinstance(x,str) and ("table" in x.lower() or x.lower().endswith(".bytes") or "const" in x.lower() or "stat" in x.lower())]
    print(f"--- {label}: {len(hits)} hits ---")
    for x in hits[:60]:
        print("   ", x)
show("InternalIds", ids)
if keys: show("Keys", keys)
# also print first few internal ids to understand path format
print("--- sample InternalIds ---")
for x in ids[:15]:
    print("   ", x)
