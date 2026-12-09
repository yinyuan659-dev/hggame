# -*- coding: utf-8 -*-
"""
Fingerprint a libs3e_android.so for clean-SDK replacement matching.

Eternium ships: Marmalade v8.6.1 [20171121133931q] (also Steam PC build).
A clean replacement MUST:
  - be armeabi-v7a (or matching ABI)
  - NOT need libpairipcore.so
  - NOT have DT_INIT trampoline page @ 0xf5000 / ExecuteProgram import
  - export a compatible s3e ABI for libAPPmageandminions.so

This script prints the checklist and a dynsym export set hash you can compare
against a candidate from Marmalade SDK 8.6.x.
"""
from __future__ import annotations

import argparse
import hashlib
import io
import re
import zipfile
from pathlib import Path

from elftools.elf.elffile import ELFFile

DEFAULT = (
    r"C:\Users\Administrator\AppData\Local\Temp\eternium_install\config.armeabi_v7a.apk"
)


def load(path: Path) -> bytes:
    if path.suffix.lower() == ".apk":
        with zipfile.ZipFile(path) as z:
            # prefer v7a
            for n in (
                "lib/armeabi-v7a/libs3e_android.so",
                "lib/arm64-v8a/libs3e_android.so",
            ):
                if n in z.namelist():
                    print(f"from apk: {n}")
                    return z.read(n)
        raise SystemExit("no libs3e_android.so in apk")
    return path.read_bytes()


def fingerprint(data: bytes, label: str) -> dict:
    elf = ELFFile(io.BytesIO(data))
    needed = []
    dt_init = None
    for t in elf.get_section_by_name(".dynamic").iter_tags():
        if t.entry.d_tag == "DT_NEEDED":
            needed.append(t.needed)
        elif t.entry.d_tag == "DT_INIT":
            dt_init = t.entry.d_val

    dynsym = elf.get_section_by_name(".dynsym")
    exports = []
    und = []
    for s in dynsym.iter_symbols():
        if not s.name:
            continue
        if s["st_shndx"] == "SHN_UNDEF":
            und.append(s.name)
        elif s["st_info"]["type"] == "STT_FUNC" and s["st_value"]:
            exports.append(s.name)
    exports.sort()
    und.sort()
    exp_hash = hashlib.sha256("\n".join(exports).encode()).hexdigest()[:16]

    versions = []
    for m in re.finditer(rb"Marmalade v[0-9.]+[^\x00]{0,40}", data):
        versions.append(m.group().decode("ascii", "replace"))

    info = {
        "label": label,
        "size": len(data),
        "sha256_16": hashlib.sha256(data).hexdigest()[:16],
        "needed": needed,
        "has_pairip_needed": any("pairip" in n for n in needed),
        "has_ExecuteProgram_und": "ExecuteProgram" in und,
        "dt_init": hex(dt_init) if dt_init is not None else None,
        "export_count": len(exports),
        "export_hash16": exp_hash,
        "versions": versions,
    }
    return info


def show(info: dict) -> None:
    print(f"\n=== {info['label']} ===")
    for k, v in info.items():
        if k == "label":
            continue
        print(f"  {k}: {v}")
    print("  clean_candidate:", not info["has_pairip_needed"] and not info["has_ExecuteProgram_und"])


def main() -> int:
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument(
        "paths",
        nargs="*",
        default=[DEFAULT],
        help="libs3e_android.so / apk (first = reference game SO)",
    )
    args = ap.parse_args()

    infos = []
    for p in args.paths:
        path = Path(p)
        data = load(path)
        infos.append(fingerprint(data, str(path)))
        show(infos[-1])

    if len(infos) >= 2:
        a, b = infos[0], infos[1]
        print("\n=== compare[0] vs [1] ===")
        print("  export_hash match:", a["export_hash16"] == b["export_hash16"])
        print("  version strings:", a["versions"], "vs", b["versions"])
        print(
            "  replacement_ok_heuristic:",
            (not b["has_pairip_needed"])
            and (not b["has_ExecuteProgram_und"])
            and (a["export_hash16"] == b["export_hash16"] or a["versions"] == b["versions"]),
        )
        print(
            "\nNOTE: export_hash exact match is ideal. If only version string matches\n"
            "      (Marmalade v8.6.1 [...]), smoke-test load with libAPPmageandminions.so."
        )
    else:
        print(
            "\nTip: pass a second path (SDK libs3e_android.so) to compare export hashes.\n"
            "  python fingerprint_s3e.py game.so sdk/libs3e_android.so"
        )
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
