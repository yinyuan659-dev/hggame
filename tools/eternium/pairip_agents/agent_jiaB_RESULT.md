# 打法甲-B (NOP native tamper trap) — LIVE RESULT (2026-12-09)

## Experiment
- Decoded original base.apk (apktool), **stubbed only Java `SignatureCheck.verifyIntegrity` → return-void**, kept everything else (pairip Application, StartupLauncher, VM asset, real libpairipcore).
- Kept `LicenseClient.checkLicense` intact (LDPlayer account owns the game on Play → LVL passes), so the ONLY tamper variable is the resigned APK signature.
- Rebuilt, debug-signed all splits, install-multiple on LDPlayer (emulator-5554, root) → Success.
- Launch → **SIGSEGV during libpairipcore.so load**, `fault addr 0xce800000`.

## Tombstone (tombstone_05)
- Crash PC in **libpairipcore's own VM** anon exec region `[anon:Mem_0x20000000:...] pc 0x5e5045`.
- Backtrace frames all inside libpairipcore.so (base 0x0b4bc000): +0xAF55, +0x4DD50, +0x37BCC.
- `fault addr 0xce800000` "between mapped regions" = a wild pointer **computed from the signature**.

## ROOT CAUSE — signature is woven into the VM computation
- The original MF-signed app reaches Main fine. With a resigned (debug) cert + Java check stubbed, the native VM still fires, but now **derives a garbage address (0xce800000) and dereferences it** → SIGSEGV.
- This is NOT a single boolean "if sig != expected: crash" trap. The APK signing certificate (or its SHA-256) is **used as a key/offset inside the pairip VM arithmetic**. Wrong signature ⇒ every downstream computed pointer is wrong.
- Therefore a single native NOP/branch patch **cannot** fix it: there is no one check to disable; the correct signature *value* is required for the VM to compute valid addresses.

## Verdict for 甲-B
- **打法甲-B (NOP the native tamper trap) is not viable** on this title: the signature feeds VM computation, not a lone comparison. You would have to supply the *original* signing cert value, which you cannot do by resigning (install requires a valid, different cert).

## The path that actually satisfies this constraint
**Container signature-spoof (VirtualApp family / Renjana), NO resign:**
- Run the **original, unmodified APK** (original v2 signing block intact) inside a container that:
  1. bypasses install-time signature verification (runs the apk without OS install), and
  2. **spoofs PackageManager to return the ORIGINAL Making Fun certificate** to the app.
- Then pairip's VM reads the *real* signature → computes correct addresses/keys → decrypts + relocates normally → game runs. **No resign, no VM cracking.**
- Network redirect to private server done inside the container (hosts / network_security_config / CA) — reuses the already-captured mobile protocol (A-line, `CAPTURE_RESULTS.md`).
- Prior status: Renjana cloned Eternium successfully but was flaky on **Honor MagicOS** (WorkManager path bug + anti-VA). **On LDPlayer root / a non-Honor device the VA path is unobstructed** and is now the single highest-probability route.

## VA container validation on LDPlayer (2026-12-09) — BLOCKED by environment
Attempted to validate the recommended VA sig-spoof path on LDPlayer9 (emulator-5554, Android 9, x86_64 + houdini ARM translation):
- **Renjana** (splits + MF-signature spoof, the correct tool): installs, but **crashes on launch loading `libpine.so`** — `SIGSEGV fault 0xdead0000`. Pine's ARM64 ART inline-hook engine is **incompatible with houdini binary translation**. Cannot run on LDPlayer.
- **NewBlackBox** (`top.niunaijun.blackboxa`): launches fine under houdini (different engine), but **cannot clone the split-installed Eternium** — tapping Eternium returns to an **empty list** (silent fail, matches prior finding; NBB ignores split config/assets APKs).
- **Merged single APK** (APKEditor merge of all splits, 555 MB): solves NBB's split limitation, BUT APKEditor **re-signs** → the MF signature is lost. pairip's VM needs the *exact original MF cert* (see 0xce800000 finding), so a re-signed merge cannot satisfy it.

### Why LDPlayer can't validate VA
| VA | splits | MF-sig spoof | houdini-compatible | result |
|----|--------|--------------|--------------------|--------|
| Renjana | ✅ | ✅ | ❌ (Pine/0xdead0000) | crashes |
| NewBlackBox | ❌ | partial | ✅ | can't import Eternium |
| NBB + merged apk | ✅ (merged) | ❌ (re-signed, MF cert lost) | ✅ | sig mismatch → pairip would crash |

**Conclusion: the VA path is sound but needs a REAL arm64 device** (so Pine/Renjana works) that is **not Honor/MagicOS** (which fights VA). LDPlayer's x86+translation fundamentally breaks the inline-hook engine that MF-signature spoofing relies on.

## Summary of eliminated approaches
| Approach | Result |
|---|---|
| 乙 decrypt-then-bake libs3e | DEAD — VM applies load-base relocations; static bake is base-locked → SIGSEGV 0xbf08 |
| 甲-B NOP native trap | DEAD — signature woven into VM arithmetic → wild deref 0xce800000; no single check to NOP |
| **VA container sig-spoof (no resign)** | **RECOMMENDED** — keeps real signature so VM computes correctly; runs native; reuses mobile protocol |
