# Agent4 RESULT — libs3e DT_INIT / ExecuteProgram seam

## Verdict

**Skipping pairip on `libs3e_android.so` is fatal.**  
DT_INIT is not a signature check you can NOP — it is the **decryptor** for Marmalade `.init_array` ctor bodies. Prior peel builds died for that reason, not because the Java peel was incomplete.

**Recommended fix:** **decrypt-then-patch** (bake plaintext ctors from a live original-signed run, then sever pairip).  
Alternatives: clean **Marmalade 8.6.1** `libs3e_android.so` swap, or break the VM signature trap inside real `libpairipcore` (out of scope for this seam agent).

Scripts: `tools/eternium/pairip_agents/agent4_s3e_seam/`.

---

## 1. What was tried (reconstruction)

Sources: `HANDOFF_ETERNIUM.md` §O–§Q, `tools/eternium/patch_*.py` / `analyze_*.py`, `eternium_bbuild`.

### Java peel (worked)

| Step | Action | Result |
|------|--------|--------|
| 1 | Drop `com.pairip.application.Application`, `LicenseActivity`, `FirebaseInitProvider` | Still loads `pairipcore` → **SIGSEGV** in VM (resign trap in `JNI_OnLoad`) |
| 2 | `patch_pairip.py`: `JNI_OnLoad` → `return JNI_VERSION_1_6` @ file `0x87bfc` | Trap gone → **`UnsatisfiedLinkError: executeVM`** (second entry via `appComponentFactory` `<clinit>` → `StartupLauncher`) |
| 3 | Drop Manifest `android:appComponentFactory` | Java pairip fully skipped → crash moves into **`libs3e_android.so` load** |

### Native seam on `libs3e_android.so` (`patch_s3e.py`)

Applied triad (18 bytes vs stock; `ondevice_s3e.so` == patched, **not** a decrypt dump):

1. **DT_NEEDED** `libpairipcore.so` → `libc.so` (`.dynstr` @ `0x5bf7`)
2. **`ExecuteProgram`** dynsym **GLOBAL → WEAK** (info `0x12` → `0x22`)
3. **DT_INIT** trampoline @ VA `0xf5000` / file `0xc5000` first insn → **`bx lr`** (`1eff2fe1`)

→ Still **SIGILL (SI_USER)** under houdini. Tombstone showed `libpairipcore` no longer mapped — failure is inside s3e itself.

### Static map of the seam (reconfirmed this session)

```
libs3e_android.so  (Marmalade v8.6.1 [20171121133931q], armeabi-v7a, 2754980 B)
├─ DT_NEEDED: libpairipcore.so, libz, libdl, liblog, libc
├─ ExecuteProgram UND + JUMP_SLOT @ 0xf4000  (isolated RW page; NOT normal GOT 0xc1e60..)
├─ DT_INIT = 0xf5000  (pairip-injected RX page, file off 0xc5000)
│    trampoline:
│      ip → 0xf4000
│      r0 → 0xf5058  = ASCII "IvxicbPFMBtXkQQn"  (== assets/IvxicbPFMBtXkQQn)
│      r2 = 1
│      blx [ExecuteProgram]
├─ .init_array[0..7] → 0xd45c,0xd498,0xd4ec,0xd504,0xd560,0xd588,0xd5a0,0xd6f4
│    on-disk bodies = ciphertext (Thumb disasm = garbage / wild branches)
└─ libs3eAmazonInAppPurchasing.so also DT_NEEDED pairip + UND ExecuteProgram
   (billing; drop or sever separately — not required for private server)
```

`libAPPmageandminions.so` remains clean (no pairip). Game logic is not the seam.

---

## 2. Root cause of SIGILL / init_array garbage

```
linker loads libs3e
    → runs DT_INIT @ 0xf5000
        → ExecuteProgram("IvxicbPFMBtXkQQn", &out, 1)   # pairip VM program
            → decrypts / patches .init_array ctor code in-place
    → runs .init_array ctors (now valid ARM/Thumb)
```

Two failure modes, both observed:

| Path | What happens |
|------|----------------|
| **NOP DT_INIT / drop pairip / stub ExecuteProgram that no-ops** | Ctors stay **ciphertext** → CPU/houdini hits illegal/nonsense insn → **SIGILL** |
| **Keep real VM, re-sign APK** | VM still decrypts (versionCode-based) but **independent signature tamper trap** fires → **SIGSEGV/SIGILL** |

