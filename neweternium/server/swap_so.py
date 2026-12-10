#!/usr/bin/env python3
"""Replace one .so inside a config split APK with a patched version.
Drops old signature; stores .so uncompressed. Output is unsigned (caller signs).
Usage: swap_so.py <in_apk> <so_entry> <patched_so> <out_apk>
"""
import sys, zipfile, os

def main():
    in_apk, so_entry, patched, out_apk = sys.argv[1:5]
    newdata = open(patched, "rb").read()
    zin = zipfile.ZipFile(in_apk)
    if os.path.exists(out_apk):
        os.remove(out_apk)
    zout = zipfile.ZipFile(out_apk, "w")
    replaced = False
    for item in zin.infolist():
        n = item.filename
        if n.startswith("META-INF/") and n.rsplit(".", 1)[-1] in ("SF", "RSA", "MF", "EC"):
            continue
        data = newdata if n == so_entry else zin.read(n)
        if n == so_entry:
            replaced = True
        if n.endswith(".so"):
            zi = zipfile.ZipInfo(n); zi.compress_type = zipfile.ZIP_STORED
            zi.external_attr = item.external_attr
            zout.writestr(zi, data)
        else:
            zi = zipfile.ZipInfo(n, date_time=item.date_time)
            zi.compress_type = item.compress_type; zi.external_attr = item.external_attr
            zout.writestr(zi, data)
    zin.close(); zout.close()
    print("[*] %s replaced=%s -> %s (%.1f MB)" % (so_entry, replaced, out_apk, os.path.getsize(out_apk)/1048576))

if __name__ == "__main__":
    main()
