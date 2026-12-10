#!/usr/bin/env python3
"""Build a CLEAN arm64 config split for Eternium 1.50.31:
  - replace lib/arm64-v8a/libs3e_android.so with clean 1.5.5 arm64 one
  - drop libpairipcore.so and Amazon IAP lib
  - keep everything else; store .so uncompressed (for extractNativeLibs=false)
Output unsigned apk; caller zipaligns + signs.
"""
import zipfile, os, shutil

WD = r"C:\Users\Administrator\AppData\Local\Temp\eternium_arm64"
SRC = os.path.join(WD, "split_config.arm64_v8a.apk")
CLEAN_LIBS3E = os.path.join(WD, "libs3e_clean_155.so")
OUT = os.path.join(WD, "config.arm64_v8a.clean.apk")

DROP = {
    "lib/arm64-v8a/libpairipcore.so",
    "lib/arm64-v8a/libs3eAmazonInAppPurchasing.so",
}
REPLACE = {
    "lib/arm64-v8a/libs3e_android.so": CLEAN_LIBS3E,
}

def main():
    zin = zipfile.ZipFile(SRC, "r")
    if os.path.exists(OUT):
        os.remove(OUT)
    zout = zipfile.ZipFile(OUT, "w")
    for item in zin.infolist():
        name = item.filename
        if name.startswith("META-INF/") and (name.endswith(".SF") or name.endswith(".RSA") or name.endswith(".MF") or name.endswith(".EC")):
            continue  # drop old signature
        if name in DROP:
            print("  drop   ", name)
            continue
        if name in REPLACE:
            data = open(REPLACE[name], "rb").read()
            print("  replace", name, "->", REPLACE[name], len(data))
        else:
            data = zin.read(name)
        # store .so uncompressed, others keep original compression
        if name.endswith(".so"):
            zi = zipfile.ZipInfo(name)
            zi.compress_type = zipfile.ZIP_STORED
            zi.external_attr = item.external_attr
            zout.writestr(zi, data)
        else:
            ct = item.compress_type
            zi = zipfile.ZipInfo(name, date_time=item.date_time)
            zi.compress_type = ct
            zi.external_attr = item.external_attr
            zout.writestr(zi, data)
    zin.close(); zout.close()
    print("[*] wrote", OUT, round(os.path.getsize(OUT)/1048576,2), "MB")

if __name__ == "__main__":
    main()
