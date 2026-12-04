# -*- coding: utf-8 -*-
import sys, io, os, glob, struct
sys.stdout = io.TextIOWrapper(sys.stdout.buffer, encoding="utf-8")
import UnityPy
UnityPy.config.FALLBACK_UNITY_VERSION = "2022.3.62f3"

MEMDIR = r"E:\gameqifei\cdn_mirror\memdump"
MAGIC = b"UnityFS\x00"

def parse_size(data, off):
    # UnityFS header: magic(8) + int32 version(BE) + cstr + cstr + int64 size(BE)
    p = off + 8
    if p+4 > len(data): return None
    ver = struct.unpack_from(">i", data, p)[0]; p += 4
    # two null-terminated strings
    for _ in range(2):
        z = data.find(b"\x00", p)
        if z < 0 or z-p > 64: return None
        p = z+1
    if p+8 > len(data): return None
    size = struct.unpack_from(">q", data, p)[0]
    if size <= 0 or size > 200*1024*1024: return None
    return size

def run(path):
    data = open(path,"rb").read()
    offs=[]; i=0
    while True:
        j=data.find(MAGIC,i)
        if j<0: break
        offs.append(j); i=j+1
    print(f"\n=== {os.path.basename(path)} headers={len(offs)} ===")
    loaded=0; names={}
    for off in offs:
        size = parse_size(data, off)
        if not size: continue
        blob = data[off:off+size]
        try:
            env = UnityPy.load(blob)
            objs=list(env.objects)
            if not objs: continue
            loaded+=1
            for o in objs:
                if o.type.name in ("MonoBehaviour","TextAsset"):
                    try:
                        tt=o.read_typetree(); nm=tt.get("m_Name","") or ""
                    except Exception:
                        try: nm=o.read().m_Name
                        except Exception: nm=""
                    if nm: names[nm]=names.get(nm,0)+1
        except Exception as ex:
            continue
    print("loaded bundles:",loaded,"names:",len(names))
    for k in sorted(names)[:80]:
        print("   ",k,names[k])

for p in sorted(glob.glob(os.path.join(MEMDIR,"region_*.bin"))):
    run(p)
