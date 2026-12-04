# -*- coding: utf-8 -*-
import subprocess, sys, io, re, os
sys.stdout = io.TextIOWrapper(sys.stdout.buffer, encoding="utf-8")
ADB = r"C:\LDPlayer\LDPlayer9\adb.exe"
PKG = "com.com2usholdings.starsailors.android.google.global.normal"
OUT = r"E:\gameqifei\dumped\libil2cpp_live.so"

def sh(args, binary=False):
    r = subprocess.run(args, capture_output=True)
    return r.stdout if binary else r.stdout.decode("utf-8","replace")

pid = sh([ADB,"shell","pidof",PKG]).strip().split()[0]
print("PID", pid)
maps = sh([ADB,"exec-out","su","0","cat",f"/proc/{pid}/maps"])

segs = []  # (start, end, offset, perms)
for line in maps.splitlines():
    if "libil2cpp.so" not in line: continue
    m = re.match(r"^([0-9a-f]+)-([0-9a-f]+) (\S+) ([0-9a-f]+) ", line)
    if not m: continue
    s=int(m.group(1),16); e=int(m.group(2),16); perms=m.group(3); off=int(m.group(4),16)
    segs.append((s,e,off,perms))

# cluster by base = start - offset
clusters = {}
for (s,e,off,perms) in segs:
    base = s - off
    key = min((b for b in clusters if abs(b-base) < 0x10000), default=base)
    clusters.setdefault(key, []).append((s,e,off,perms))

# pick cluster that has a rw- segment (runtime-filled data)
target_base=None
for base, lst in clusters.items():
    if any(p.startswith("rw") for (_,_,_,p) in lst):
        target_base=base; target=lst; break
if target_base is None:
    print("no rw cluster found; clusters:", {hex(k):len(v) for k,v in clusters.items()}); sys.exit(1)

end = max(e for (_,e,_,_) in target)
size = end - target_base
print(f"target base={hex(target_base)} end={hex(end)} size={size} ({size//1024//1024}MB) segs={len(target)}")
for (s,e,off,perms) in sorted(target):
    print(f"  {hex(s)}-{hex(e)} off={hex(off)} {perms}")

# build image
img = bytearray(size)
for (s,e,off,perms) in sorted(target):
    length = e - s
    skip = s//4096; pages = length//4096
    data = sh([ADB,"exec-out","su","0","toybox","dd",
               f"if=/proc/{pid}/mem","bs=4096",f"skip={skip}",f"count={pages}","conv=noerror,sync"], binary=True)
    pos = s - target_base
    img[pos:pos+len(data)] = data[:max(0,size-pos)]
    print(f"  wrote {len(data)} bytes at off {hex(pos)} from {hex(s)}")

with open(OUT,"wb") as f:
    f.write(img)
print("saved", OUT, os.path.getsize(OUT), "base=", hex(target_base))
# save base for dumper
open(r"E:\gameqifei\dumped\libil2cpp_live.base.txt","w").write(hex(target_base))
