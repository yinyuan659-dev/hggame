#!/usr/bin/env python3
"""Deploy / manage the Eternium private server on the remote host via SSH (paramiko).
Password is read from env ET_SSH_PASS (never hardcoded/committed).

Usage:
  set ET_SSH_PASS=...   &&   python deploy.py recon
  python deploy.py deploy      # upload + install + (re)start under systemd-less nohup
  python deploy.py logs        # tail remote request log
  python deploy.py run "<cmd>" # run arbitrary remote command
"""
import os, sys, paramiko

HOST = os.environ.get("ET_SSH_HOST", "103.146.124.205")
USER = os.environ.get("ET_SSH_USER", "root")
PASS = os.environ.get("ET_SSH_PASS")
REMOTE_DIR = "/root/eternium_server"
HERE = os.path.dirname(os.path.abspath(__file__))


def client():
    if not PASS:
        print("[-] set ET_SSH_PASS env var"); sys.exit(2)
    c = paramiko.SSHClient()
    c.set_missing_host_key_policy(paramiko.AutoAddPolicy())
    c.connect(HOST, 22, USER, PASS, timeout=20)
    return c


def run(c, cmd, quiet=False):
    i, o, e = c.exec_command(cmd)
    out = o.read().decode("utf-8", "replace")
    err = e.read().decode("utf-8", "replace")
    res = (out + err).rstrip()
    if not quiet:
        print(res)
    return res


def put(c, local, remote):
    sftp = c.open_sftp()
    try:
        sftp.mkdir(REMOTE_DIR)
    except IOError:
        pass
    sftp.put(local, remote)
    sftp.close()
    print("[*] uploaded", os.path.basename(local), "->", remote)


def recon(c):
    print("uname  :", run(c, "uname -a", quiet=True))
    print("python3:", run(c, "python3 --version", quiet=True))
    print("pip3   :", run(c, "python3 -m pip --version 2>&1 | head -1", quiet=True))
    print("-- listeners 443/80/56727 --")
    print(run(c, "ss -tlnp | grep -E ':443|:80 |:56727' ; true", quiet=True) or "none")
    print("-- python/web procs --")
    print(run(c, "ps aux | grep -iE 'request_logger|uvicorn|gunicorn|flask|eternium' | grep -v grep ; true", quiet=True) or "none")
    print("-- /root listing --")
    print(run(c, "ls /root", quiet=True))


CERT_SH = r'''
set -e
cd {D}/certs
if [ ! -f ca.crt ]; then
  openssl req -x509 -newkey rsa:2048 -nodes -keyout ca.key -out ca.crt -days 3650 -subj "/CN=Eternium Priv CA/O=eternium"
fi
if [ ! -f server.crt ]; then
  openssl req -newkey rsa:2048 -nodes -keyout server.key -out server.csr -subj "/CN=gamemm.scddcx.com"
  printf "subjectAltName=DNS:gamemm.scddcx.com,DNS:android-mm.makingfun.com,DNS:eternium.makingfun.com,DNS:mfp.makingfun.com\nextendedKeyUsage=serverAuth\n" > san.ext
  openssl x509 -req -in server.csr -CA ca.crt -CAkey ca.key -CAcreateserial -out server.crt -days 3650 -extfile san.ext
fi
ls -la
'''


def deploy(c):
    # 1) stop anything on 443 (old starsailors request logger) + old eternium
    print("-- stopping old 443 occupants / eternium --")
    run(c, "pkill -f request_logger ; pkill -f eternium_server ; fuser -k 443/tcp 2>/dev/null ; sleep 1 ; true")
    # 2) ensure deps
    print("-- ensuring python deps --")
    run(c, "python3 -m pip install --quiet fastapi 'uvicorn[standard]' 2>&1 | tail -2 ; true")
    # 3) upload files
    run(c, "mkdir -p %s/certs" % REMOTE_DIR)
    for f in ["server.py", "seed_profile.json"]:
        put(c, os.path.join(HERE, f), REMOTE_DIR + "/" + f)
    # 4) generate self-signed CA + server cert (SAN = makingfun domains)
    print("-- generating CA + server cert --")
    run(c, CERT_SH.format(D=REMOTE_DIR))
    # 5) start uvicorn with TLS on 443
    print("-- starting server (TLS) on :443 --")
    run(c, "pkill -f eternium_server ; fuser -k 443/tcp 2>/dev/null ; sleep 1 ; true")
    start = ("cd {D} && setsid nohup python3 -m uvicorn server:app --host 0.0.0.0 --port 443 "
             "--ssl-keyfile {D}/certs/server.key --ssl-certfile {D}/certs/server.crt "
             ">{D}/uvicorn.out 2>&1 < /dev/null & sleep 3 ; true").format(D=REMOTE_DIR)
    run(c, start)
    print(run(c, "ss -tlnp | grep ':443' ; true", quiet=True) or "[!] not on 443")
    print("health:", run(c, "curl -sk https://127.0.0.1:443/healthz ; echo", quiet=True))
    # 6) pull CA back for client trust (network_security_config / device CA)
    sftp = c.open_sftp()
    sftp.get(REMOTE_DIR + "/certs/ca.crt", os.path.join(HERE, "ca.crt"))
    sftp.close()
    print("[*] pulled ca.crt ->", os.path.join(HERE, "ca.crt"))