So §O “just stub ExecuteProgram / NOP the call” was wrong: the call is a **load-time decrypt gate**, not optional glue.  
§P conclusion stands: peel-without-VM only works if ciphertext is already plaintext **before** init_array runs.

---

## 3. Working strategies (ranked for this seam)

### A. Decrypt-then-patch — **best for peel builds** (implemented)

1. Install **original MF-signed** APK with Play license (so VM does not raise).
2. Dump `libs3e_android` **after** `ExecuteProgram(IvxicbPFMBtXkQQn)` returns  
   → `frida_dump_decrypted_s3e.js` (prefer attach; spawn may trip anti-frida).
3. `bake_decrypted_s3e.py --sever` — write plaintext ctor bytes into the ELF, then apply the triad (DT_NEEDED / WEAK / `bx lr`).
4. `pipeline_decrypt_then_patch.py` — repack `config.armeabi_v7a.apk`, drop Amazon IAP SO.
5. Keep Java peel (no pairip Application / appComponentFactory / LicenseActivity).

After this, pairip is not needed at s3e load time; stub optional for leftover helpers.

### B. Clean Marmalade SDK 8.6.1 replacement

- Fingerprint: `Marmalade v8.6.1 [20171121133931q]`, **496** dynsym FUNC exports, hash16 `a33834ac856e86ec`.
- Use `fingerprint_s3e.py game.so sdk/libs3e_android.so` — require no `libpairipcore`, no `ExecuteProgram`, matching export hash (or same version + smoke test with `libAPPmageandminions.so`).
- Hard part: obtaining a **clean** Android `libs3e_android.so` from SDK 8.6.x that matches this build id.

### C. “Proper” stub `libpairipcore` — **not sufficient alone**

`stub_pairipcore/` exports `JNI_OnLoad` / `JNI_OnUnload` / `ExecuteProgram` returning success.  
**Without prior decrypt bake, this still SIGILLs** — it does not run VM program `IvxicbPFMBtXkQQn`.  
Useful only post-bake (if you keep DT_NEEDED) or to satisfy a leftover Amazon SO dependency.

Real “proper stub” = real `libpairipcore` with **only** the resign trap NOPed (Agent/甲 territory), not a link stub.

---

## 4. Delivered scripts

| Path | Role |
|------|------|
| `agent4_s3e_seam/analyze_seam.py` | Map DT_INIT / progId / ctor ciphertext |
| `agent4_s3e_seam/frida_dump_decrypted_s3e.js` | Dump s3e after ExecuteProgram decrypt |
| `agent4_s3e_seam/bake_decrypted_s3e.py` | Diff-bake dump → ELF; optional `--sever` |
| `agent4_s3e_seam/sever_pairip_s3e.py` | Triad sever on `.so` or config APK |
| `agent4_s3e_seam/pipeline_decrypt_then_patch.py` | Bake+sever+repack helper |
| `agent4_s3e_seam/fingerprint_s3e.py` | Clean-SDK replacement checklist |
| `agent4_s3e_seam/stub_pairipcore/` | Post-decrypt link stub + ndk-build jni |
| `agent4_s3e_seam/_probe_seam.py` | One-shot probe used during this pass |

### Immediate next command (once dump exists)

```bat
python tools\eternium\pairip_agents\agent4_s3e_seam\pipeline_decrypt_then_patch.py ^
  --orig-apk C:\Users\Administrator\AppData\Local\Temp\eternium_install\config.armeabi_v7a.apk ^
  --dump s3e_decrypted.bin ^
  --outdir C:\Users\Administrator\AppData\Local\Temp\eternium_bbuild\agent4_out
```

### Blocker for a green peel today

Need a **post-DT_INIT memory dump** of `libs3e_android.so` from an original-signed run. Frida spawn is hostile; use late attach / gadget / non-frida `dd` of `/proc/<pid>/mem` after Main is up. Without that dump (or a clean 8.6.1 SO), the seam cannot be closed offline.

---

## 5. One-line root cause

**pairip encrypts `libs3e` init ctors and decrypts them only via DT_INIT→`ExecuteProgram`; NOP/stub skips decrypt → ciphertext → SIGILL; real VM on resign → tamper trap.**
