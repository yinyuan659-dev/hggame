# -*- coding: utf-8 -*-
import os, sys, io
sys.stdout = io.TextIOWrapper(sys.stdout.buffer, encoding="utf-8")
sys.stderr = io.TextIOWrapper(sys.stderr.buffer, encoding="utf-8")
import UnityPy
from collections import Counter

ROOT = r"E:\gameqifei\cdn_mirror\emulator_cache\files\UnityCache\Shared"

def iter_bundles(limit=None):
    n=0
    for entry in os.listdir(ROOT):
        p=os.path.join(ROOT, entry)
        if not os.path.isdir(p): continue
        for sub in os.listdir(p):
            d=os.path.join(p, sub, "__data")
            if os.path.isfile(d):
                yield d; n+=1
                if limit and n>=limit: return

def main():
    limit = int(sys.argv[1]) if len(sys.argv)>1 else None
    types=Counter()
    textassets=[]
    table_paths=[]
    b=0
    for data in iter_bundles(limit):
        b+=1
        if b%50==0: print("...",b,file=sys.stderr,flush=True)
        try: env=UnityPy.load(data)
        except Exception as e:
            print("ERR",e,file=sys.stderr); continue
        # container paths
        try:
            for path, obj in env.container.items():
                if "table" in path.lower() or "tabledata" in path.lower():
                    table_paths.append((path, obj.type.name, os.path.basename(os.path.dirname(os.path.dirname(data)))))
        except Exception:
            pass
        for obj in env.objects:
            types[obj.type.name]+=1
            if obj.type.name=="TextAsset":
                try:
                    d=obj.read()
                    nm=getattr(d,"m_Name","")
                    textassets.append(nm)
                except Exception: pass
    print("TYPE COUNTS:", dict(types))
    print("TEXTASSET count:", len(textassets))
    ta_tableish=[t for t in textassets if t.startswith("T") or "able" in t]
    print("TEXTASSET table-ish sample:", ta_tableish[:60])
    print("ALL TEXTASSET sample:", textassets[:40])
    print("CONTAINER table paths:", len(table_paths))
    for p in table_paths[:60]:
        print("   ", p)

if __name__=="__main__":
    main()