def start_uvicorn(c, cert, key):
    run(c, "pkill -f eternium_server ; fuser -k 443/tcp 2>/dev/null ; sleep 1 ; true")
    start = ("cd {D} && setsid nohup python3 -m uvicorn server:app --host 0.0.0.0 --port 443 "
             "--ssl-keyfile {K} --ssl-certfile {C} "
             ">{D}/uvicorn.out 2>&1 < /dev/null & sleep 3 ; true").format(D=REMOTE_DIR, K=key, C=cert)
    run(c, start)
    print(run(c, "ss -tlnp | grep ':443' ; true", quiet=True) or "[!] not on 443")
    print("health:", run(c, "curl -sk https://127.0.0.1:443/healthz ; echo", quiet=True))


def restart(c):
    # force-regenerate self-signed cert (so new SAN incl gamemm.scddcx.com) and restart
    run(c, "rm -f %s/certs/server.crt %s/certs/server.csr ; true" % (REMOTE_DIR, REMOTE_DIR))
    run(c, CERT_SH.format(D=REMOTE_DIR))
    start_uvicorn(c, REMOTE_DIR + "/certs/server.crt", REMOTE_DIR + "/certs/server.key")


SYSTEMD_UNIT = """[Unit]
Description=Eternium private server
After=network.target

[Service]
WorkingDirectory={D}
ExecStart=/usr/bin/python3 {D}/run_server.py
Restart=always
RestartSec=2

[Install]
WantedBy=multi-user.target
"""


def systemd(c):
    put(c, os.path.join(HERE, "server.py"), REMOTE_DIR + "/server.py")
    put(c, os.path.join(HERE, "run_server.py"), REMOTE_DIR + "/run_server.py")
    le_dir = "/etc/letsencrypt/live/gamemm.scddcx.com"
    unit = SYSTEMD_UNIT.format(D=REMOTE_DIR, LE=le_dir)
    sftp = c.open_sftp()
    with sftp.open("/etc/systemd/system/eternium.service", "w") as f:
        f.write(unit)
    sftp.close()
    run(c, "fuser -k 443/tcp 2>/dev/null; pkill -f 'uvicorn server:app'; sleep 1; "
           "systemctl daemon-reload && systemctl enable eternium 2>&1 | tail -1 && "
           "systemctl restart eternium && sleep 3 && systemctl is-active eternium")
    print("443:", run(c, "ss -tlnp | grep ':443' ; true", quiet=True))
    print("health:", run(c, "curl -sk https://127.0.0.1/healthz ; echo", quiet=True))


def oldtls(c):
    """Patch /etc/ssl/openssl.cnf to allow legacy TLS 1.0/1.1 + low seclevel
    (the s3e game engine negotiates old TLS). Then restart the service."""
    sftp = c.open_sftp()
    p = "/etc/ssl/openssl.cnf"
    with sftp.open(p) as f:
        s = f.read().decode("utf-8", "replace")
    # backup
    try:
        with sftp.open(p + ".eternium.bak", "w") as f:
            f.write(s)
    except Exception:
        pass
    import re
    # ensure openssl_init wires ssl_conf -> ssl_sect -> system_default_sect
    if "ssl_conf = ssl_sect" not in s:
        s = s.replace("[openssl_init]", "[openssl_init]\nssl_conf = ssl_sect", 1) if "[openssl_init]" in s \
            else "openssl_conf = openssl_init\n[openssl_init]\nssl_conf = ssl_sect\n" + s
    if "[ssl_sect]" not in s:
        s += "\n[ssl_sect]\nsystem_default = system_default_sect\n"
    elif "system_default = system_default_sect" not in s:
        s = s.replace("[ssl_sect]", "[ssl_sect]\nsystem_default = system_default_sect", 1)
    if "[system_default_sect]" not in s:
        s += "\n[system_default_sect]\nMinProtocol = TLSv1\nCipherString = DEFAULT@SECLEVEL=0\n"
    else:
        block_re = re.compile(r"(\[system_default_sect\][^\[]*)", re.S)
        m = block_re.search(s)
        blk = m.group(1)
        nb = blk
        if "MinProtocol" in nb:
            nb = re.sub(r"MinProtocol\s*=.*", "MinProtocol = TLSv1", nb)
        else:
            nb = nb.rstrip() + "\nMinProtocol = TLSv1\n"
        if "CipherString" in nb:
            nb = re.sub(r"CipherString\s*=.*", "CipherString = DEFAULT@SECLEVEL=0", nb)
        else:
            nb = nb.rstrip() + "\nCipherString = DEFAULT@SECLEVEL=0\n"
        s = s.replace(blk, nb)
    with sftp.open(p, "w") as f:
        f.write(s)
    sftp.close()
    print("[*] patched", p)
    print(run(c, "grep -A3 'system_default_sect' /etc/ssl/openssl.cnf | head -6 ; true", quiet=True))
    run(c, "systemctl restart eternium; sleep 2; systemctl is-active eternium")


