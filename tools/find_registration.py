# -*- coding: utf-8 -*-
import struct, sys, io
sys.stdout = io.TextIOWrapper(sys.stdout.buffer, encoding="utf-8")

IMG = r"E:\gameqifei\dumped\libil2cpp_dumpfix.so"
BASE = int(open(r"E:\gameqifei\dumped\libil2cpp_live.base.txt").read().strip(), 16)
data = open(IMG, "rb").read()
N = len(data)
print("image size", hex(N), "base", hex(BASE))

def u64(o): return struct.unpack_from("<Q", data, o)[0] if 0 <= o <= N-8 else 0
def u32(o): return struct.unpack_from("<I", data, o)[0] if 0 <= o <= N-4 else 0
def valid(p): return BASE <= p < BASE+N
def foff(p): return p - BASE
def cstr(o, maxlen=64):
    e = data.find(b"\x00", o, o+maxlen)
    if e < 0: return None
    try: return data[o:e].decode("ascii")
    except: return None

# ---- MetadataRegistration: 相邻相等大计数 (fieldOffsetsCount == typeDefinitionsSizesCount) ----
print("\n== scanning MetadataRegistration ==")
def looks_ptr(p): return 0x700000000000 <= p < 0x800000000000 and (p & 7) == 0
mr_cands = []
for o in range(0, N-0x40, 8):
    c1 = u32(o)
    if c1 < 2000 or c1 > 300000: continue
    if u32(o+4) != 0: continue           # padding
    c2 = u32(o+16)
    if c2 != c1: continue
    if u32(o+20) != 0: continue
    p1 = u64(o+8); p2 = u64(o+24)
    if not (looks_ptr(p1) and looks_ptr(p2)): continue
    mr_start = o - 0x50
    inB1 = valid(p1); inB2 = valid(p2)
    mr_cands.append((mr_start, c1, p1, p2, inB1, inB2))
print(f"  candidates: {len(mr_cands)}")
for (st,c,p1,p2,b1,b2) in mr_cands[:15]:
    print(f"  @VA={hex(BASE+st)} count={c} fieldOffsets={hex(p1)}(inB={b1}) typeDefSizes={hex(p2)}(inB={b2})")

# ---- CodeRegistration: codeGenModules 数组(每项首字段->*.dll 名) ----
print("\n== scanning codeGenModules ==")
# 找模块名字符串
mod_names = [b"mscorlib.dll\x00", b"Assembly-CSharp.dll\x00", b"UnityEngine.CoreModule.dll\x00"]
name_vas = {}
for nm in mod_names:
    i = data.find(nm)
    if i >= 0: name_vas[nm] = BASE + i
print("  name VAs:", {k.decode(errors='replace'):hex(v) for k,v in name_vas.items()})

# 找指向这些名字的指针 = codeGenModule.moduleName -> 该 struct 的 VA
mod_struct_vas = set()
for nm, nmva in name_vas.items():
    needle = struct.pack("<Q", nmva)
    pos = 0
    while True:
        j = data.find(needle, pos)
        if j < 0: break
        mod_struct_vas.add(BASE + j)  # 该 struct 起始(其首字段是 moduleName)
        pos = j+1
print("  module struct VAs found:", [hex(v) for v in list(mod_struct_vas)[:6]])

# 找指向 module struct 的指针 = codeGenModules 数组条目
entry_offs = []
for sv in mod_struct_vas:
    needle = struct.pack("<Q", sv)
    pos = 0
    while True:
        j = data.find(needle, pos)
        if j < 0: break
        entry_offs.append(j)
        pos = j+1
entry_offs.sort()
# 找最长连续(步长8)的游程 = codeGenModules 数组
best = []
cur = []
for i,o in enumerate(entry_offs):
    if cur and o - cur[-1] == 8:
        cur.append(o)
    else:
        if len(cur) > len(best): best = cur
        cur = [o]
if len(cur) > len(best): best = cur
if best:
    arr_off = best[0]; arr_va = BASE + arr_off
    print(f"  codeGenModules array VA={hex(arr_va)} entries(min)={len(best)}")
    # 找 (count, arr_va) 对
    needle = struct.pack("<Q", arr_va)
    pos=0
    while True:
        j = data.find(needle, pos)
        if j<0: break
        cnt = u32(j-8)
        print(f"    ptr-to-array at VA={hex(BASE+j)}  preceding count@-8={cnt} (codeGenModulesCount?)")
        pos=j+1
else:
    print("  no codeGenModules array run found")
