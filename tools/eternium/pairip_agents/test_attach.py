import sys, frida

pid = int(sys.argv[1])
mgr = frida.get_device_manager()
dev = mgr.add_remote_device('127.0.0.1:27042')
print('[*] attaching', pid)
session = dev.attach(pid)
print('[*] attached')
JS = r"""
rpc.exports = {
  ping: function(){
    var r = 'nojava';
    Java.perform(function(){
      r = 'java-ok:' + Java.androidVersion;
    });
    return r;
  }
};
"""
script = session.create_script(JS)
script.load()
print('[*] ping ->', script.exports_sync.ping())
session.detach()
