# -*- coding: utf-8 -*-
"""探测 UnityCache bundle：统计 MonoBehaviour 名称、是否带 TypeTree，找出数值表(T*/Table)对象。"""
import os, sys, io
sys.stdout = io.TextIOWrapper(sys.stdout.buffer, encoding="utf-8")
import UnityPy

ROOT = r"E:\gameqifei\cdn_mirror\emulator_cache\files\UnityCache\Shared"

def iter_bundles(limit=None):
    n = 0
    for entry in os.listdir(ROOT):
        p = os.path.join(ROOT, entry)
        if not os.path.isdir(p):
            continue
        for sub in os.listdir(p):
            data = os.path.join(p, sub, "__data")
            if os.path.isfile(data):
                yield data
                n += 1
                if limit and n >= limit:
                    return

def main():
    sample = int(sys.argv[1]) if len(sys.argv) > 1 else 30
    name_hits = {}
    total_mb = 0
    typetree_ok = 0
    typetree_no = 0
    bundles_scanned = 0
    for data in iter_bundles(sample):
        bundles_scanned += 1
        try:
            env = UnityPy.load(data)
        except Exception as e:
            print("LOAD-ERR", data, e)
            continue
        for obj in env.objects:
            if obj.type.name != "MonoBehaviour":
                continue
            total_mb += 1
            try:
                tree = obj.read_typetree()
                typetree_ok += 1
                nm = tree.get("m_Name", "") or ""
            except Exception:
                typetree_no += 1
                try:
                    nm = obj.read().m_Name
                except Exception:
                    nm = ""
            if nm:
                name_hits[nm] = name_hits.get(nm, 0) + 1
    print("bundles_scanned:", bundles_scanned)
    print("total MonoBehaviour:", total_mb, "typetree_ok:", typetree_ok, "typetree_no:", typetree_no)
    tableish = {k: v for k, v in name_hits.items() if k.startswith("T") or "Table" in k}
    print("distinct names:", len(name_hits), "table-ish:", len(tableish))
    for k in sorted(tableish)[:80]:
        print("  ", k, tableish[k])

if __name__ == "__main__":
    main()
