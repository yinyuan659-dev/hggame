# -*- coding: utf-8 -*-
import struct, sys, io, zipfile
sys.stdout = io.TextIOWrapper(sys.stdout.buffer, encoding="utf-8")
APK=r"E:\gameqifei\newapk\extracted\config.arm64_v8a.apk"
d=zipfile.ZipFile(APK).read("lib/arm64-v8a/libil2cpp.so")
print("so size", len(d))
# ELF64 header
e_phoff=struct.unpack_from("<Q",d,0x20)[0]; e_phnum=struct.unpack_from("<H",d,0x38)[0]
# parse program headers to find PT_DYNAMIC (type=2)
PT_DYNAMIC=2
dyn=None
for i in range(e_phnum):
    o=e_phoff+i*0x38
    p_type=struct.unpack_from("<I",d,o)[0]
    p_offset=struct.unpack_from("<Q",d,o+8)[0]
    p_vaddr=struct.unpack_from("<Q",d,o+16)[0]
    p_filesz=struct.unpack_from("<Q",d,o+32)[0]
    if p_type==PT_DYNAMIC:
        dyn=(p_offset,p_vaddr,p_filesz)
print("PT_DYNAMIC", dyn)
# build vaddr->offset mapping from PT_LOAD
loads=[]
for i in range(e_phnum):
    o=e_phoff+i*0x38
    if struct.unpack_from("<I",d,o)[0]==1:  # PT_LOAD
        po=struct.unpack_from("<Q",d,o+8)[0]; pv=struct.unpack_from("<Q",d,o+16)[0]; pf=struct.unpack_from("<Q",d,o+32)[0]
        loads.append((pv,po,pf))
def v2o(va):
    for pv,po,pf in loads:
        if pv<=va<pv+pf: return po+(va-pv)
    return None
# parse dynamic entries for SYMTAB, STRTAB, HASH/GNU_HASH, SYMENT
doff=dyn[0]
DT={}
i=doff
while True:
    tag=struct.unpack_from("<q",d,i)[0]; val=struct.unpack_from("<Q",d,i+8)[0]; i+=16
    if tag==0: break
    DT[tag]=val
STRTAB=DT.get(5); SYMTAB=DT.get(6); SYMENT=DT.get(11,24); GNUHASH=DT.get(0x6ffffef5); HASH=DT.get(4)
print("STRTAB",hex(STRTAB) if STRTAB else None,"SYMTAB",hex(SYMTAB) if SYMTAB else None,"GNU_HASH",hex(GNUHASH) if GNUHASH else None)
stro=v2o(STRTAB); symo=v2o(SYMTAB)
# determine symbol count via GNU_HASH or by scanning until strtab
# crude: iterate symbols until symtab offset reaches strtab
nsym=(stro-symo)//SYMENT if (stro and symo and stro>symo) else 0
print("approx nsym", nsym)
il2cpp=[]
for k in range(min(nsym, 200000)):
    so=symo+k*SYMENT
    st_name=struct.unpack_from("<I",d,so)[0]
    st_info=d[so+4]; st_shndx=struct.unpack_from("<H",d,so+6)[0]
    st_value=struct.unpack_from("<Q",d,so+8)[0]
    if st_name==0 or st_value==0: continue
    p=stro+st_name
    if p>=len(d): continue
    name=[]
    while p<len(d) and d[p]!=0 and len(name)<96: name.append(d[p]); p+=1
    nm=bytes(name).decode("ascii","replace")
    if nm.startswith("il2cpp_") :
        il2cpp.append((nm, st_value))
print("il2cpp_ exports:", len(il2cpp))
# 诊断：打印前 40 个非空符号名
print("--- raw symbol names (diag) ---")
cnt=0
for k in range(min(nsym,200000)):
    so=symo+k*SYMENT
    st_name=struct.unpack_from("<I",d,so)[0]; st_value=struct.unpack_from("<Q",d,so+8)[0]
    p=stro+st_name
    if p>=len(d) or st_name==0: continue
    name=[]
    while p<len(d) and d[p]!=0 and len(name)<64: name.append(d[p]); p+=1
    nm=bytes(name).decode("ascii","replace")
    if nm:
        print(f"  [{k}] val={hex(st_value)} {nm}")
        cnt+=1
        if cnt>=40: break
# print some that likely touch registration/metadata
want=[x for x in il2cpp if any(k in x[0] for k in ["codegen_register","register","class_from","image","type_get","metadata","runtime_class_init","class_get_type","domain_get_assemblies"])]
for nm,va in want[:40]:
    print(f"  {nm}  RVA={hex(va)}")
print("--- sample all ---")
for nm,va in il2cpp[:20]:
    print(f"  {nm} {hex(va)}")
