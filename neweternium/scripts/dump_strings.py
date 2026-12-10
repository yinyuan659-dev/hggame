#!/usr/bin/env python3
"""Attach to running ORIGINAL Eternium, read all pairip-decrypted string holder
fields via reflection, dump to JSON. Then we bake them into the clean DEX.
"""
import sys, json, time, os
import frida

DEV="emulator-5554"
REFS=r"E:\gameqifei\tools\eternium\pairip_agents\string_refs.json"
OUT=r"E:\gameqifei\tools\eternium\pairip_agents\string_values.json"

JS = r"""
rpc.exports = {
  dump: function(refs) {
    var out = {};
    var missing = [];
    Java.perform(function(){
      for (var cls in refs) {
        var fields = refs[cls];
        var klass;
        try { klass = Java.use(cls); }
        catch(e){ missing.push(cls+" (load:"+e.message+")"); continue; }
        out[cls] = {};
        for (var i=0;i<fields.length;i++){
          var fn = fields[i];
          try {
            var v = klass[fn].value;   // static field access
            out[cls][fn] = (v===null)?null:(""+v);
          } catch(e){
            out[cls][fn] = null;
            missing.push(cls+"."+fn+" ("+e.message+")");
          }
        }
      }
    });
    return {values: out, missing: missing};
  }
};
"""

def main():
    pid = int(sys.argv[1]) if len(sys.argv)>1 else None
    refs = json.load(open(REFS, encoding="utf-8"))
    try:
        dev = frida.get_device(DEV, timeout=5)
    except Exception:
        dev = frida.get_usb_device(timeout=5)
    if pid is None:
        print("[-] need pid arg"); sys.exit(2)
    print("[*] attaching", pid)
    session = dev.attach(pid)
    script = session.create_script(JS)
    script.load()
    res = script.exports_sync.dump(refs)
    vals = res["values"]; missing = res["missing"]
    # stats
    total = sum(len(v) for v in vals.values())
    nonnull = sum(1 for c in vals.values() for x in c.values() if x is not None)
    print("[*] classes:", len(vals), "fields:", total, "non-null:", nonnull, "missing/err:", len(missing))
    json.dump(vals, open(OUT,"w",encoding="utf-8"), ensure_ascii=False, indent=0)
    print("[*] wrote", OUT)
    if missing[:10]:
        print("[!] sample missing:", missing[:10])
    session.detach()

if __name__=="__main__":
    main()
