# Agent4 decrypt-then-patch — LIVE RUN RESULT (2026-12-09)

**Status: libs3e seam BROKEN. Decrypt confirmed, pairip severed, patched split built.**

## What ran (LDPlayer9 emulator-5554, rooted, x86_64+houdini ARM)

1. Original MF-signed, Play-licensed install already present → launched game.
   - Game reached **playable Main** (char "Muna", Spiritwalker) → pairip fully passed, VM decrypted libs3e ctors in memory.
2. frida (x86_64 frida-server 17.30) can't see ARM houdini modules → switched to **/proc/pid/mem dd dump**.
3. Mapped `libs3e_android.so` base = `0x0b9bc000`. Dumped decrypted ctor window file `0xc000..0x19000` (13 pages).
   - **Decrypt confirmed**: ctor @0xd45c on-disk `3c4fc6f1 0c280ab5...` (cipher) → in-mem `28309fe5 00c0a0e3...` (valid ARM).
4. `bake_decrypted_s3e.py --sever`:
   - Baked 50928 decrypted bytes into ELF.
   - ctor decrypt check OK (0xd45c, 0xd498).
   - DT_NEEDED `libpairipcore.so` → `libc.so`.
   - `ExecuteProgram` dynsym → WEAK.
   - DT_INIT `0xf5000` (file+0xc5000) `12482de9` → `bx lr`.
5. `pipeline_decrypt_then_patch.py` → repacked v7a split, dropped Amazon IAP so.
6. Extra: dropped now-dead `libpairipcore.so` from split.

## Artifacts (tools/eternium/pairip_agents/agent4_s3e_seam/)
| File | What |
|---|---|
| `libs3e_orig.so` | on-disk original (2754980 B) |
| `s3e_ctor_mem.bin` | decrypted ctor window from /proc/mem (53248 B) |
| `s3e_dump_full.bin` | orig with decrypted window spliced |
| `libs3e_android_patched.so` / `out/libs3e_android_plain_severed.so` | decrypted + severed s3e |
| `out/config.armeabi_v7a.clean.apk` | v7a split: patched s3e, no pairipcore, no Amazon IAP |
| `run_dump.py` `dump_mem_region.sh` `probe_maps.sh` | repeatable dump tooling |

## Remaining to a working no-Play APK
1. **Peel base.apk** Manifest: drop `com.pairip.application.Application`, `android:appComponentFactory`, `LicenseActivity` (prior work in `eternium_bbuild`).
2. Merge: peeled base + `config.armeabi_v7a.clean.apk` + en + mdpi + assets.
3. `zipalign` + `apksigner` (self cert).
4. `install-multiple` on **no-Play / non-Huawei** device → verify Main + private server.
5. Point network to private server (gameserverurl / network_security_config CA).

## Merge + install test (same session)
- Peeled base (`eternium_bbuild/signed/base.apk`, Manifest already stripped of pairip Application / appComponentFactory / LicenseActivity) + patched v7a split + en/mdpi/assets, debug-signed, `install-multiple` → **Success**.
- Launch → **SIGSEGV at libs3e load**, `fault addr 0xbf08`, crash in `libhoudini.so` while running libs3e init. Same crash for both variants:
  - v1: sever (DT_NEEDED→libc, ExecuteProgram WEAK, DT_INIT bx lr)
  - v2: keep link + stub libpairipcore (ExecuteProgram→ret0, its 2 anti-tamper ctors neutered) + DT_INIT bx lr
  → identical crash ⇒ not an ExecuteProgram-link issue.

## ROOT CAUSE (hard evidence) — 打法乙 decrypt-then-bake does NOT work
- Peeled libs3e loads at base **0x0b4bc000**; the dump was taken with libs3e at **0x0b9bc000** (tombstone + /proc/maps).
- The decrypted ctor window contains **8 absolute pointers tied to the dump-time base** (e.g. `0x0b9ce793`, `0x0b9c0000`, `0x0b940000`, `0x0b90e280`).
- ⇒ **pairip's DT_INIT VM program applies load-base-dependent relocations/fixups to the decrypted ctors at runtime.** Static bake freezes dump-time addresses → at any other load base they are stale → deref `0xbf08` → SIGSEGV.
- This is intrinsic: you cannot statically bake pairip-decrypted code because it is relocated per load address by the VM.

## Verdict
- **打法乙 (decrypt-then-bake) is a dead end** for this title: the VM both decrypts AND relocates the s3e init at runtime; a static plaintext copy is base-locked and crashes on reload.
- **Pivot to 打法甲-B**: keep the REAL libpairipcore VM (so it decrypts+relocates at the real runtime base) and only **NOP the signature tamper trap** so a resigned APK does not self-crash. That is exactly Agent3's task (`agent3_RESULT.md`). The clean peel can still drop the pairip *Java* entry; the native VM stays.
- Artifacts from this run (patched libs3e, stub pairipcore, dumps, scripts) remain for reference but are superseded by the 甲-B direction.
