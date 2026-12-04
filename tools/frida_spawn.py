# -*- coding: utf-8 -*-
import frida, sys, io, time
sys.stdout = io.TextIOWrapper(sys.stdout.buffer, encoding="utf-8")

PKG = "com.com2usholdings.starsailors.android.google.global.normal"

EARLY_JS = r"""
function getExp(name){
  try { if (Module.findExportByName) { var a=Module.findExportByName(null,name); if(a) return a; } } catch(e){}
  try { if (Module.getGlobalExportByName) { var b=Module.getGlobalExportByName(name); if(b) return b; } } catch(e){}
  try { var c=Module.getExportByName(null,name); if(c) return c; } catch(e){}
  return null;
}

(function(){
  // 1) ptrace -> 恒返回0（破自我 ptrace）
  var p = getExp("ptrace");
  if (p){
    try {
      Interceptor.replace(p, new NativeCallback(function(req,pid,addr,data){ return 0; }, 'long', ['long','long','pointer','pointer']));
      send("ptrace replaced");
    } catch(e){ send("ptrace replace err "+e); }
  } else send("ptrace not found");

  // 2) 自杀函数 no-op（即使被检测也杀不掉）
  var sinks = {
    "_exit":"void", "exit":"void", "abort":"void", "_Exit":"void"
  };
  Object.keys(sinks).forEach(function(n){
    var f=getExp(n); if(!f) return;
    try { Interceptor.replace(f, new NativeCallback(function(){ send("[blocked] "+n); }, 'void', ['int'])); send("blocked "+n); } catch(e){ send("blk err "+n+" "+e); }
  });
  ["kill","raise","pthread_kill","tgkill"].forEach(function(n){
    var f=getExp(n); if(!f) return;
    try { Interceptor.replace(f, new NativeCallback(function(){ send("[blocked] "+n); return 0; }, 'int', ['int','int'])); send("blocked "+n); } catch(e){ send("blk err "+n+" "+e); }
  });

  // 2b) syscall 包装器层：中和 exit/kill 类系统调用号(arm64: exit93 exit_group94 kill129 tkill130 tgkill131)
  var sc = getExp("syscall");
  if (sc){
    try {
      Interceptor.attach(sc, { onEnter(a){
        var n = a[0].toInt32();
        if (n===93||n===94||n===129||n===130||n===131){
          send("[syscall-neutralized] n="+n);
          a[0] = ptr(172); // getpid，无害
        }
      }});
      send("syscall hooked");
    } catch(e){ send("syscall hook err "+e); }
  } else send("syscall not found");

  // 3) 观察加固库
  ["android_dlopen_ext","dlopen"].forEach(function(name){
    var f=getExp(name); if(!f) return;
    Interceptor.attach(f, { onEnter(a){ try{this.n=a[0].readUtf8String();}catch(e){this.n=null;} },
      onLeave(r){ if(this.n && /compatible|hercules|inca|appguard|hvault|secu/i.test(this.n)) send("[dlopen] "+this.n); } });
  });
  send("early hooks installed");
})();
"""

def main():
    dev = frida.get_usb_device(timeout=10)
    pid = dev.spawn([PKG])
    print("spawned pid", pid)
    session = dev.attach(pid)
    dead = {"v": False, "reason": None}
    def on_det(reason, *a):
        dead["v"]=True; dead["reason"]=reason; print("!! DETACHED:", reason)
    session.on("detached", on_det)
    script = session.create_script(EARLY_JS)
    script.on("message", lambda m, d: print("JS:", m.get("payload") if m.get("type")=="send" else m))
    script.load()
    print("early script loaded; resuming...")
    dev.resume(pid)
    for i in range(30):
        time.sleep(1.5)
        if dead["v"]:
            print("died at ~%.1fs reason=%s" % (i*1.5, dead["reason"]))
            return
    print("SURVIVED ~45s — Frida still attached.")

if __name__ == "__main__":
    main()