def le(c):
    # Let's Encrypt for gamemm.scddcx.com (HTTP-01, needs DNS set + port 80 free)
    print("-- installing certbot --")
    run(c, "which certbot || (apt-get update -y && apt-get install -y certbot) 2>&1 | tail -3 ; true")
    print("-- stopping anything on 80 --")
    run(c, "fuser -k 80/tcp 2>/dev/null ; sleep 1 ; true")
    print("-- requesting cert --")
    print(run(c, "certbot certonly --standalone -n --agree-tos -m admin@scddcx.com "
                 "-d gamemm.scddcx.com 2>&1 | tail -15", quiet=True))
    live = "/etc/letsencrypt/live/gamemm.scddcx.com"
    ok = run(c, "test -f %s/fullchain.pem && echo OK || echo NO" % live, quiet=True)
    if "OK" in ok:
        print("-- LE cert obtained, restarting uvicorn with it --")
        start_uvicorn(c, live + "/fullchain.pem", live + "/privkey.pem")
    else:
        print("[!] LE cert not obtained — check DNS A record gamemm.scddcx.com -> this server")


def main():
    cmd = sys.argv[1] if len(sys.argv) > 1 else "recon"
    c = client()
    try:
        if cmd == "recon":
            recon(c)
        elif cmd == "deploy":
            deploy(c)
        elif cmd == "restart":
            restart(c)
        elif cmd == "le":
            le(c)
        elif cmd == "systemd":
            systemd(c)
        elif cmd == "oldtls":
            oldtls(c)
        elif cmd == "probe":
            put(c, os.path.join(HERE, "tls_probe.py"), REMOTE_DIR + "/tls_probe.py")
            print(run(c, "cd %s && python3 tls_probe.py" % REMOTE_DIR, quiet=True))
        elif cmd == "docker":
            for f in ("server.py", "run_server.py", "seed_profile.json", "docker_setup.sh"):
                put(c, os.path.join(HERE, f), REMOTE_DIR + "/" + f)
            print(run(c, "bash %s/docker_setup.sh" % REMOTE_DIR, quiet=True))
        elif cmd == "resetmmid":
            cmd2 = ('cd /root/eternium_server && python3 -c "import sqlite3; '
                    "cx=sqlite3.connect('eternium.db'); "
                    "cx.execute('UPDATE accounts SET mmid=?',('',)); cx.commit(); "
                    'print(\'cleared\', cx.total_changes)"')
            print(run(c, cmd2, quiet=True))
        elif cmd == "dup":
            put(c, os.path.join(HERE, "server.py"), REMOTE_DIR + "/server.py")
            if os.path.exists(os.path.join(HERE, "seed_profile.json")):
                put(c, os.path.join(HERE, "seed_profile.json"), REMOTE_DIR + "/seed_profile.json")
            print(run(c, "docker restart eternium >/dev/null 2>&1; sleep 3; "
                        "docker ps --format '{{.Names}} {{.Status}}' | grep eternium; "
                        "docker logs eternium 2>&1 | tail -3", quiet=True))
        elif cmd == "update":
            put(c, os.path.join(HERE, "server.py"), REMOTE_DIR + "/server.py")
            live = "/etc/letsencrypt/live/gamemm.scddcx.com"
            has_le = "OK" in run(c, "test -f %s/fullchain.pem && echo OK || echo NO" % live, quiet=True)
            if has_le:
                start_uvicorn(c, live + "/fullchain.pem", live + "/privkey.pem")
            else:
                start_uvicorn(c, REMOTE_DIR + "/certs/server.crt", REMOTE_DIR + "/certs/server.key")
        elif cmd == "logs":
            print(run(c, "tail -n 60 %s/requests.log 2>/dev/null; tail -n 20 %s/uvicorn.out 2>/dev/null" % (REMOTE_DIR, REMOTE_DIR), quiet=True))
        elif cmd == "run":
            print(run(c, sys.argv[2], quiet=True))
        else:
            print("unknown cmd", cmd)
    finally:
        c.close()


if __name__ == "__main__":
    main()
