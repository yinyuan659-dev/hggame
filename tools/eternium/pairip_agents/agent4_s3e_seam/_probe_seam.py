# -*- coding: utf-8 -*-
"""One-shot probe of libs3e_android.so pairip DT_INIT / ExecuteProgram seam."""
import io
import os
import re
import struct
import zipfile

from capstone import CS_ARCH_ARM, CS_MODE_ARM, CS_MODE_THUMB, Cs
from elftools.elf.elffile import ELFFile

CFG = r"C:\Users\Administrator\AppData\Local\Temp\eternium_install\config.armeabi_v7a.apk"
LIB = "lib/armeabi-v7a/libs3e_android.so"


def main():
    data = zipfile.ZipFile(CFG).read(LIB)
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

    def v2o(va):
        for seg in elf.iter_segments():
            if seg["p_type"] != "PT_LOAD":
                continue
            h = seg.header
            if h.p_vaddr <= va < h.p_vaddr + h.p_filesz:
                return h.p_offset + (va - h.p_vaddr)
        return None

    print("\n=== dynamic tags of interest ===")
    dyn = elf.get_section_by_name(".dynamic")
    dt_init = None
    for t in dyn.iter_tags():
        tag = t.entry.d_tag
        if tag == "DT_NEEDED":
            print("  DT_NEEDED", t.needed)
        elif tag in (
            "DT_INIT",
            "DT_INIT_ARRAY",
            "DT_INIT_ARRAYSZ",
            "DT_FINI",
            "DT_SONAME",
        ):
            val = t.entry.d_val
            print(" ", tag, hex(val) if isinstance(val, int) else val)
            if tag == "DT_INIT":
                dt_init = val

    print("\n=== .init_array ===")
    ia = elf.get_section_by_name(".init_array")
    d = ia.data()
    ctors = []
    for i in range(0, len(d), 4):
        p = struct.unpack("<I", d[i : i + 4])[0]
        ctors.append(p)
        print(f"  [{i // 4}]=0x{p:x}")

    print(f"\n=== DT_INIT trampoline @0x{dt_init:x} ===")
    off = v2o(dt_init & ~1)
    chunk = data[off : off + 0xA0]
    md = Cs(CS_ARCH_ARM, CS_MODE_ARM)
    for i, ins in enumerate(md.disasm(chunk, dt_init & ~1)):
        print(f"  0x{ins.address:x}: {ins.mnemonic} {ins.op_str}")
        if i >= 36:
            break

    print("\n=== ExecuteProgram symbol + relocs ===")
    dynsym = elf.get_section_by_name(".dynsym")
    for i, s in enumerate(dynsym.iter_symbols()):
        if s.name == "ExecuteProgram":
            print(
                f"  idx={i} bind={s['st_info']['bind']} type={s['st_info']['type']} "
                f"shndx={s['st_shndx']} value=0x{s['st_value']:x}"
            )
    for s in elf.iter_sections():
        if not s.name.startswith(".rel"):
            continue
        for r in s.iter_relocations():
            sym = dynsym.get_symbol(r["r_info_sym"])
            if sym.name == "ExecuteProgram":
                print(
                    f"  {s.name} offset=0x{r['r_offset']:x} type={r['r_info_type']}"
                )

    print("\n=== ctor bytes vs normal .text ===")
    for c in ctors:
        a = c & ~1
        o = v2o(a)
        print(f"  ctor 0x{c:x} fileoff=0x{o:x} bytes={data[o:o+16].hex()}")
    o2 = v2o(0x20000)
    print(f"  normal@0x20000 bytes={data[o2:o2+16].hex()}")

    print("\n=== ctor disasm (ARM then Thumb sample of first) ===")
    c0 = ctors[0] & ~1
    code = data[v2o(c0) : v2o(c0) + 48]
    for mode, lbl in ((CS_MODE_ARM, "ARM"), (CS_MODE_THUMB, "THUMB")):
        print(f"  --- {lbl} ---")
        md2 = Cs(CS_ARCH_ARM, mode)
        for i, ins in enumerate(md2.disasm(code, c0)):
            print(f"    0x{ins.address:x}: {ins.mnemonic} {ins.op_str}")
            if i >= 10:
                break

    print("\n=== version-ish strings ===")
    for s in sorted(
        set(
            re.findall(
                rb"(?:Marmalade|Ideaworks|s3e)[^\x00]{0,48}|8\.\d\.\d",
                data,
            )
        )
    )[:50]:
        print(" ", s.decode("ascii", "replace"))

    print("\n=== so list in config.armeabi_v7a.apk ===")
    z = zipfile.ZipFile(CFG)
    for n in z.namelist():
        if n.endswith(".so"):
            print(f"  {n} {z.getinfo(n).file_size}")

    # Amazon ExecuteProgram?
    for candidate in (
        "lib/armeabi-v7a/libs3eAmazonInAppPurchasing.so",
        "lib/armeabi-v7a/libs3eAndroidGooglePlayBilling.so",
    ):
        if candidate not in z.namelist():
            continue
        raw = z.read(candidate)
        e2 = ELFFile(io.BytesIO(raw))
        needed = []
        und = []
        for t in e2.get_section_by_name(".dynamic").iter_tags():
            if t.entry.d_tag == "DT_NEEDED":
                needed.append(t.needed)
        for s in e2.get_section_by_name(".dynsym").iter_symbols():
            if s["st_shndx"] == "SHN_UNDEF" and s.name:
                und.append(s.name)
        print(f"\n=== {os.path.basename(candidate)} ===")
        print("  DT_NEEDED:", needed)
        print("  has ExecuteProgram:", "ExecuteProgram" in und)
        print(
            "  pairip in needed:",
            any("pairip" in x for x in needed),
        )


if __name__ == "__main__":
    main()
