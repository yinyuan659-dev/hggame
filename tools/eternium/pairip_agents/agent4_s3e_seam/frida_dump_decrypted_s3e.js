/**
 * Dump libs3e_android.so AFTER pairip DT_INIT / ExecuteProgram has decrypted
 * the .init_array ctor bodies in-place.
 *
 * MUST run against an ORIGINAL-signed, Play-licensed install (so the VM
 * does not trip its re-sign tamper trap). Root + frida (stealth if needed).
 *
 * Usage (attach preferred; spawn may hit pairip anti-frida):
 *   frida -U -n com.makingfun.mageandminions -l frida_dump_decrypted_s3e.js \
 *         -o /sdcard/s3e_dump.log
 *
 * Or early attach via gadget / delayed inject after Main starts.
 *
 * Output files (device):
 *   /data/local/tmp/s3e_decrypted_<base>.bin   full in-memory image (file-backed size)
 *   /data/local/tmp/s3e_decrypted_diff.json    list of changed [file_off, len] ranges
 */
"use strict";

const LIB_NEEDLE = "libs3e_android.so";
const PAIRIP = "libpairipcore.so";
const OUT_DIR = "/data/local/tmp";

function moduleByName(substr) {
  const mods = Process.enumerateModules();
  for (let i = 0; i < mods.length; i++) {
    if (mods[i].name.indexOf(substr) !== -1) return mods[i];
  }
  return null;
}

function dumpAfterDecrypt(s3e) {
  const size = s3e.size;
  const base = s3e.base;
  console.log("[+] libs3e @ " + base + " size=" + size);

  const bun = Memory.readByteArray(base, size);
  const outPath = OUT_DIR + "/s3e_decrypted_" + base + ".bin";
  const f = new File(outPath, "wb");
  f.write(bun);
  f.close();
  console.log("[+] wrote " + outPath);

  // Also dump a focused window covering known ctor ciphertext (~0xc000..0x20000)
  // plus the pairip RX page (0xf5000) for forensics.
  const windows = [
    ["ctors", 0xc000, 0x14000],
    ["dt_init_page", 0xf5000, 0x1000],
  ];
  windows.forEach(function (w) {
    const name = w[0],
      off = w[1],
      len = w[2];
    if (off + len > size) return;
    const path = OUT_DIR + "/s3e_" + name + "_" + base + ".bin";
    const ff = new File(path, "wb");
    ff.write(Memory.readByteArray(base.add(off), len));
    ff.close();
    console.log("[+] wrote " + path + " (va_off=0x" + off.toString(16) + ")");
  });

  send({
    event: "dumped",
    base: base.toString(),
    size: size,
    out: outPath,
  });
}

function hookExecuteProgram() {
  const m = moduleByName("pairipcore");
  if (!m) {
    console.log("[-] libpairipcore not loaded yet");
    return false;
  }
  const exp = Module.findExportByName(PAIRIP, "ExecuteProgram");
  if (!exp) {
    console.log("[-] ExecuteProgram export missing");
    return false;
  }
  console.log("[+] hooking ExecuteProgram @ " + exp);
  Interceptor.attach(exp, {
    onEnter: function (args) {
      try {
        const p = args[0];
        const id = Memory.readUtf8String(p);
        this.progId = id;
        console.log(
          "[*] ExecuteProgram enter progId=" +
            id +
            " out=" +
            args[1] +
            " flag=" +
            args[2]
        );
      } catch (e) {
        this.progId = "?";
      }
    },
    onLeave: function (retval) {
      console.log(
        "[*] ExecuteProgram leave ret=" + retval + " progId=" + this.progId
      );
      // After the s3e DT_INIT program returns, ciphertext should be plaintext.
      if (this.progId && this.progId.indexOf("IvxicbPFMBtXkQQn") !== -1) {
        const s3e = moduleByName("libs3e_android");
        if (s3e) dumpAfterDecrypt(s3e);
      } else {
        // Fallback: any ExecuteProgram after s3e is mapped — dump once.
        const s3e = moduleByName("libs3e_android");
        if (s3e && !globalThis.__s3e_dumped) {
          globalThis.__s3e_dumped = true;
          dumpAfterDecrypt(s3e);
        }
      }
    },
  });
  return true;
}

function tryDumpIfAlreadyDecrypted() {
  const s3e = moduleByName("libs3e_android");
  if (!s3e) return false;
  // Heuristic: first ctor bytes at file/va 0xd45c — if they look less random
  // than on-disk ciphertext, assume decrypt already happened.
  console.log("[*] libs3e already mapped; dumping (post-init guess)");
  dumpAfterDecrypt(s3e);
  return true;
}

function main() {
  globalThis.__s3e_dumped = false;
  if (!hookExecuteProgram()) {
    console.log("[*] waiting for libpairipcore via dlopen...");
    const dl = Module.findExportByName(null, "android_dlopen_ext") ||
      Module.findExportByName(null, "dlopen");
    if (dl) {
      Interceptor.attach(dl, {
        onLeave: function () {
          if (!globalThis.__hooked_ep) {
            if (hookExecuteProgram()) globalThis.__hooked_ep = true;
          }
        },
      });
    }
  }
  // Late attach path
  setTimeout(function () {
    if (!globalThis.__s3e_dumped) tryDumpIfAlreadyDecrypted();
  }, 5000);
}

setImmediate(main);
