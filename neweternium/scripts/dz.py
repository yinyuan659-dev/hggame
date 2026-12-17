#!/usr/bin/env python3
"""Minimal Marmalade DTRZ (.dz) archive reader.

  python3 dz.py list <file.dz> [regex]
  python3 dz.py extract <file.dz> <regex> <outdir>

Layout (dzip): "DTRZ" u16 nUserFiles u16 nDirs u8 version
  nUserFiles x cstring filename
  (nDirs-1) x cstring dirname           (dir 0 = root, not stored)
  nUserFiles x { u16 dir; u16 chunkIdx... ; u16 0xFFFF }
  u16 nArchives; (nArchives-1) x cstring archivename
  u16 nChunks; nChunks x { u32 off; u32 zsize; u32 size; u16 flags; u16 archive }
Chunk flags: 0x4 zlib, 0x8 bzip2, 0x40 zero, 0x80 copy, 0x100 lzma, ...
"""
import struct, sys, re, os, zlib, bz2, lzma

F_COMBUF, F_DZ, F_ZLIB, F_BZIP2, F_MP3, F_JPEG, F_ZERO, F_COPY, F_LZMA, F_RA = \
    0x1, 0x2, 0x4, 0x8, 0x10, 0x20, 0x40, 0x80, 0x100, 0x200


KDATA_KEY = (b'DemonsHideInDetails.LootIsGreat.TimeIsOfTheEssence.42MayBeTheAnswer.'
             b'ThisEncryptionIsUnbreakable.MakingGamesIsWayCoolerThanHackingThem.')


def kdata_decrypt(raw):
    """Decrypt a 'kdata1002' data file (10-byte header, rolling XOR)."""
    if not raw.startswith(b'kdata1002'):
        return raw
    d = raw[10:]
    k = KDATA_KEY
    return bytes(d[i] ^ k[i % 134] ^ ((i + 13) % 255) for i in range(len(d)))


class DZ:
    def __init__(self, path):
        self.path = path
        f = open(path, 'rb')
        head = f.read(16 * 1024 * 1024)  # header is well within this
        f.close()
        self.h = head
        assert head[:4] == b'DTRZ', 'not a DTRZ archive'
        nfiles, ndirs, self.version = struct.unpack_from('<HHB', head, 4)
        p = 9
        def cstr(p):
            e = head.index(b'\0', p)
            return head[p:e].decode('utf-8', 'replace'), e + 1
        self.names = []
        for _ in range(nfiles):
            s, p = cstr(p); self.names.append(s)
        self.dirs = ['']
        for _ in range(ndirs - 1):
            s, p = cstr(p); self.dirs.append(s)
        self.files = []
        for i in range(nfiles):
            d, = struct.unpack_from('<H', head, p); p += 2
            chunks = []
            while True:
                c, = struct.unpack_from('<H', head, p); p += 2
                if c == 0xFFFF:
                    break
                chunks.append(c)
            self.files.append((d, chunks))
        narch, = struct.unpack_from('<H', head, p); p += 2
        self.archives = [os.path.basename(path)]
        for _ in range(narch - 1):
            s, p = cstr(p); self.archives.append(s)
        nch, = struct.unpack_from('<H', head, p); p += 2
        self.chunks = []
        for _ in range(nch):
            self.chunks.append(struct.unpack_from('<IIIHH', head, p)); p += 16
        self.nfiles, self.ndirs = nfiles, ndirs

    def fullname(self, i):
        d = self.files[i][0]
        dn = self.dirs[d] if d < len(self.dirs) else '?'
        return (dn.rstrip('/\\') + '/' if dn else '') + self.names[i]

    def read(self, i):
        out = bytearray()
        with open(self.path, 'rb') as f:
            for ci in self.files[i][1]:
                off, zs, sz, fl, arch = self.chunks[ci]
                if arch != 0:
                    raise IOError('chunk in other archive %r' % self.archives[arch])
                f.seek(off)
                raw = f.read(zs)
                if raw[:3] == b'\x5d\x00\x00':
                    # LZMA-alone (props + u64 size + data), used by the 0x200 chunks
                    try:
                        out += lzma.decompress(raw, format=lzma.FORMAT_ALONE)
                    except lzma.LZMAError:
                        filt = lzma._decode_filter_properties(lzma.FILTER_LZMA1, raw[:5])
                        d = lzma.LZMADecompressor(format=lzma.FORMAT_RAW, filters=[filt])
                        out += d.decompress(raw[13:])
                elif fl & F_ZERO:
                    out += b'\0' * sz
                elif fl & F_ZLIB:
                    try:
                        out += zlib.decompress(raw)
                    except zlib.error:
                        out += zlib.decompress(raw, -15)
                elif fl & F_BZIP2:
                    out += bz2.decompress(raw)
                elif fl & F_LZMA:
                    # Marmalade lzma: 5 byte props + data (no size field)
                    props = raw[:5]
                    filt = lzma._decode_filter_properties(lzma.FILTER_LZMA1, props)
                    out += lzma.decompress(raw[5:], format=lzma.FORMAT_RAW, filters=[filt])[:sz]
                elif fl & F_COPY or fl == 0:
                    out += raw[:sz]
                else:
                    raise IOError('unsupported chunk flags 0x%x' % fl)
        return bytes(out)


def main():
    cmd, path = sys.argv[1], sys.argv[2]
    dz = DZ(path)
    if cmd == 'list':
        rx = re.compile(sys.argv[3], re.I) if len(sys.argv) > 3 else None
        print('files=%d dirs=%d chunks=%d archives=%s version=%d' %
              (dz.nfiles, dz.ndirs, len(dz.chunks), dz.archives, dz.version))
        flags = {}
        for c in dz.chunks:
            flags[c[3]] = flags.get(c[3], 0) + 1
        print('chunk flag histogram:', {hex(k): v for k, v in flags.items()})
        for i in range(dz.nfiles):
            n = dz.fullname(i)
            if rx is None or rx.search(n):
                size = sum(dz.chunks[c][2] for c in dz.files[i][1])
                print('%6d %10d  %s' % (i, size, n))
    elif cmd == 'extract':
        rx = re.compile(sys.argv[3], re.I); outdir = sys.argv[4]
        for i in range(dz.nfiles):
            n = dz.fullname(i)
            if rx.search(n):
                try:
                    data = dz.read(i)
                except Exception as e:
                    print('FAIL', n, e); continue
                dst = os.path.join(outdir, n)
                os.makedirs(os.path.dirname(dst) or outdir, exist_ok=True)
                open(dst, 'wb').write(kdata_decrypt(data))
                print('ok %8d %s' % (len(data), n))


if __name__ == '__main__':
    main()
