# -*- coding: utf-8 -*-
import subprocess, sys, io, re
sys.stdout = io.TextIOWrapper(sys.stdout.buffer, encoding="utf-8")

ADB = r"C:\LDPlayer\LDPlayer9\adb.exe"
PKG = "com.com2usholdings.starsailors.android.google.global.normal"

def sh(args, binary=False):
    r = subprocess.run(args, capture_output=True)
    return r.stdout if binary else r.stdout.decode("utf-8", "replace")

pid = sh([ADB, "shell", "pidof", PKG]).strip().split()[0]
print("PID", pid)

smaps = sh([ADB, "exec-out", "su", "0", "cat", f"/proc/{pid}/smaps"])
# parse: header line + Rss
regions = []
cur = None
for line in smaps.splitlines():
    m = re.match(r"^([0-9a-f]+)-([0-9a-f]+) (\S+) ", line)
    if m:
        cur = [int(m.group(1),16), int(m.group(2),16), m.group(3)]
    elif line.startswith("Rss:") and cur is not None:
        rss = int(line.split()[1])
        if rss > 128 and cur[0] < 0x800000000000:  # 只排除内核高地址(0xffff...)
            regions.append((cur[0], cur[1], cur[2], rss))
        cur = None
regions.sort(key=lambda r: -r[3])
print("resident regions >128KB:", len(regions))

needles = {
    "url_utf8": b"sailor/tabledata",
    "url_utf16": "sailor/tabledata".encode("utf-16-le"),
    "tabledata_utf8": b"tabledata/",
    "TGameConst_u8": b"TGameConst",
    "TGameConst_u16": "TGameConst".encode("utf-16-le"),
    "DiffComment_u8": b"DiffComment",
    "DiffComment_u16": "DiffComment".encode("utf-16-le"),
    "mscorlib": b"mscorlib",
    "UnityFS": b"UnityFS",
    "StageInfo": b"StageInfo\x00",
}

def ctx(buf, idx, enc):
    a = max(0, idx-40); b = min(len(buf), idx+200)
    chunk = buf[a:b]
    if enc == "u16":
        try: return chunk.decode("utf-16-le","replace")
        except: return repr(chunk)
    return chunk.decode("latin-1","replace")

hits_total = {}
scanned = 0
for (s,e,perms,rss) in regions[:400]:
    length = e - s
    if length <= 0 or length > 400*1024*1024: continue
    pages = length // 4096
    skip = s // 4096
    data = sh([ADB, "exec-out", "su", "0", "toybox", "dd",
               f"if=/proc/{pid}/mem", "bs=4096", f"skip={skip}", f"count={pages}",
               "conv=noerror,sync"], binary=True)
    scanned += 1
    for name, nd in needles.items():
        c = data.count(nd)
        if c:
            hits_total[name] = hits_total.get(name,0) + c
            idx = data.find(nd)
            enc = "u16" if name.endswith("u16") or name=="url_utf16" else "u8"
            print(f"[{hex(s)} {perms} rss={rss}KB] {name} x{c}  ctx: {ctx(data, idx, enc)[:160]!r}")
print("scanned", scanned, "regions; totals:", hits_total)
