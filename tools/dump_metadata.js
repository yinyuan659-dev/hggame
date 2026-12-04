/*
 * Frida dump IL2CPP global-metadata.dat - minimal stable version
 */
console.log("[*] Metadata dumper started");

var dumped = false;

function doScan() {
    if (dumped) return true;
    var mod = Process.findModuleByName("libil2cpp.so");
    if (!mod) return false;

    console.log("[+] libil2cpp.so loaded at " + mod.base);
    var ranges = Process.enumerateRanges("r--");
    
    for (var i = 0; i < ranges.length; i++) {
        if (ranges[i].size < 0x100000) continue;
        try {
            var hits = Memory.scanSync(ranges[i].base, ranges[i].size, "AF 1B B1 FA");
            for (var j = 0; j < hits.length; j++) {
                var a = hits[j].address;
                var ver = a.add(4).readS32();
                if (ver < 24 || ver > 31) continue;
                
                console.log("[!] FOUND magic at " + a + " ver=" + ver);
                var end = 0;
                for (var k = 0; k < 30; k++) {
                    var o = a.add(8 + k*8).readS32();
                    var s = a.add(12 + k*8).readS32();
                    if (o > 0 && s > 0 && o+s > end) end = o+s;
                }
                if (end < 0x100000) continue;
                
                console.log("[+] Size: " + end + " (" + (end/1048576).toFixed(1) + "MB)");
                var f = new File("/data/local/tmp/metadata-dump.dat", "wb");
                f.write(a.readByteArray(end));
                f.flush();
                f.close();
                console.log("[SUCCESS] Dumped to /data/local/tmp/metadata-dump.dat");
                dumped = true;
                return true;
            }
        } catch(e) {}
    }
    return false;
}

// Simple polling - works on all Frida runtimes
var n = 0;
var t = setInterval(function() {
    n++;
    if (n % 5 === 0) console.log("[*] scan #" + n);
    if (doScan() || n > 90) {
        clearInterval(t);
        if (!dumped) console.log("[-] Failed after " + n + " tries");
    }
}, 2000);
