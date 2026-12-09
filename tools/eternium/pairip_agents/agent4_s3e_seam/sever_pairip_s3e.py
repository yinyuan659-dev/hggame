# -*- coding: utf-8 -*-
"""
Sever libs3e_android.so from libpairipcore.so (HANDOFF §P step 5).

Patches (same triad that was tried before):
  1) DT_NEEDED "libpairipcore.so" -> "libc.so"
  2) ExecuteProgram dynsym GLOBAL -> WEAK
  3) DT_INIT trampoline first insn -> bx lr

WARNING: On an *encrypted* (stock) libs3e this alone causes SIGILL — the
.init_array ctors stay ciphertext. Only run this on a SO that has already
had plaintext ctors baked in (see bake_decrypted_s3e.py), OR on a clean
Marmalade 8.6.1 replacement that never had pairip.

Also optionally severs libs3eAmazonInAppPurchasing.so the same way (or
delete that SO from the peel APK — billing is not required for private server).
"""
from __future__ import annotations

import argparse
import io
import zipfile
from pathlib import Path

from elftools.elf.elffile import ELFFile

BX_LR = bytes.fromhex("1eff2fe1")


def v2o(elf: ELFFile, va: int):
    for seg in elf.iter_segments():
        if seg["p_type"] != "PT_LOAD":
            continue
        h = seg.header
        if h.p_vaddr <= va < h.p_vaddr + h.p_filesz:
            return h.p_offset + (va - h.p_vaddr)
    return None


def sever(data: bytearray) -> list[str]:
    notes = []
    elf = ELFFile(io.BytesIO(bytes(data)))

    dynstr = elf.get_section_by_name(".dynstr")
    ds_off = dynstr["sh_offset"]
    blob = bytes(data[ds_off : ds_off + dynstr["sh_size"]])
    target = b"libpairipcore.so\x00"
    idx = blob.find(target)
    if idx < 0:
        notes.append("dynstr: libpairipcore.so not found")
    else:
        repl = b"libc.so\x00"
        data[ds_off + idx : ds_off + idx + len(target)] = repl + b"\x00" * (
            len(target) - len(repl)
        )
        notes.append(f"dynstr+0x{idx:x}: libpairipcore.so -> libc.so")

    dynsym = elf.get_section_by_name(".dynsym")
    entsize = dynsym["sh_entsize"]
    sym_off = dynsym["sh_offset"]
    found = False
    for i, s in enumerate(dynsym.iter_symbols()):
        if s.name != "ExecuteProgram":
            continue
        info_off = sym_off + i * entsize + 12
        old = data[info_off]
        data[info_off] = (2 << 4) | (old & 0xF)
        notes.append(f"ExecuteProgram[{i}] info 0x{old:02x}->0x{data[info_off]:02x} WEAK")
        found = True
        break
    if not found:
        notes.append("ExecuteProgram symbol not found")

    dt_init = None
    for t in elf.get_section_by_name(".dynamic").iter_tags():
        if t.entry.d_tag == "DT_INIT":
            dt_init = t.entry.d_val
    if dt_init is None:
        notes.append("no DT_INIT (ok for some helper SOs)")
    else:
        off = v2o(elf, dt_init & ~1)
        if off is None:
            notes.append(f"DT_INIT 0x{dt_init:x} not file-backed")
        else:
            notes.append(
                f"DT_INIT 0x{dt_init:x} file+0x{off:x} {bytes(data[off:off+4]).hex()}->bx lr"
            )
            data[off : off + 4] = BX_LR
    return notes


def process_so(src: Path, dst: Path) -> None:
    data = bytearray(src.read_bytes())
    for line in sever(data):
        print(" ", line)
    dst.write_bytes(data)
    print(f"wrote {dst}")


def process_apk(apk: Path, out_apk: Path, members: list[str]) -> None:
    zin = zipfile.ZipFile(apk)
    with zipfile.ZipFile(out_apk, "w") as zout:
        for item in zin.infolist():
            if item.filename.startswith("META-INF/"):
                continue
            raw = zin.read(item.filename)
            if item.filename in members:
                print(f"severing {item.filename}")
                buf = bytearray(raw)
                for line in sever(buf):
                    print(" ", line)
                raw = bytes(buf)
            zi = zipfile.ZipInfo(item.filename, date_time=item.date_time)
            zi.compress_type = item.compress_type
            zi.external_attr = item.external_attr
            zout.writestr(zi, raw)
    print(f"wrote {out_apk}")


def main() -> int:
    ap = argparse.ArgumentParser(description=__doc__)
    g = ap.add_mutually_exclusive_group(required=True)
    g.add_argument("--so", type=Path, help="input .so")
    g.add_argument("--apk", type=Path, help="input config.*.apk containing the .so")
    ap.add_argument("--out", type=Path, required=True)
    ap.add_argument(
        "--also-amazon",
        action="store_true",
        help="when using --apk, also sever libs3eAmazonInAppPurchasing.so",
    )
    args = ap.parse_args()

    if args.so:
        process_so(args.so, args.out)
        return 0

    members = ["lib/armeabi-v7a/libs3e_android.so"]
    # arm64 path if present
    with zipfile.ZipFile(args.apk) as z:
        names = set(z.namelist())
    if "lib/arm64-v8a/libs3e_android.so" in names:
        members.append("lib/arm64-v8a/libs3e_android.so")
    if args.also_amazon:
        for abi in ("armeabi-v7a", "arm64-v8a"):
            p = f"lib/{abi}/libs3eAmazonInAppPurchasing.so"
            if p in names:
                members.append(p)
    process_apk(args.apk, args.out, members)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
