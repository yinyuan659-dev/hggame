# -*- coding: utf-8 -*-
import sys, io, os, glob
sys.stdout = io.TextIOWrapper(sys.stdout.buffer, encoding="utf-8")
import UnityPy
UnityPy.config.FALLBACK_UNITY_VERSION = "2022.3.62f3"

MEMDIR = r"E:\gameqifei\cdn_mirror\memdump"
MAGIC = b"UnityFS"

def carve_and_load(path):
    data = open(path, "rb").read()
    offs = []
    i = 0
    while True:
        j = data.find(MAGIC, i)
        if j < 0: break
        offs.append(j); i = j + 1
    print(f"\n=== {os.path.basename(path)} size={len(data)} UnityFS_headers={len(offs)} ===")
    loaded = 0
    names = {}
    for k, off in enumerate(offs):
        end = offs[k+1] if k+1 < len(offs) else len(data)
        blob = data[off:end]
        try:
            env = UnityPy.load(blob)
            objs = list(env.objects)
            if not objs: continue
            loaded += 1
            for obj in objs:
                if obj.type.name == "MonoBehaviour":
                    try:
                        tt = obj.read_typetree()
                        nm = tt.get("m_Name","") or ""
                        if nm: names[nm] = names.get(nm,0)+1
                    except Exception:
                        pass
        except Exception:
            continue
    print(f"loaded bundles: {loaded}; distinct MB names: {len(names)}")
    tableish = {k:v for k,v in names.items() if k.startswith("T") or "Info" in k or "Table" in k}
    for k in sorted(tableish)[:60]:
        print("   ", k, tableish[k])
    return names

for p in sorted(glob.glob(os.path.join(MEMDIR,"region_*.bin"))):
    carve_and_load(p)
