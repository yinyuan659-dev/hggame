# -*- coding: utf-8 -*-
import frida, sys, io, time
sys.stdout = io.TextIOWrapper(sys.stdout.buffer, encoding="utf-8")
PKG = "com.com2usholdings.starsailors.android.google.global.normal"

JS = r"""
function getExp(name){
  try{ if(Module.findExportByName){var a=Module.findExportByName(null,name); if(a) return a;} }catch(e){}
  try{ if(Module.getGlobalExportByName){var b=Module.getGlobalExportByName(name); if(b) return b;} }catch(e){}
  try{ var c=Module.getExportByName(null,name); if(c) return c; }catch(e){}
  return null;
}
var BAD = /frida|gum-js|gmain|gdbus|linjector|gadget|re\.frida|magisk|xposed|substrate/i;

// 1) ptrace -> 0
(function(){ var p=getExp("ptrace"); if(p){ try{ Interceptor.replace(p,new NativeCallback(function(){return 0;},'long',['long','long','pointer','pointer'])); send("ptrace->0"); }catch(e){ send("ptrace err "+e);} } })();

// 2) strstr / strcasestr 躲字符串检测
["strstr","strcasestr"].forEach(function(n){
  var f=getExp(n); if(!f) return;
  try{
    Interceptor.attach(f,{
      onEnter(a){ try{ this.nd=a[1].readCString(); }catch(e){ this.nd=null; } },
      onLeave(r){ if(this.nd && BAD.test(this.nd)){ send("[hide] "+n+" needle="+this.nd); r.replace(ptr(0)); } }
    });
    send("hooked "+n);
  }catch(e){ send(n+" err "+e); }
});

// 3) fork / vfork -> -1 (阻止看门狗)
["fork","vfork"].forEach(function(n){
  var f=getExp(n); if(!f) return;
  try{ Interceptor.replace(f,new NativeCallback(function(){ send("[blocked] "+n); return -1; },'int',[])); send("blocked "+n); }catch(e){ send(n+" err "+e); }
});

// 4) 自杀函数 no-op
["_exit","exit","abort","_Exit"].forEach(function(n){ var f=getExp(n); if(!f)return; try{ Interceptor.replace(f,new NativeCallback(function(){ send("[blk] "+n);},'void',['int'])); }catch(e){} });
["kill","raise","pthread_kill","tgkill","tkill"].forEach(function(n){ var f=getExp(n); if(!f)return; try{ Interceptor.replace(f,new NativeCallback(function(){ send("[blk] "+n); return 0;},'int',['int','int'])); }catch(e){} });

// 5) openat 监控 /proc 检测
(function(){ var f=getExp("openat"); if(!f)return; try{ Interceptor.attach(f,{ onEnter(a){ try{ var p=a[1].readCString(); if(p&&/\/proc\/(self|\d+)\/(maps|status|task)/.test(p)) send("[open] "+p); }catch(e){} } }); }catch(e){} })();

send("=== all anti-detect hooks installed ===");
"""

def main():
    dev = frida.get_usb_device(timeout=10)
    try: dev.kill(PKG)
    except: pass
    time.sleep(1)
    pid = dev.spawn([PKG]); print("spawned", pid)
    session = dev.attach(pid)
    dead={"v":False}
    session.on("detached", lambda r,*a:(print("!! DETACHED:",r), dead.__setitem__("v",True)))
    sc = session.create_script(JS)
    seen=set()
    def on_msg(m,d):
        if m.get("type")=="send":
            p=m.get("payload")
            if p.startswith("[hide]") or p.startswith("[open]") or p.startswith("[blk]") or p.startswith("[blocked]"):
                if p[:40] in seen: return
                seen.add(p[:40])
            print("JS:",p)
        else: print(m)
    sc.on("message", on_msg)
    sc.load()
    print("resuming..."); dev.resume(pid)
    for i in range(40):
        time.sleep(1.5)
        if dead["v"]:
            print("DIED at ~%.1fs"%(i*1.5)); return
    print("=== SURVIVED 60s ===")

if __name__=="__main__": main()
