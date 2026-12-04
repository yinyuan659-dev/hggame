Il2Cpp.perform(() => {
  try {
    let klass = null;
    const names = ["Assembly-CSharp"];
    for (const asm of Il2Cpp.domain.assemblies) {
      try {
        const k = asm.image.tryClass("Sailor.TableDataPatch");
        if (k) { klass = k; send("found in asm: " + asm.name); break; }
      } catch (e) {}
    }
    if (!klass) { send("TableDataPatch NOT FOUND"); return; }

    send("=== FIELDS ===");
    for (const f of klass.fields) {
      send("FIELD " + (f.isStatic ? "static " : "") + f.type.name + " " + f.name);
    }
    send("=== METHODS ===");
    for (const m of klass.methods) {
      let ps = [];
      try { for (const p of m.parameters) ps.push(p.type.name + " " + p.name); } catch (e) {}
      send("METHOD " + (m.isStatic ? "static " : "") + m.returnType.name + " " + m.name + "(" + ps.join(", ") + ")");
    }
  } catch (e) {
    send("ERR " + e + "\n" + e.stack);
  }
});
