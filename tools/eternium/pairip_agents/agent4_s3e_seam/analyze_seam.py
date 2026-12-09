# -*- coding: utf-8 -*-
"""
Analyze the libs3e_android.so <-> libpairipcore.so DT_INIT / ExecuteProgram seam.

Reconstructs:
  - DT_NEEDED libpairipcore.so
  - JUMP_SLOT ExecuteProgram @ isolated .bss page 0xf4000 (not normal GOT)
  - pairip-injected RX page @ 0xf5000 as DT_INIT trampoline
  - trampoline args: ExecuteProgram(progId@0xf5058, &out, 1)
  - progId ASCII == assets/<id> (pairip VM program that decrypts s3e ctors)
  - .init_array ctors pointing into ciphertext (cause of SIGILL if DT_INIT skipped)

Usage:
  python analyze_seam.py [path/to/libs3e_android.so | path/to/config.*.apk]
"""
from __future__ import annotations

import argparse
import io
import struct
import sys
import zipfile
from pathlib import Path

from capstone import CS_ARCH_ARM, CS_MODE_ARM, CS_MODE_THUMB, Cs
from elftools.elf.elffile import ELFFile

DEFAULT_APK = (
    r"C:\Users\Administrator\AppData\Local\Temp\eternium_install\config.armeabi_v7a.apk"
)
DEFAULT_LIB = "lib/armeabi-v7a/libs3e_android.so"


def load_so(path: Path) -> bytes:
    if path.suffix.lower() == ".apk":
        with zipfile.ZipFile(path) as z:
            return z.read(DEFAULT_LIB)
    return path.read_bytes()


def v2o(elf: ELFFile, va: int):
    for seg in elf.iter_segments():
        if seg["p_type"] != "PT_LOAD":
            continue
        h = seg.header
        if h.p_vaddr <= va < h.p_vaddr + h.p_filesz:
            return h.p_offset + (va - h.p_vaddr)
    return None


