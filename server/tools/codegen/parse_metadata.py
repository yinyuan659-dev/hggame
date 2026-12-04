#!/usr/bin/env python3
"""
IL2CPP global-metadata (v31) parser for Star Sailors.

Reads the *decrypted* metadata dump and writes meta.json containing, for every
type in the namespaces the server cares about:
  - namespace / name / parent / declaring type / enum + valuetype flags
  - properties with the exact type of their getter (resolved through the
    typedef byval type index, so no native binary is needed)
  - fields with their raw type index and decoded constant default value

Type indices that are not a plain typedef (generic instances, arrays) cannot be
resolved from metadata alone; they are emitted as {"k":"x","i":<typeIndex>} so
that gen_csharp.py can cluster them and apply naming rules.

Usage: python parse_metadata.py [metadata.dat] [meta.json]
"""
import json
import struct
import sys
from pathlib import Path

HERE = Path(__file__).resolve().parent
DEFAULT_META = HERE.parents[2] / "dumped" / "global-metadata-decrypted.dat"

NAMESPACES = (
    "SharedDataDef", "Shared.Packet", "Packet.Req", "Packet.Res", "SharedLib",
    "Sailor.Table.Client", "Sailor.Table.Shared", "CommonDef", "PacketEnum",
    "Chat2C", "C2Chat", "RemoteClient", "TcpServer",
)


def want(ns: str) -> bool:
    return any(ns == n or ns.startswith(n + ".") for n in NAMESPACES)


