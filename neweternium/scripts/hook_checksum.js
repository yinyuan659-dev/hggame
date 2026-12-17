// 钩响应 checksum 校验器:标出每条 PASS/FAIL,FAIL 的打印完整数据
var LIB = "libAPPmageandminions.so";
var arm64 = (Process.arch === 'arm64');
var OFF = arm64 ? 0x61f330 : 0x50fe98, DOFF = arm64 ? 16 : 8, LOFF = arm64 ? 52 : 28;
var t = setInterval(function () {
  var m = Process.findModuleByName(LIB);
  if (!m) return;
  clearInterval(t);
  console.log("base=" + m.base + " arch=" + Process.arch);
  Interceptor.attach(m.base.add(OFF), {
    onEnter: function (args) {
      try { this.p = args[0].add(DOFF).readPointer(); this.n = args[0].add(LOFF).readS32(); this.salt = args[2].readUtf8String(); }
      catch (e) { this.p = null; }
    },
    onLeave: function (ret) {
      if (!this.p) return;
      var r = ret.toInt32();
      var head = "";
      try { head = this.p.readUtf8String(Math.min(this.n, 90)); } catch (e) {}
      if (r === 1) {
        console.log("[PASS len=" + this.n + " salt=" + this.salt + "] " + head);
      } else {
        console.log("\n######## [FAIL len=" + this.n + " salt=" + this.salt + "] ########");
        try { console.log(this.p.readUtf8String(this.n)); } catch (e) { console.log("(read fail)"); }
        console.log("######## END FAIL ########\n");
      }
    }
  });
}, 200);
