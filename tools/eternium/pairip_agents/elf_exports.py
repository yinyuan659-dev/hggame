#!/usr/bin/env python3
"""Minimal ELF64 (little-endian) exported dynamic-symbol extractor + comparator.
Usage: elf_exports.py <a.so> <b.so>
Prints export counts, diffs, and pairip / ExecuteProgram / libpairipcore refs.
"""
import sys, struct

def parse_dynsym(path):
    d = open(path, 'rb').read()
    assert d[:4] == b'\x7fELF', 'not ELF'
    is64 = d[4] == 2
    assert is64, 'only ELF64 handled'
    # ELF64 header
    e_shoff = struct.unpack_from('<Q', d, 0x28)[0]
    e_shentsize = struct.unpack_from('<H', d, 0x3a)[0]
    e_shnum = struct.unpack_from('<H', d, 0x3c)[0]
    e_shstrndx = struct.unpack_from('<H', d, 0x3e)[0]
    sections = []
    for i in range(e_shnum):
        off = e_shoff + i*e_shentsize
        name, stype, flags, addr, offset, size, link, info, align, entsize = \
            struct.unpack_from('<IIQQQQIIQQ', d, off)
        sections.append(dict(name=name, type=stype, offset=offset, size=size,
                             link=link, entsize=entsize))
    shstr = sections[e_shstrndx]
    def secname(n):
        s = d[shstr['offset']+n:]
        return s[:s.index(b'\x00')].decode('latin1')
    for s in sections:
        s['nm'] = secname(s['name'])
    dynsym = next((s for s in sections if s['nm'] == '.dynsym'), None)
    if not dynsym:
        return set(), d
    strtab = sections[dynsym['link']]
    exports = set()
    ent = dynsym['entsize'] or 24
    cnt = dynsym['size']//ent
    for i in range(cnt):
        base = dynsym['offset'] + i*ent
        st_name, st_info, st_other, st_shndx, st_value, st_size = \
            struct.unpack_from('<IBBHQQ', d, base)
        if st_name == 0:
            continue
        # exported = defined (shndx != 0 SHN_UNDEF) and GLOBAL/WEAK binding
        bind = st_info >> 4
        if st_shndx == 0:
            continue
        if bind not in (1, 2):  # GLOBAL, WEAK
            continue
        s = d[strtab['offset']+st_name:]
        nm = s[:s.index(b'\x00')].decode('latin1')
        exports.add(nm)
    return exports, d

def main():
    a, b = sys.argv[1], sys.argv[2]
    ea, da = parse_dynsym(a)
    eb, db = parse_dynsym(b)
    print('A', a, 'exports:', len(ea))
    print('B', b, 'exports:', len(eb))
    only_a = ea - eb
    only_b = eb - ea
    print('shared:', len(ea & eb))
    print('only in A (clean-missing-in-shelled):', len(only_a))
    print('only in B:', len(only_b))
    if only_a: print('  A-only sample:', sorted(only_a)[:20])
    if only_b: print('  B-only sample:', sorted(only_b)[:20])
    for label, dd in [('A', da), ('B', db)]:
        refs = []
        for k in [b'pairip', b'ExecuteProgram', b'libpairipcore']:
            if k in dd: refs.append(k.decode())
        print(label, 'pairip refs:', refs)

if __name__ == '__main__':
    main()