class Meta:
    def __init__(self, path):
        self.d = Path(path).read_bytes()
        magic, version = struct.unpack_from("<Ii", self.d, 0)
        if magic != 0xFAB11BAF:
            raise SystemExit("bad magic %#x (metadata still encrypted?)" % magic)
        if version != 31:
            raise SystemExit("unsupported metadata version %d" % version)
        h = struct.unpack_from("<60i", self.d, 8)
        names = [
            "stringLiteral", "stringLiteralData", "string", "events", "properties",
            "methods", "parameterDefaultValues", "fieldDefaultValues",
            "fieldAndParameterDefaultValueData", "fieldMarshaledSizes", "parameters",
            "fields", "genericParameters", "genericParameterConstraints",
            "genericContainers", "nestedTypes", "interfaces", "vtableMethods",
            "interfaceOffsets", "typeDefinitions", "images", "assemblies",
        ]
        self.sec = {n: (h[i * 2], h[i * 2 + 1]) for i, n in enumerate(names)}

    def s(self, idx):
        o = self.sec["string"][0] + idx
        e = self.d.index(b"\0", o)
        return self.d[o:e].decode("utf-8", "replace")

    def table(self, name, fmt):
        off, size = self.sec[name]
        sz = struct.calcsize(fmt)
        if size % sz:
            raise SystemExit("section %s size %d not multiple of %d" % (name, size, sz))
        return [struct.unpack_from(fmt, self.d, off + i * sz) for i in range(size // sz)]

    # --- compressed integer decoding (metadata v29+) -------------------
    def cu32(self, o):
        b = self.d[o]
        if b & 0x80 == 0:
            return b, o + 1
        if b & 0xC0 == 0x80:
            return ((b & ~0x80) << 8) | self.d[o + 1], o + 2
        if b & 0xE0 == 0xC0:
            return ((b & ~0xC0) << 24) | (self.d[o + 1] << 16) | (self.d[o + 2] << 8) | self.d[o + 3], o + 4
        if b == 0xF0:
            return struct.unpack_from("<I", self.d, o + 1)[0], o + 5
        if b == 0xFE:
            return 0xFFFFFFFE, o + 1
        if b == 0xFF:
            return 0xFFFFFFFF, o + 1
        raise ValueError("bad compressed int")

    def ci32(self, o):
        v, o = self.cu32(o)
        if v == 0xFFFFFFFF:
            return -(2 ** 31), o
        neg = v & 1
        v >>= 1
        return (-(v + 1) if neg else v), o

    def default_value(self, type_name, data_index):
        if data_index < 0:
            return None
        o = self.sec["fieldAndParameterDefaultValueData"][0] + data_index
        d = self.d
        try:
            if type_name == "System.Int32":
                return self.ci32(o)[0]
            if type_name == "System.UInt32":
                return self.cu32(o)[0]
            if type_name == "System.Boolean":
                return bool(d[o])
            if type_name == "System.Byte":
                return d[o]
            if type_name == "System.SByte":
                return struct.unpack_from("<b", d, o)[0]
            if type_name == "System.Int16":
                return struct.unpack_from("<h", d, o)[0]
            if type_name in ("System.UInt16", "System.Char"):
                return struct.unpack_from("<H", d, o)[0]
            if type_name == "System.Int64":
                return struct.unpack_from("<q", d, o)[0]
            if type_name == "System.UInt64":
                return struct.unpack_from("<Q", d, o)[0]
            if type_name == "System.Single":
                return struct.unpack_from("<f", d, o)[0]
            if type_name == "System.Double":
                return struct.unpack_from("<d", d, o)[0]
            if type_name == "System.String":
                n, o2 = self.ci32(o)
                return d[o2:o2 + n].decode("utf-8", "replace") if n >= 0 else None
        except Exception:
            return None
        return None


def main():
    src = sys.argv[1] if len(sys.argv) > 1 else DEFAULT_META
    dst = Path(sys.argv[2]) if len(sys.argv) > 2 else HERE / "meta.json"
    m = Meta(src)

    tdefs = m.table("typeDefinitions", "<IIiiiiiIiiiiiiii8HII")
    fields = m.table("fields", "<IiI")
    fdefs = m.table("fieldDefaultValues", "<iii")
    props = m.table("properties", "<IiiII")
    methods = m.table("methods", "<IiiIiiIHHHH")
    nested = m.table("nestedTypes", "<i")

    full = []          # full name per typedef index
    byval = {}         # plain type index -> typedef index
    for i, t in enumerate(tdefs):
        full.append(None)
    # resolve declaring types first so nested names are qualified
    simple = [(m.s(t[1]), m.s(t[0])) for t in tdefs]
    declaring_of = {}
    for i, t in enumerate(tdefs):
        byval[t[2]] = i
    for i, t in enumerate(tdefs):
        if t[3] >= 0 and t[3] in byval:
            declaring_of[i] = byval[t[3]]

    def fullname(i, depth=0):
        if full[i] is not None:
            return full[i]
        ns, name = simple[i]
        if i in declaring_of and depth < 8:
            r = fullname(declaring_of[i], depth + 1) + "." + name
        else:
            r = (ns + "." + name) if ns else name
        full[i] = r
        return r

    for i in range(len(tdefs)):
        fullname(i)

    def tref(type_index):
        if type_index in byval:
            return {"k": "d", "n": full[byval[type_index]], "t": byval[type_index]}
        return {"k": "x", "i": type_index}

    default_by_field = {f[0]: (f[1], f[2]) for f in fdefs}

    out_types = []
    stats = {"props": 0, "props_resolved": 0}
    for i, t in enumerate(tdefs):
        ns_own = simple[i][0]
        root = i
        while root in declaring_of:
            root = declaring_of[root]
        ns = simple[root][0]
        if not want(ns):
            continue
        (name_i, ns_i, byval_i, decl_i, parent_i, elem_i, gc_i, flags,
         field_start, method_start, event_start, prop_start, nested_start,
         iface_start, vt_start, io_start, method_count, prop_count, field_count,
         event_count, nested_count, vt_count, iface_count, io_count, bitfield, token) = t
        is_value = bool(bitfield & 1)
        is_enum = bool(bitfield & 2)
        parent = tref(parent_i) if parent_i >= 0 else None

        flds = []
        for fi in range(field_start, field_start + field_count) if field_start >= 0 else []:
            fname_i, ftype, ftoken = fields[fi]
            fname = m.s(fname_i)
            entry = {"n": fname, "ti": ftype}
            if fi in default_by_field:
                dti, ddata = default_by_field[fi]
                dref = tref(dti)
                entry["dt"] = dref.get("n")
                if dref["k"] == "d":
                    entry["v"] = m.default_value(dref["n"], ddata)
            flds.append(entry)

        prps = []
        for pi in range(prop_start, prop_start + prop_count) if prop_start >= 0 else []:
            pname_i, get, set_, attrs, ptoken = props[pi]
            pname = m.s(pname_i)
            ptype = None
            is_static = False
            if get >= 0:
                md = methods[method_start + get]
                ptype = tref(md[2])
                is_static = bool(md[7] & 0x10)
            elif set_ >= 0:
                md = methods[method_start + set_]
                is_static = bool(md[7] & 0x10)
            stats["props"] += 1
            if ptype and ptype["k"] == "d":
                stats["props_resolved"] += 1
            prps.append({"n": pname, "t": ptype, "s": is_static, "g": get >= 0, "w": set_ >= 0})

        out_types.append({
            "i": i, "ns": ns, "ownNs": ns_own, "name": simple[i][1], "full": full[i],
            "parent": parent, "enum": is_enum, "value": is_value,
            "abstract": bool(flags & 0x80), "interface": bool(flags & 0x20),
            "generic": gc_i >= 0,
            "declaring": full[declaring_of[i]] if i in declaring_of else None,
            "elem": tref(elem_i).get("n") if is_enum and elem_i >= 0 else None,
            "fields": flds, "props": prps,
        })

    # byval type index of every typedef, sorted. The type table is ordered by type
    # name with the attribute variants of a type right behind its plain entry, so a
    # field's type index (which carries field attributes) resolves to the nearest
    # entry at or below it. Indices below the first entry are arrays / generics.
    anchors = sorted((t[2], full[i]) for i, t in enumerate(tdefs))
    dst.write_text(json.dumps({"types": out_types, "anchors": anchors}, ensure_ascii=False), encoding="utf-8")
    print("typedefs=%d exported=%d props=%d resolved=%d -> %s" % (
        len(tdefs), len(out_types), stats["props"], stats["props_resolved"], dst))


if __name__ == "__main__":
    main()
