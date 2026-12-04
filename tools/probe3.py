# -*- coding: utf-8 -*-
import os, sys, io, glob
sys.stdout = io.TextIOWrapper(sys.stdout.buffer, encoding="utf-8")
sys.stderr = io.TextIOWrapper(sys.stderr.buffer, encoding="utf-8")
import UnityPy
from collections import Counter

ROOT = r"E:\gameqifei\cdn_mirror\emulator_cache\files\UnityCache\Shared"
TABLES_DIR = r"E:\gameqifei\server\src\StarSailors.Shared\Tables"

def table_names():
    return set(os.path.basename(p)[:-5] for p in glob.glob(os.path.join(TABLES_DIR,"*.g.cs")))

def iter_bundles():
    for entry in os.listdir(ROOT):
        p=os.path.join(ROOT, entry)
        if not os.path.isdir(p): continue
        for sub in os.listdir(p):
            d=os.path.join(p, sub, "__data")
            if os.path.isfile(d): yield d

def main():
    names=table_names()
    cls=Counter()
    hits=[]  # (bundle, class, count)
    b=0
    for data in iter_bundles():
        b+=1
        if b%50==0: print("...",b,"classhits",len(hits),file=sys.stderr,flush=True)
        try: env=UnityPy.load(data)
        except Exception as e:
            print("ERR",e,file=sys.stderr); continue
        local=Counter()
        for obj in env.objects:
            if obj.type.name!="MonoScript": continue
            try: tt=obj.read_typetree()
            except Exception: continue
            cn=tt.get("m_ClassName","") or ""
            cls[cn]+=1
            if cn in names or ("Table" in cn):
                local[cn]+=1
        if local:
            hits.append((os.path.basename(os.path.dirname(os.path.dirname(data))), dict(local)))
    print("="*60)
    print("bundles:",b)
    print("MonoScript classes matching tables / 'Table':")
    tableish={k:v for k,v in cls.items() if k in names or "Table" in k}
    for k in sorted(tableish):
        print("   ",k,tableish[k])
    print("bundles containing table scripts:", len(hits))
    for h in hits[:20]:
        print("   ",h[0], list(h[1].keys())[:10])

if __name__=="__main__":
    main()
