# -*- coding: utf-8 -*-
import subprocess, sys, io, re, os, zipfile
sys.stdout = io.TextIOWrapper(sys.stdout.buffer, encoding="utf-8")
ADB = r"C:\LDPlayer\LDPlayer9\adb.exe"
PKG = "com.com2usholdings.starsailors.android.google.global.normal"
APK = r"E:\gameqifei\newapk\extracted\config.arm64_v8a.apk"
ENTRY = "lib/arm64-v8a/libil2cpp.so"
OUT = r"E:\gameqifei\dumped\libil2cpp_fixed.so"

def sh(args, binary=False):
    r = subprocess.run(args, capture_output=True)
    return r.stdout if binary else r.stdout.decode("utf-8","replace")

# 1) base = on-disk .so
base = bytearray(zipfile.ZipFile(APK).read(ENTRY))
print("on-disk base size", len(base))

# 2) live segments
pid = sh([ADB,"shell","pidof",PKG]).strip().split()[0]
print("PID", pid)
maps = sh([ADB,"exec-out","su","0","cat",f"/proc/{pid}/maps"])
segs=[]
for line in maps.splitlines():
    if "libil2cpp.so" not in line: continue
    m=re.match(r"^([0-9a-f]+)-([0-9a-f]+) (\S+) ([0-9a-f]+) ",line)
    if not m: continue
    s=int(m.group(1),16); e=int(m.group(2),16); perms=m.group(3); off=int(m.group(4),16)
    segs.append((s,e,off,perms))
# pick the instance (cluster) with rw segments
clusters={}
for (s,e,off,perms) in segs:
    b=s-off; key=min((k for k in clusters if abs(k-b)<0x10000), default=b); clusters.setdefault(key,[]).append((s,e,off,perms))
target=None
for b,lst in clusters.items():
    if any(p.startswith("rw") for (_,_,_,p) in lst): target=lst; break
print("overlay segments:", [(hex(s),hex(off),p) for (s,e,off,p) in sorted(target)])

# 3) overlay each live segment onto base at file offset = off
for (s,e,off,perms) in sorted(target):
    length=e-s; skip=s//4096; pages=length//4096
    data=sh([ADB,"exec-out","su","0","toybox","dd",f"if=/proc/{pid}/mem","bs=4096",f"skip={skip}",f"count={pages}","conv=noerror,sync"],binary=True)
    data=data[:length]
    if off+len(data) > len(base):
        base.extend(b"\x00"*(off+len(data)-len(base)))
    base[off:off+len(data)]=data
    print(f"  overlaid {len(data)} bytes at file off {hex(off)} (from va {hex(s)} {perms})")

open(OUT,"wb").write(base)
print("saved", OUT, os.path.getsize(OUT))
