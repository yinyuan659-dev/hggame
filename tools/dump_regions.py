# -*- coding: utf-8 -*-
import subprocess, sys, io, os
sys.stdout = io.TextIOWrapper(sys.stdout.buffer, encoding="utf-8")
ADB = r"C:\LDPlayer\LDPlayer9\adb.exe"
PKG = "com.com2usholdings.starsailors.android.google.global.normal"
OUT = r"E:\gameqifei\cdn_mirror\memdump"
os.makedirs(OUT, exist_ok=True)

pid = subprocess.run([ADB,"shell","pidof",PKG],capture_output=True).stdout.decode().strip().split()[0]
print("PID", pid)

# regions to dump (start hex, approx size)
targets = sys.argv[1:] if len(sys.argv)>1 else ["7637d0000000","7637f0000000"]

# get exact ranges from maps
maps = subprocess.run([ADB,"exec-out","su","0","cat",f"/proc/{pid}/maps"],capture_output=True).stdout.decode("utf-8","replace")
ranges = {}
for line in maps.splitlines():
    if "-" in line[:20]:
        a = line.split()[0]
        s = a.split("-")[0]
        ranges[s] = a

for t in targets:
    rng = ranges.get(t)
    if not rng:
        # find region containing t
        ti = int(t,16)
        for s,a in ranges.items():
            lo,hi = a.split("-"); 
            if int(lo,16) <= ti < int(hi,16):
                rng = a; break
    if not rng:
        print("range not found for", t); continue
    lo,hi = rng.split("-")
    s = int(lo,16); e = int(hi,16); length = e-s
    skip = s//4096; pages = length//4096
    outf = os.path.join(OUT, f"region_{lo}.bin")
    print(f"dumping {rng} ({length} bytes) -> {outf}")
    with open(outf,"wb") as f:
        p = subprocess.run([ADB,"exec-out","su","0","toybox","dd",
            f"if=/proc/{pid}/mem","bs=4096",f"skip={skip}",f"count={pages}","conv=noerror,sync"],
            stdout=f)
    print("  size", os.path.getsize(outf))
print("done")
