# -*- coding: utf-8 -*-
"""
解包 Star Sailors 数值表（问题4）。

遍历 UnityCache 下所有 bundle，读取 MonoBehaviour 的 TypeTree，
凡 m_Name 命中 247 张已知数值表名（取自 server/.../Tables/*.g.cs）者，
导出为 JSON 到 tabledata_json/<表名>.json。

用法:
  python extract_tables.py            # 全量导出
  python extract_tables.py --list     # 只扫描并列出命中，不写文件
"""
import os, sys, io, json, glob

sys.stdout = io.TextIOWrapper(sys.stdout.buffer, encoding="utf-8")
sys.stderr = io.TextIOWrapper(sys.stderr.buffer, encoding="utf-8")
import UnityPy

ROOT = r"E:\gameqifei\cdn_mirror\emulator_cache\files\UnityCache\Shared"
TABLES_DIR = r"E:\gameqifei\server\src\StarSailors.Shared\Tables"
OUT_DIR = r"E:\gameqifei\cdn_mirror\tabledata_json"


def load_table_names():
    names = set()
    for p in glob.glob(os.path.join(TABLES_DIR, "*.g.cs")):
        base = os.path.basename(p)[:-5]  # strip .g.cs
        names.add(base)
    return names


def iter_bundles():
    for entry in os.listdir(ROOT):
        p = os.path.join(ROOT, entry)
        if not os.path.isdir(p):
            continue
        for sub in os.listdir(p):
            data = os.path.join(p, sub, "__data")
            if os.path.isfile(data):
                yield data


def main():
    list_only = "--list" in sys.argv
    names = load_table_names()
    print("known tables:", len(names))
    if not list_only:
        os.makedirs(OUT_DIR, exist_ok=True)

    found = {}          # name -> row count (best guess)
    found_bundle = {}   # name -> bundle path
    bundles = 0
    for data in iter_bundles():
        bundles += 1
        if bundles % 50 == 0:
            print("...scanned bundles:", bundles, "found:", len(found), file=sys.stderr, flush=True)
        try:
            env = UnityPy.load(data)
        except Exception as e:
            print("LOAD-ERR", data, e, file=sys.stderr)
            continue
        for obj in env.objects:
            if obj.type.name != "MonoBehaviour":
                continue
            try:
                tree = obj.read_typetree()
            except Exception:
                continue
            nm = tree.get("m_Name", "") or ""
            if nm not in names:
                continue
            # 命中一张表。若已存在且本次行数更多，则覆盖（取内容最全的那个）。
            rows = guess_rows(tree)
            prev = found.get(nm)
            if prev is not None and prev >= rows:
                continue
            found[nm] = rows
            found_bundle[nm] = data
            if not list_only:
                out = os.path.join(OUT_DIR, nm + ".json")
                with open(out, "w", encoding="utf-8") as f:
                    json.dump(tree, f, ensure_ascii=False, default=bytes_to_str, indent=1)

    print("=" * 60)
    print("bundles scanned:", bundles)
    print("tables found:", len(found), "/", len(names))
    missing = sorted(names - set(found))
    print("missing:", len(missing))
    # 重点表状态
    for key in ["TCharacterStat", "TGacha", "TGachaRate", "TGameConst", "TSkill", "TStage"]:
        print("  [key]", key, "rows=" + str(found.get(key)) if key in found else "MISSING")
    if missing:
        print("missing sample:", ", ".join(missing[:40]))


def guess_rows(tree):
    """估算行数：找 tree 里最大的 list 字段长度。"""
    best = 0
    for k, v in tree.items():
        if isinstance(v, list):
            best = max(best, len(v))
    return best


def bytes_to_str(o):
    if isinstance(o, (bytes, bytearray)):
        try:
            return o.decode("utf-8", "replace")
        except Exception:
            return list(o)
    return str(o)


if __name__ == "__main__":
    main()
