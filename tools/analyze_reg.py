# -*- coding: utf-8 -*-
import struct, sys, io, json, bisect, mmap
sys.stdout = io.TextIOWrapper(sys.stdout.buffer, encoding="utf-8")

SNAP=r"E:\gameqifei\dumped\memsnap.bin"; IDX=r"E:\gameqifei\dumped\memsnap.idx.json"
META=r"E:\gameqifei\dumped\global-metadata-decrypted.dat"

# ---- typeDefinitionsCount from metadata header ----
md=open(META,"rb").read()
sanity,version=struct.unpack_from("<II",md,0)
# table (offset,size) pairs start at 0x08; typeDefinitions = 20th table (1-based)
def tbl(k): return struct.unpack_from("<ii",md,8+(k-1)*8)
tdoff,tdsize=tbl(20)
print(f"metadata v{version} sanity={hex(sanity)} typeDefinitions off={hex(tdoff)} size={tdsize}")
for szt in (0x5C,0x60,0x58,0x64,0x68):
    if tdsize % szt == 0:
        print(f"  if sizeof=={hex(szt)} -> typeDefCount={tdsize//szt}")
# best guess
typeDefCount=None
for szt in (0x5C,0x60,0x58,0x64,0x68):
    if tdsize % szt==0 and 10000 < tdsize//szt < 40000:
        typeDefCount=tdsize//szt; print("  chosen typeDefCount=",typeDefCount,"(sizeof",hex(szt),")"); break

# ---- snapshot resolver ----
idx=json.load(open(IDX))  # [ [start, fileoff, len], ... ]
idx.sort()
starts=[e[0] for e in idx]
f=open(SNAP,"rb"); blob=mmap.mmap(f.fileno(),0,access=mmap.ACCESS_READ)
def region_of(va):
    i=bisect.bisect_right(starts,va)-1
    if i<0: return None
    s,fo,ln=idx[i]
    if s<=va<s+ln: return (s,fo,ln)
    return None
def rd(va,n):
    r=region_of(va)
    if not r: return None
    s,fo,ln=r; off=va-s
    if off+n>ln: return None
    return blob[fo+off:fo+off+n]
def u64(va):
    b=rd(va,8); return struct.unpack("<Q",b)[0] if b else None
def u32(va):
    b=rd(va,4); return struct.unpack("<I",b)[0] if b else None
def resolvable(p): return p is not None and 0x700000000000<=p<0x800000000000 and region_of(p) is not None

# ---- robust MetadataRegistration validation ----
print("\n== validating MetadataRegistration (8 pairs, fieldOffsetsCount==typeDefCount) ==")
found=[]
for (s,fo,ln) in idx:
    base=s
    data=blob[fo:fo+ln]
    L=len(data)
    for o in range(0, L-0x28, 8):
        c=struct.unpack_from("<I",data,o)[0]
        if c<8000 or c>40000: continue
        if struct.unpack_from("<I",data,o+4)[0]!=0: continue
        if struct.unpack_from("<I",data,o+16)[0]!=c: continue
        # pairs: this is fieldOffsets(idx5) & typeDefSizes(idx6); MetaReg start = va - 5*16
        va=base+o
        mr=va-0x50
        # validate all 8 pairs resolvable pointers
        ok=True; pairs=[]
        for k in range(8):
            cc=u32(mr+k*16); pp=u64(mr+k*16+8)
            if cc is None or pp is None: ok=False; break
            pairs.append((cc,pp))
            # pointer must be resolvable or zero
            if pp!=0 and not resolvable(pp): ok=False; break
        if not ok: continue
        # types pair (idx3): count large, ptr->array of resolvable Il2CppType*
        tcount,tptr=pairs[3]
        if tcount<5000 or not resolvable(tptr): continue
        t0=u64(tptr); t1=u64(tptr+8)
        if not (resolvable(t0) and resolvable(t1)): continue
        found.append((mr,pairs))
print("validated MetadataRegistration candidates:",len(found))
for (mr,pairs) in found[:5]:
    print("  MetadataRegistration VA=",hex(mr))
    labels=["genericClasses","genericInsts","genericMethodTable","types","methodSpecs","fieldOffsets","typeDefSizes","metadataUsages"]
    for (lab,(cc,pp)) in zip(labels,pairs):
        print(f"     {lab}: count={cc} ptr={hex(pp)}")
