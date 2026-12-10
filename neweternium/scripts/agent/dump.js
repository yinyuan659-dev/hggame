import Java from 'frida-java-bridge';

rpc.exports = {
  // Only read static String fields from classes ALREADY loaded by the app.
  // Force-loading unloaded holder classes can pull missing deps (e.g. Amazon
  // IAP) and trigger a CheckJNI abort that kills the whole process.
  dump: function (refs) {
    const out = {};
    const notLoaded = [];
    const errors = [];
    Java.perform(function () {
      // Build set of currently loaded class names.
      const loaded = {};
      const names = Java.enumerateLoadedClassesSync();
      for (let i = 0; i < names.length; i++) loaded[names[i]] = true;

      for (const cls in refs) {
        if (!loaded[cls]) { notLoaded.push(cls); continue; }
        let klass;
        try {
          klass = Java.use(cls);
        } catch (e) {
          errors.push(cls + ' (use:' + e.message + ')');
          continue;
        }
        const fields = refs[cls];
        out[cls] = {};
        for (let i = 0; i < fields.length; i++) {
          const fn = fields[i];
          try {
            const v = klass[fn].value;
            out[cls][fn] = (v === null) ? null : ('' + v);
          } catch (e) {
            out[cls][fn] = null;
            errors.push(cls + '.' + fn + ' (' + e.message + ')');
          }
        }
      }
    });
    return { values: out, notLoaded: notLoaded, errors: errors };
  }
};
