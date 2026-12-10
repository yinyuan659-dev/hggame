#!/usr/bin/env python3
"""Attach to running ORIGINAL Eternium via frida (remote 127.0.0.1:27042),
load compiled agent (with frida-java-bridge), reflect all pairip-decrypted
static String holder fields, dump to string_values.json.
"""
import sys, json, os
import frida

HERE = os.path.dirname(os.path.abspath(__file__))
REFS = os.path.join(HERE, "string_refs.json")
OUT = os.path.join(HERE, "string_values.json")
AGENT = os.path.join(HERE, "dump_compiled.js")


def main():
    if len(sys.argv) < 2:
        print("[-] usage: dump_strings2.py <pid>"); sys.exit(2)
    pid = int(sys.argv[1])
    refs = json.load(open(REFS, encoding="utf-8"))

    mgr = frida.get_device_manager()
    dev = mgr.add_remote_device("127.0.0.1:27042")
    print("[*] attaching", pid)
    session = dev.attach(pid)
    code = open(AGENT, encoding="utf-8").read()
    script = session.create_script(code)
    script.load()
    print("[*] agent loaded, dumping...")
    res = script.exports_sync.dump(refs)
    vals = res["values"]; not_loaded = res["notLoaded"]; errors = res["errors"]
    total = sum(len(v) for v in vals.values())
    nonnull = sum(1 for c in vals.values() for x in c.values() if x is not None)
    print("[*] classes dumped:", len(vals), "/ refs:", len(refs),
          "| not-loaded classes:", len(not_loaded))
    print("[*] fields read:", total, "non-null:", nonnull, "errors:", len(errors))
    # merge into existing OUT (accumulate across runs/app states)
    merged = {}
    if os.path.exists(OUT):
        try:
            merged = json.load(open(OUT, encoding="utf-8"))
        except Exception:
            merged = {}
    for cls, fmap in vals.items():
        dst = merged.setdefault(cls, {})
        for fn, v in fmap.items():
            if v is not None or fn not in dst:
                dst[fn] = v if v is not None else dst.get(fn)
    m_nonnull = sum(1 for c in merged.values() for x in c.values() if x is not None)
    json.dump(merged, open(OUT, "w", encoding="utf-8"),
              ensure_ascii=False, indent=0)
    print("[*] wrote", OUT, "| merged non-null:", m_nonnull)
    if not_loaded[:15]:
        print("[!] sample not-loaded:", not_loaded[:15])
    if errors[:10]:
        print("[!] sample errors:", errors[:10])
    session.detach()


if __name__ == "__main__":
    main()
