# -*- coding: utf-8 -*-
"""
Bake a Frida (or other) in-memory dump of libs3e_android.so back into the
on-disk ELF, then optionally sever the pairip seam.

Pipeline:
  1. Run game with ORIGINAL signature so DT_INIT→ExecuteProgram decrypts ctors.
  2. frida_dump_decrypted_s3e.js → /data/local/tmp/s3e_decrypted_<base>.bin
  3. adb pull that bin
  4. python bake_decrypted_s3e.py --orig libs3e_android.so --dump s3e_decrypted.bin \\
        --out libs3e_android_decrypted.so --sever

The dump is assumed to be a verbatim copy of the module's file-backed image
starting at ELF header (Frida Module.base / Module.size). Only bytes that
DIFFER from --orig are written (so ASLR-resolved GOT/JUMP_SLOT noise can be
filtered with --only-rx / --range).

Default --range covers the known ciphertext window around .init_array ctors.
"""
from __future__ import annotations

import argparse
import io
import struct
import sys
from pathlib import Path

from elftools.elf.elffile import ELFFile

# Known encrypted ctor window from HANDOFF §P / entropy+ctor survey.
DEFAULT_RANGE = (0xC000, 0x19000)


def parse_range(s: str):
    a, b = s.split("-", 1)
    return int(a, 0), int(b, 0)


def sever_pairip(data: bytearray, elf: ELFFile) -> None:
    """DT_NEEDED libpairipcore.so→libc.so, ExecuteProgram WEAK, DT_INIT→bx lr."""
    dynstr = elf.get_section_by_name(".dynstr")
    ds_off = dynstr["sh_offset"]
    blob = bytes(data[ds_off : ds_off + dynstr["sh_size"]])
    target = b"libpairipcore.so\x00"
    idx = blob.find(target)
    if idx < 0:
        print("warn: libpairipcore.so not in .dynstr (already severed?)")
    else:
        repl = b"libc.so\x00"
        padded = repl + b"\x00" * (len(target) - len(repl))
        data[ds_off + idx : ds_off + idx + len(target)] = padded
        print(f"  DT_NEEDED: libpairipcore.so -> libc.so @ dynstr+0x{idx:x}")

    dynsym = elf.get_section_by_name(".dynsym")
    entsize = dynsym["sh_entsize"]
    sym_off = dynsym["sh_offset"]
    for i, s in enumerate(dynsym.iter_symbols()):
        if s.name != "ExecuteProgram":
            continue
        info_off = sym_off + i * entsize + 12
        old = data[info_off]
        data[info_off] = (2 << 4) | (old & 0xF)  # STB_WEAK
        print(f"  ExecuteProgram dynsym[{i}] info 0x{old:02x} -> 0x{data[info_off]:02x}")
        break

    dt_init = None
    for t in elf.get_section_by_name(".dynamic").iter_tags():
        if t.entry.d_tag == "DT_INIT":
            dt_init = t.entry.d_val
    if dt_init is None:
        print("warn: no DT_INIT")
        return

    def v2o(va):
        for seg in elf.iter_segments():
            if seg["p_type"] != "PT_LOAD":
                continue
            h = seg.header
            if h.p_vaddr <= va < h.p_vaddr + h.p_filesz:
                return h.p_offset + (va - h.p_vaddr)
        return None

    io_off = v2o(dt_init & ~1)
    if io_off is None:
        print("warn: DT_INIT not file-backed")
        return
    print(f"  DT_INIT 0x{dt_init:x} file+0x{io_off:x} {bytes(data[io_off:io_off+4]).hex()} -> bx lr")
    data[io_off : io_off + 4] = bytes.fromhex("1eff2fe1")


def validate_ctors_look_decrypted(data: bytes, elf: ELFFile) -> bool:
    """Sanity: after bake, ctor entry bytes should no longer match known ciphertext prefix."""
    # Original first-ctor prefix from on-disk ciphertext (Eternium 1.50.31 v7a).
    KNOWN_CIPHER_PREFIXES = {
        0xD45C: bytes.fromhex("3c4fc6f10c280ab57cf10c97cae29a4d"),
        0xD498: bytes.fromhex("5750029f0ed0e1b8720e45aacc07932c"),
    }
    ia = elf.get_section_by_name(".init_array")
    raw = ia.data()
    ok = True
    for i in range(0, len(raw), 4):
        p = struct.unpack("<I", raw[i : i + 4])[0]
        if p == 0:
            continue
        a = p & ~1
        if a in KNOWN_CIPHER_PREFIXES:
            got = data[a : a + 16]
            if got == KNOWN_CIPHER_PREFIXES[a]:
                print(f"  FAIL ctor 0x{a:x} still ciphertext {got.hex()}")
                ok = False
            else:
                print(f"  OK   ctor 0x{a:x} changed -> {got.hex()}")
    return ok


def main() -> int:
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("--orig", required=True, help="on-disk libs3e_android.so")
    ap.add_argument("--dump", required=True, help="in-memory dump from frida")
    ap.add_argument("--out", required=True, help="output SO path")
    ap.add_argument(
        "--range",
        default="0xc000-0x19000",
        help="vaddr/file-off window to bake (default ctor ciphertext window)",
    )
    ap.add_argument(
        "--full-diff",
        action="store_true",
        help="bake every differing byte (dangerous: may copy relocated GOT)",
    )
    ap.add_argument(
        "--sever",
        action="store_true",
        help="after bake, apply DT_NEEDED/WEAK/DT_INIT bx lr",
    )
    ap.add_argument(
        "--force",
        action="store_true",
        help="write even if ctor ciphertext check fails",
    )
    args = ap.parse_args()

    orig = Path(args.orig).read_bytes()
    dump = Path(args.dump).read_bytes()
    if len(dump) < len(orig):
        print(
            f"ERROR: dump shorter than orig ({len(dump)} < {len(orig)})",
            file=sys.stderr,
        )
        return 1
    # Frida Module.size can exceed filesz; only compare file-backed prefix.
    dump = dump[: len(orig)]

    data = bytearray(orig)
    if args.full_diff:
        ranges = [(0, len(orig))]
    else:
        ranges = [parse_range(args.range)]

    changed = 0
    for lo, hi in ranges:
        hi = min(hi, len(orig))
        for i in range(lo, hi):
            if dump[i] != orig[i]:
                data[i] = dump[i]
                changed += 1
    print(f"baked {changed} differing bytes in ranges {ranges}")

    elf = ELFFile(io.BytesIO(bytes(data)))
    print("ctor decrypt check:")
    ok = validate_ctors_look_decrypted(bytes(data), elf)
    if not ok and not args.force:
        print(
            "ERROR: ctors still look encrypted — dump may be pre-DT_INIT or wrong ABI.\n"
            "       Re-run frida dump AFTER ExecuteProgram(IvxicbPFMBtXkQQn) returns,\n"
            "       or pass --force to write anyway.",
            file=sys.stderr,
        )
        return 2

    if args.sever:
        print("severing pairip seam:")
        # Re-parse elf from current bytes for offsets (unchanged layout)
        sever_pairip(data, ELFFile(io.BytesIO(orig)))

    Path(args.out).write_bytes(data)
    print(f"wrote {args.out} ({len(data)} bytes)")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
