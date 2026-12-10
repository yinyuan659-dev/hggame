#!/usr/bin/env python3
"""Patch targetSdkVersion (and optionally minSdkVersion) in a binary AndroidManifest.xml (AXML).
Usage: patch_axml_targetsdk.py <manifest.xml> <new_target> [new_min]
"""
import sys, struct

def read_string_pool(data, off):
    # chunk header
    ctype, hsize, csize = struct.unpack_from('<HHI', data, off)
    assert ctype == 0x0001, 'not string pool at %d (0x%x)' % (off, ctype)
    string_count, style_count, flags, strings_start, styles_start = struct.unpack_from('<IIIII', data, off+8)
    is_utf8 = bool(flags & 0x100)
    offsets = []
    base = off + 8 + 20
    for i in range(string_count):
        offsets.append(struct.unpack_from('<I', data, base + i*4)[0])
    strings = []
    sbase = off + strings_start
    for o in offsets:
        p = sbase + o
        if is_utf8:
            # char count (u16-ish), then byte count, then bytes
            n = data[p]
            if n & 0x80:
                n = ((n & 0x7f) << 8) | data[p+1]; p += 2
            else:
                p += 1
            bl = data[p]
            if bl & 0x80:
                bl = ((bl & 0x7f) << 8) | data[p+1]; p += 2
            else:
                p += 1
            s = data[p:p+bl].decode('utf-8', 'replace')
        else:
            n = struct.unpack_from('<H', data, p)[0]; p += 2
            if n & 0x8000:
                n = ((n & 0x7fff) << 16) | struct.unpack_from('<H', data, p)[0]; p += 2
            s = data[p:p+n*2].decode('utf-16-le', 'replace')
        strings.append(s)
    return strings, off + csize

def main():
    path = sys.argv[1]
    new_target = int(sys.argv[2])
    new_min = int(sys.argv[3]) if len(sys.argv) > 3 else None
    data = bytearray(open(path, 'rb').read())

    magic, filesize = struct.unpack_from('<II', data, 0)
    # first chunk = string pool at offset 8
    strings, _ = read_string_pool(data, 8)
    def sidx(name):
        try: return strings.index(name)
        except ValueError: return -1
    i_uses = sidx('uses-sdk')
    i_tgt = sidx('targetSdkVersion')
    i_min = sidx('minSdkVersion')
    print('uses-sdk idx=%d targetSdkVersion idx=%d minSdkVersion idx=%d' % (i_uses, i_tgt, i_min))

    # walk chunks for START_TAG (0x00100102)
    off = 8
    # skip string pool
    ctype, hsize, csize = struct.unpack_from('<HHI', data, off)
    off += csize
    patched = 0
    while off < len(data):
        if off + 8 > len(data): break
        ctype, hsize, csize = struct.unpack_from('<HHI', data, off)
        if csize == 0: break
        if ctype == 0x0102:  # START_ELEMENT
            name_idx = struct.unpack_from('<I', data, off+20)[0]   # ns@16, name@20
            attr_start = struct.unpack_from('<H', data, off+24)[0]  # attributeStart
            attr_count = struct.unpack_from('<H', data, off+28)[0]  # attributeCount
            abase = off + 16 + attr_start
            if name_idx == i_uses:
                for a in range(attr_count):
                    ab = abase + a*20
                    a_ns, a_name = struct.unpack_from('<II', data, ab)
                    # typedValue data at ab+16
                    data_val = struct.unpack_from('<I', data, ab+16)[0]
                    if a_name == i_tgt:
                        print('  found targetSdkVersion attr: current=%d -> %d' % (data_val, new_target))
                        struct.pack_into('<I', data, ab+16, new_target)
                        # also rawValue (ab+8) if it points to a string, leave; set to -1? keep
                        patched += 1
                    elif a_name == i_min and new_min is not None:
                        print('  found minSdkVersion attr: current=%d -> %d' % (data_val, new_min))
                        struct.pack_into('<I', data, ab+16, new_min)
                        patched += 1
        off += csize
    if patched:
        open(path, 'wb').write(data)
        print('[*] patched %d attrs, wrote %s' % (patched, path))
    else:
        print('[!] nothing patched')

if __name__ == '__main__':
    main()
