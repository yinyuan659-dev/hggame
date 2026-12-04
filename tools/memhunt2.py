# -*- coding: utf-8 -*-
import subprocess, sys, io, re, struct
sys.stdout = io.TextIOWrapper(sys.stdout.buffer, encoding="utf-8")
ADB = r"C:\LDPlayer\LDPlayer9\adb.exe"
PKG = "com.com2usholdings.starsailors.android.google.global.normal"

def sh(args, binary=False):
    r = subprocess.run(args, capture_output=True)
    return r.stdout if binary else r.stdout.decode("utf-8","replace")

pid = sh([ADB,"shell","pidof",PKG]).strip().split()[0]
print("PID", pid)
smaps = sh([ADB,"exec-out","su","0","cat",f"/proc/{pid}/smaps"])

# parse regions with Rss>32KB, readable, skip kernel + huge reserved
regions=[]; cur=None
for line in smaps.splitlines():
    m=re.match(r"^([0-9a-f]+)-([0-9a-f]+) (\S+) ",line)
    if m:
        cur=[int(m.group(1),16),int(m.group(2),16),m.group(3)]
    elif line.startswith("Rss:") and cur:
        rss=int(line.split()[1])
        s,e,perms=cur
        if perms[0]=="r" and s<0x800000000000 and (e-s)<=0xA000000:
            regions.append((s,e,perms,rss))
        cur=None
print("regions to dump:", len(regions), "total MB:", sum(e-s for s,e,_,_ in regions)//1024//1024)

# dump all into memory: list of (start, bytes) + 存盘快照
import json, os
SNAP=r"E:\gameqifei\dumped\memsnap.bin"; IDX=r"E:\gameqifei\dumped\memsnap.idx.json"
chunks=[]
idx=[]
with open(SNAP,"wb") as sf:
    for (s,e,perms,rss) in regions:
        length=e-s; skip=s//4096; pages=length//4096
        d=sh([ADB,"exec-out","su","0","toybox","dd",f"if=/proc/{pid}/mem","bs=4096",f"skip={skip}",f"count={pages}","conv=noerror,sync"],binary=True)
        if d:
            fo=sf.tell(); sf.write(d); idx.append([s,fo,len(d)]); chunks.append((s,d))
json.dump(idx, open(IDX,"w"))
print("dumped chunks:", len(chunks), "snapshot saved", os.path.getsize(SNAP)//1024//1024,"MB")

def find_all(needle):
    res=[]
    for (s,d) in chunks:
        pos=0
        while True:
            j=d.find(needle,pos)
            if j<0: break
            res.append(s+j); pos=j+1
    return res

def read_at(va, n):
    for (s,d) in chunks:
        if s<=va<s+len(d):
            off=va-s
            return d[off:off+n]
    return None

# ---- codeGenModules via module name pointer chain ----
print("\n== codeGenModules hunt (full memory) ==")
name_vas = find_all(b"mscorlib.dll\x00")
print("mscorlib.dll copies:", [hex(v) for v in name_vas])
mod_structs=set()
for nv in name_vas:
    for p in find_all(struct.pack("<Q", nv)):
        mod_structs.add(p)  # location holding ptr->name = Il2CppCodeGenModule start
print("module-struct candidates:", [hex(v) for v in list(mod_structs)[:8]])
entries=[]
for sv in mod_structs:
    entries += find_all(struct.pack("<Q", sv))
entries.sort()
best=[]; cur=[]
for o in entries:
    if cur and o-cur[-1]==8: cur.append(o)
    else:
        if len(cur)>len(best): best=cur
        cur=[o]
if len(cur)>len(best): best=cur
if best:
    arr_va=best[0]
    print(f"codeGenModules array VA={hex(arr_va)} min_entries={len(best)}")
    for p in find_all(struct.pack("<Q", arr_va)):
        cnt=struct.unpack_from("<I", read_at(p-8,4) or b'\0\0\0\0',0)[0]
        print(f"  (count,arrayptr) at VA={hex(p)} count@-8={cnt}  -> CodeRegistration tail")
else:
    print("no codeGenModules array")

# ---- MetadataRegistration via adjacent equal counts (full memory) ----
print("\n== MetadataRegistration hunt (full memory) ==")
def looks_ptr(p): return 0x700000000000<=p<0x800000000000 and (p&7)==0
cands=[]
for (s,d) in chunks:
    N=len(d)
    for o in range(0, N-0x28, 8):
        c1=struct.unpack_from("<I",d,o)[0]
        if c1<2000 or c1>300000: continue
        if struct.unpack_from("<I",d,o+4)[0]!=0: continue
        if struct.unpack_from("<I",d,o+16)[0]!=c1: continue
        if struct.unpack_from("<I",d,o+20)[0]!=0: continue
        p1=struct.unpack_from("<Q",d,o+8)[0]; p2=struct.unpack_from("<Q",d,o+24)[0]
        if looks_ptr(p1) and looks_ptr(p2):
            cands.append((s+o, c1, p1, p2))
print("MetaReg field-pair candidates:", len(cands))
for (va,c,p1,p2) in cands[:15]:
    print(f"  fieldOffsetsPair@VA={hex(va)} count={c} p1={hex(p1)} p2={hex(p2)} -> MetaReg start≈{hex(va-0x50)}")