def main() -> int:
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("input", nargs="?", default=DEFAULT_APK)
    args = ap.parse_args()
    data = load_so(Path(args.input))
    elf = ELFFile(io.BytesIO(data))

    print("=== PT_LOAD ===")
    for seg in elf.iter_segments():
        if seg["p_type"] != "PT_LOAD":
            continue
        h = seg.header
        flags = "".join(
            ch for bit, ch in ((4, "R"), (2, "W"), (1, "X")) if h.p_flags & bit
        )
        print(
            f"  v=0x{h.p_vaddr:08x} filesz=0x{h.p_filesz:x} memsz=0x{h.p_memsz:x} "
            f"off=0x{h.p_offset:x} {flags}"
        )

    dyn = elf.get_section_by_name(".dynamic")
    dt_init = None
    print("\n=== dynamic ===")
    for t in dyn.iter_tags():
        tag = t.entry.d_tag
        if tag == "DT_NEEDED":
            mark = "  <--- PAIRIP" if "pairip" in t.needed else ""
            print(f"  DT_NEEDED {t.needed}{mark}")
        elif tag in ("DT_INIT", "DT_INIT_ARRAY", "DT_INIT_ARRAYSZ"):
            print(f"  {tag} {hex(t.entry.d_val)}")
            if tag == "DT_INIT":
                dt_init = t.entry.d_val

    ia = elf.get_section_by_name(".init_array")
    ctors = []
    print("\n=== .init_array ctors ===")
    raw = ia.data()
    for i in range(0, len(raw), 4):
        p = struct.unpack("<I", raw[i : i + 4])[0]
        ctors.append(p)
        print(f"  [{i // 4}] = 0x{p:x}")

    dynsym = elf.get_section_by_name(".dynsym")
    print("\n=== ExecuteProgram ===")
    for i, s in enumerate(dynsym.iter_symbols()):
        if s.name != "ExecuteProgram":
            continue
        print(
            f"  dynsym[{i}] bind={s['st_info']['bind']} type={s['st_info']['type']} "
            f"shndx={s['st_shndx']}"
        )
    for s in elf.iter_sections():
        if not s.name.startswith(".rel"):
            continue
        for r in s.iter_relocations():
            sym = dynsym.get_symbol(r["r_info_sym"])
            if sym.name == "ExecuteProgram":
                print(f"  reloc {s.name} GOT/JUMP_SLOT @ 0x{r['r_offset']:x}")

    if dt_init is None:
        print("ERROR: no DT_INIT", file=sys.stderr)
        return 1

    off = v2o(elf, dt_init & ~1)
    print(f"\n=== DT_INIT trampoline @0x{dt_init:x} file+0x{off:x} ===")
    chunk = data[off : off + 0x80]
    md = Cs(CS_ARCH_ARM, CS_MODE_ARM)
    for i, ins in enumerate(md.disasm(chunk, dt_init & ~1)):
        print(f"  0x{ins.address:x}: {ins.mnemonic} {ins.op_str}")
        if i >= 24:
            break

    # Recover classic pairip trampoline: ip -> 0xf4000, r0 -> progId
    # Emulate the first handful of ARM moves.
    regs = {"ip": 0, "r0": 0, "r1": 0, "r2": 0}
    for ins in md.disasm(chunk, dt_init & ~1):
        if ins.mnemonic == "movw" and "," in ins.op_str:
            rd, imm = ins.op_str.split(",", 1)
            rd = rd.strip()
            imm = int(imm.strip().lstrip("#"), 0) & 0xFFFF
            regs[rd] = (regs.get(rd, 0) & 0xFFFF0000) | imm
        elif ins.mnemonic == "movt" and "," in ins.op_str:
            rd, imm = ins.op_str.split(",", 1)
            rd = rd.strip()
            imm = int(imm.strip().lstrip("#"), 0) & 0xFFFF
            regs[rd] = (regs.get(rd, 0) & 0xFFFF) | (imm << 16)
        elif ins.mnemonic == "add" and ins.op_str.startswith("ip, pc"):
            # pc = insn_addr + 8
            regs["ip"] = ((ins.address + 8) + regs["ip"]) & 0xFFFFFFFF
        elif ins.mnemonic == "add" and ins.op_str.startswith("r0, ip"):
            regs["r0"] = (regs["ip"] + regs["r0"]) & 0xFFFFFFFF
        elif ins.mnemonic == "add" and ins.op_str.startswith("r1, ip"):
            regs["r1"] = (regs["ip"] + regs["r1"]) & 0xFFFFFFFF
        elif ins.mnemonic == "blx":
            break

    prog_va = regs["r0"]
    slot_va = regs["ip"]
    print(
        f"\n  emulated: JUMP_SLOT/ip=0x{slot_va:x} progData/r0=0x{prog_va:x} r2={regs['r2']}"
    )
    poff = v2o(elf, prog_va)
    if poff is not None:
        # read C string
        end = data.index(b"\x00", poff)
        prog_id = data[poff:end]
        print(f"  progId bytes @0x{prog_va:x}: {prog_id!r}")
        print(f"  => pairip asset name assets/{prog_id.decode('ascii', 'replace')}")

    print("\n=== ctor ciphertext check (first 16B) ===")
    md_t = Cs(CS_ARCH_ARM, CS_MODE_THUMB)
    for c in ctors:
        if c == 0:
            continue
        a = c & ~1
        o = v2o(elf, a)
        b = data[o : o + 16]
        # show first few thumb insns (likely nonsense pre-decrypt)
        insns = []
        for ins in md_t.disasm(data[o : o + 24], a):
            insns.append(f"{ins.mnemonic} {ins.op_str}")
            if len(insns) >= 3:
                break
        print(f"  0x{c:x}: {b.hex()} | {' ; '.join(insns)}")

    print("\n=== version fingerprint ===")
    for needle in (b"Marmalade v", b"8.6.1"):
        idx = 0
        while True:
            i = data.find(needle, idx)
            if i < 0:
                break
            end = data.find(b"\x00", i)
            print(f"  +0x{i:x}: {data[i:end].decode('ascii', 'replace')}")
            idx = i + 1
            if idx > i + 8:
                break

    print(
        "\nROOT CAUSE SUMMARY:\n"
        "  DT_INIT runs pairip ExecuteProgram which DECRYPTS .init_array ctor bodies\n"
        "  in-place. NOP DT_INIT / drop pairip -> ctors stay ciphertext -> SIGILL.\n"
        "  Keeping DT_INIT on a re-signed APK -> VM tamper trap -> SIGSEGV/SIGILL.\n"
        "  Fix = decrypt-then-patch (bake plaintext, then sever pairip) OR replace\n"
        "  with clean Marmalade 8.6.1 libs3e_android.so OR break VM signature trap."
    )
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
