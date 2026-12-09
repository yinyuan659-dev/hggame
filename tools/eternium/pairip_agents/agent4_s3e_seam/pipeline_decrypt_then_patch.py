# -*- coding: utf-8 -*-
"""
Orchestrator for the recommended libs3e seam fix: decrypt-then-patch.

Steps this script automates once you have a decrypted dump:
  bake_decrypted_s3e.py --sever  →  libs3e_android_plain_severed.so
  (optional) repack into config.armeabi_v7a.apk

Prereq (manual — needs ORIGINAL signature + licensed install):
  1. adb shell / frida with frida_dump_decrypted_s3e.js
  2. adb pull /data/local/tmp/s3e_decrypted_*.bin ./s3e_decrypted.bin

Example:
  python pipeline_decrypt_then_patch.py \\
      --orig-apk C:/.../config.armeabi_v7a.apk \\
      --dump ./s3e_decrypted.bin \\
      --outdir ./out
"""
from __future__ import annotations

import argparse
import subprocess
import sys
import zipfile
from pathlib import Path

HERE = Path(__file__).resolve().parent
LIB = "lib/armeabi-v7a/libs3e_android.so"


def run(cmd: list[str]) -> None:
    print("+", " ".join(cmd))
    subprocess.check_call(cmd)


def main() -> int:
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("--orig-apk", type=Path, required=True)
    ap.add_argument("--dump", type=Path, required=True)
    ap.add_argument("--outdir", type=Path, required=True)
    ap.add_argument("--python", default=sys.executable)
    args = ap.parse_args()

    args.outdir.mkdir(parents=True, exist_ok=True)
    orig_so = args.outdir / "libs3e_android_orig.so"
    with zipfile.ZipFile(args.orig_apk) as z:
        orig_so.write_bytes(z.read(LIB))

    out_so = args.outdir / "libs3e_android_plain_severed.so"
    run(
        [
            args.python,
            str(HERE / "bake_decrypted_s3e.py"),
            "--orig",
            str(orig_so),
            "--dump",
            str(args.dump),
            "--out",
            str(out_so),
            "--sever",
        ]
    )

    out_apk = args.outdir / "config.armeabi_v7a.decrypted.apk"
    zin = zipfile.ZipFile(args.orig_apk)
    with zipfile.ZipFile(out_apk, "w") as zout:
        for item in zin.infolist():
            if item.filename.startswith("META-INF/"):
                continue
            raw = zin.read(item.filename)
            if item.filename == LIB:
                raw = out_so.read_bytes()
            # Drop Amazon IAP helper that also pulls pairip (optional safety)
            if item.filename.endswith("libs3eAmazonInAppPurchasing.so"):
                print("dropping", item.filename)
                continue
            zi = zipfile.ZipInfo(item.filename, date_time=item.date_time)
            zi.compress_type = item.compress_type
            zi.external_attr = item.external_attr
            zout.writestr(zi, raw)
    print("wrote", out_apk)
    print(
        "\nNext: merge into peel base (no pairip Application / appComponentFactory),\n"
        "      zipalign + apksigner, install on non-Huawei test device."
    )
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
