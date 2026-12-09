#!/usr/bin/env python3
"""Attach to running Eternium on LDPlayer and dump decrypted libs3e_android.so.

Assumes game already launched & past pairip (so VM decrypted init ctors).
We attach (not spawn, to avoid anti-frida) and read the mapped libs3e image.
"""
import sys, os, time, json
import frida

DEV_ID = "emulator-5554"
PKG = "com.makingfun.mageandminions"
HERE = os.path.dirname(os.path.abspath(__file__))

JS = r"""
"use strict";
function modBy(sub){
  var mods = Process.enumerateModules();
  for (var i=0;i<mods.length;i++){ if (mods[i].name.indexOf(sub)!==-1) return mods[i]; }
  return null;
}
function dumpMod(s3e){
  var size=s3e.size, base=s3e.base;
  // read in chunks to avoid unreadable pages aborting whole read
  var CH=0x1000, buf=[];
  var full=new File("/data/local/tmp/s3e_decrypted.bin","wb");
  var ok=0, bad=0;
  for (var off=0; off<size; off+=CH){
    var n=Math.min(CH, size-off);
    try {
      var b=Memory.readByteArray(base.add(off), n);
      full.write(b); ok++;
    } catch(e){
      // write zeros for unreadable page
      var z=new Uint8Array(n);
      full.write(z.buffer); bad++;
    }
  }
  full.close();
  send({event:"dumped", base:base.toString(), size:size, ok:ok, bad:bad,
        name:s3e.name, path:s3e.path});
}
function main(){
  var s3e = modBy("libs3e_android");
  var pc  = modBy("pairipcore");
  send({event:"mods", s3e: s3e?(s3e.base.toString()+" sz="+s3e.size):null,
        pairip: pc?pc.base.toString():null});
  if (!s3e){ send({event:"err", msg:"libs3e not mapped"}); return; }
  dumpMod(s3e);
}
rpc.exports = { go: main };
setImmediate(main);
"""

def main():
    # arg: optional pid to attach directly
    arg_pid = None
    if len(sys.argv) > 1:
        arg_pid = int(sys.argv[1])
    try:
        dev = frida.get_device(DEV_ID, timeout=5)
    except Exception:
        dev = frida.get_usb_device(timeout=5)
    print("[*] device:", dev.id)

    pid = arg_pid
    if pid is None:
        try:
            for p in dev.enumerate_processes():
                if p.name == PKG or PKG in p.name:
                    pid = p.pid; break
        except Exception as e:
            print("[!] enumerate failed:", e)
    if pid is None:
        print("[-] game process not found; pass pid as arg"); sys.exit(2)
    print("[*] attaching pid", pid)

    done = {"v": False}
    def on_msg(m, data):
        if m.get("type") == "send":
            p = m["payload"]
            print("[js]", json.dumps(p, ensure_ascii=False))
            if p.get("event") == "dumped":
                done["v"] = True
        elif m.get("type") == "error":
            print("[js-error]", m.get("stack") or m.get("description"))

    session = dev.attach(pid)
    script = session.create_script(JS)
    script.on("message", on_msg)
    script.load()
    # wait for dump
    for _ in range(60):
        if done["v"]: break
        time.sleep(0.5)
    time.sleep(1)
    session.detach()
    print("[*] done=", done["v"])

if __name__ == "__main__":
    main()
