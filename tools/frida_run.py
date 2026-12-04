# -*- coding: utf-8 -*-
import sys, io, time, frida
sys.stdout = io.TextIOWrapper(sys.stdout.buffer, encoding="utf-8")

BRIDGE = r"E:\gameqifei\tools\il2cpp-bridge.js"
payload_file = sys.argv[1]
target = sys.argv[2] if len(sys.argv) > 2 else "Star Sailors"
run_secs = int(sys.argv[3]) if len(sys.argv) > 3 else 40

bridge = open(BRIDGE, "r", encoding="utf-8").read()
payload = open(payload_file, "r", encoding="utf-8").read()
code = bridge + "\n" + payload

dev = frida.get_usb_device(timeout=10)
# find pid
pid = None
for p in dev.enumerate_processes():
    if p.name == target:
        pid = p.pid; break
if pid is None:
    print("process not found:", target); sys.exit(1)
print("attaching to", pid)
session = dev.attach(pid)
script = session.create_script(code)

done = {"v": False}
def on_message(msg, data):
    if msg.get("type") == "send":
        print(msg.get("payload"))
    elif msg.get("type") == "error":
        print("JS-ERROR:", msg.get("stack") or msg.get("description"))
script.on("message", on_message)
script.load()
try:
    script.exports_sync
except Exception:
    pass
t0 = time.time()
while time.time() - t0 < run_secs:
    time.sleep(0.5)
print("=== done ===")
session.detach()
