
// ===== phase1: 验证 gadget 存活 + il2cpp-bridge 可用 =====
function log(m){ try{ var f=new File("/data/local/tmp/tdump/log.txt","a"); f.write(""+m+"\n"); f.flush(); f.close(); }catch(e){} }
log("[gadget] script loaded " + new Date());
try {
  Il2Cpp.perform(() => {
    log("[gadget] il2cpp ready");
    try {
      let klass=null, asmName=null;
      for (const asm of Il2Cpp.domain.assemblies){
        try { const k=asm.image.tryClass("Sailor.TableDataPatch"); if(k){klass=k; asmName=asm.name; break;} }catch(e){}
      }
      if(!klass){ log("[gadget] TableDataPatch NOT FOUND"); return; }
      log("[gadget] found TableDataPatch in "+asmName);
      for(const m of klass.methods){
        let ps=[]; try{ for(const p of m.parameters) ps.push(p.type.name+" "+p.name); }catch(e){}
        log("  M "+(m.isStatic?"static ":"")+m.returnType.name+" "+m.name+"("+ps.join(", ")+") @"+m.virtualAddress);
      }
    } catch(e){ log("[gadget] inner ERR "+e+"\n"+e.stack); }
  });
} catch(e){ log("[gadget] perform ERR "+e); }
