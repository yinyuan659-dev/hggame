#!/usr/bin/env python3
"""
Star Sailors Transparent Proxy Server
======================================
Mode 1 (default): Forward all requests to official servers, log both request AND response
Mode 2 (--mock):  Serve mock responses for Hive + game endpoints

Usage:
  python3 proxy_server.py              # transparent proxy mode
  python3 proxy_server.py --mock       # mock server mode
"""
import json, time, uuid, hashlib, os, sys, ssl, gzip, asyncio, logging
from datetime import datetime, timezone
from pathlib import Path

import httpx
from fastapi import FastAPI, Request, Response
from fastapi.responses import JSONResponse
from fastapi.middleware.gzip import GZipMiddleware
import uvicorn

# ============================================================
# CONFIG
# ============================================================
SERVER_IP = os.environ.get("SERVER_IP", "103.146.124.205")
MOCK_MODE = "--mock" in sys.argv
LOG_DIR = Path("/root/sailor_logs_proxy")
LOG_DIR.mkdir(parents=True, exist_ok=True)
CERT_FILE = "/root/sailor_certs/server.crt"
KEY_FILE = "/root/sailor_certs/server.key"

# Official server mappings
UPSTREAM_MAP = {
    "sailor-live-game.qpyou.cn":  "https://sailor-live-game.qpyou.cn",
    "sailor-fn.qpyou.cn":         "https://sailor-fn.qpyou.cn",
    "provision.qpyou.cn":         "https://provision.qpyou.cn",
    "auth.qpyou.cn":              "https://auth.qpyou.cn",
    "promotion.qpyou.cn":         "https://promotion.qpyou.cn",
    "notification.qpyou.cn":      "https://notification.qpyou.cn",
    "timezone.qpyou.cn":          "https://timezone.qpyou.cn",
    "analytics-log.withhive.com":  "https://analytics-log.withhive.com",
    "aas.withhive.com":           "https://aas.withhive.com",
    "image-glb.qpyou.cn":        "https://image-glb.qpyou.cn",
    "terms.withhive.com":         "https://terms.withhive.com",
}

logging.basicConfig(
    level=logging.INFO,
    format="%(asctime)s [%(levelname)s] %(message)s",
    handlers=[
        logging.StreamHandler(),
        logging.FileHandler(LOG_DIR / "proxy.log", encoding="utf-8"),
    ],
)
log = logging.getLogger("proxy")

# ============================================================
# PROXY APP
# ============================================================
app = FastAPI(title="Star Sailors Proxy", version="1.0.0")

counter = 0
http_client: httpx.AsyncClient = None

@app.on_event("startup")
async def startup():
    global http_client
    http_client = httpx.AsyncClient(
        timeout=30.0,
        verify=True,
        follow_redirects=True,
        limits=httpx.Limits(max_connections=100),
    )

@app.on_event("shutdown")
async def shutdown():
    if http_client:
        await http_client.aclose()


def resolve_upstream(host: str) -> str | None:
    """Find the upstream URL for a given Host header"""
    host_clean = host.split(":")[0]
    for pattern, upstream in UPSTREAM_MAP.items():
        if pattern in host_clean:
            return upstream
    return None


@app.api_route("/{path:path}", methods=["GET","POST","PUT","DELETE","PATCH","HEAD","OPTIONS"])
async def proxy_handler(request: Request, path: str):
    global counter
    counter += 1
    n = counter

    ts = datetime.now().strftime("%Y-%m-%d %H:%M:%S")
    host = request.headers.get("host", "unknown")
    method = request.method
    body = await request.body()

    # Determine upstream
    upstream_base = resolve_upstream(host)

    if upstream_base is None:
        # Unknown host - just log and return OK
        log.warning(f"[#{n}] UNKNOWN HOST: {host}{request.url.path}")
        record = {
            "n": n, "ts": ts, "mode": "unknown",
            "method": method, "host": host,
            "path": str(request.url.path),
            "query": str(request.url.query),
            "req_headers": dict(request.headers),
            "req_body": body.decode("utf-8", errors="replace")[:10000] if body else None,
            "req_body_size": len(body),
            "resp_status": 200,
            "resp_body": '{"status":"logged"}',
        }
        with open(LOG_DIR / "traffic.jsonl", "a", encoding="utf-8") as f:
            f.write(json.dumps(record, ensure_ascii=False, default=str) + "\n")
        return JSONResponse({"status": "logged", "n": n})

    # === TRANSPARENT PROXY MODE ===
    full_url = f"{upstream_base}{request.url.path}"
    if request.url.query:
        full_url += f"?{request.url.query}"

    # Forward headers (remove hop-by-hop, fix Host)
    fwd_headers = {}
    skip = {"host", "connection", "transfer-encoding", "content-length"}
    for k, v in request.headers.items():
        if k.lower() not in skip:
            fwd_headers[k] = v
    fwd_headers["Host"] = host.split(":")[0]

    resp_status = 0
    resp_body = b""
    resp_headers = {}
    error_msg = None

    try:
        upstream_resp = await http_client.request(
            method=method,
            url=full_url,
            headers=fwd_headers,
            content=body if body else None,
        )
        resp_status = upstream_resp.status_code
        resp_body = upstream_resp.content
        resp_headers = dict(upstream_resp.headers)
    except Exception as e:
        error_msg = str(e)
        log.error(f"[#{n}] UPSTREAM ERROR: {e}")
        resp_status = 502
        resp_body = json.dumps({"error": "upstream_failed", "detail": str(e)}).encode()
        resp_headers = {"content-type": "application/json"}

    # Decode response body for logging
    resp_body_text = ""
    ct = resp_headers.get("content-type", "")
    try:
        if "gzip" in resp_headers.get("content-encoding", ""):
            resp_body_text = gzip.decompress(resp_body).decode("utf-8", errors="replace")
        elif "json" in ct or "text" in ct or "xml" in ct:
            resp_body_text = resp_body.decode("utf-8", errors="replace")
        else:
            resp_body_text = f"[binary {len(resp_body)}b]"
    except:
        resp_body_text = f"[decode-error {len(resp_body)}b]"

    # Decode request body for logging
    req_body_text = ""
    if body:
        try:
            req_body_text = body.decode("utf-8", errors="replace")
        except:
            req_body_text = f"[binary {len(body)}b]"

    # Classify
    is_game = "sailor-live-game" in host
    tag = "GAME" if is_game else "HIVE" if any(x in host for x in ["qpyou","withhive"]) else "CDN"

    # Pretty log
    color = "\033[92m" if is_game else "\033[96m"
    log.info(
        f"[#{n}] {color}{tag}\033[0m {method} {host}{request.url.path} "
        f"=> {resp_status} ({len(resp_body)}b)"
    )

    # === THE GOLD: Full request + response log ===
    record = {
        "n": n, "ts": ts, "tag": tag,
        "method": method, "host": host,
        "url": full_url,
        "path": str(request.url.path),
        "query": str(request.url.query) if request.url.query else None,
        # Request
        "req_headers": dict(request.headers),
        "req_body": req_body_text[:50000] if req_body_text else None,
        "req_body_size": len(body),
        # Response
        "resp_status": resp_status,
        "resp_headers": resp_headers,
        "resp_body": resp_body_text[:100000],
        "resp_body_size": len(resp_body),
        "error": error_msg,
    }
    with open(LOG_DIR / "traffic.jsonl", "a", encoding="utf-8") as f:
        f.write(json.dumps(record, ensure_ascii=False, default=str) + "\n")

    # Game-specific traffic in separate file for easy analysis
    if is_game:
        with open(LOG_DIR / "game_api.jsonl", "a", encoding="utf-8") as f:
            f.write(json.dumps({
                "n": n, "ts": ts,
                "endpoint": str(request.url.path),
                "req": req_body_text[:50000] if req_body_text else None,
                "resp": resp_body_text[:100000],
                "status": resp_status,
            }, ensure_ascii=False, default=str) + "\n")

    # Return upstream response to client
    # Strip hop-by-hop and encoding headers (FastAPI handles its own)
    client_headers = {}
    skip_resp = {"transfer-encoding", "content-encoding", "content-length", "connection"}
    for k, v in resp_headers.items():
        if k.lower() not in skip_resp:
            client_headers[k] = v

    return Response(
        content=resp_body if "gzip" not in resp_headers.get("content-encoding", "") else gzip.decompress(resp_body),
        status_code=resp_status,
        headers=client_headers,
    )


# ============================================================
# Root endpoint (health check)
# ============================================================
@app.get("/")
async def root():
    return {
        "server": "Star Sailors Private Server",
        "mode": "mock" if MOCK_MODE else "proxy",
        "version": "1.0.0",
        "uptime": int(time.time()),
        "requests_handled": counter,
        "status": "running",
    }


# ============================================================
# MAIN
# ============================================================
if __name__ == "__main__":
    mode = "MOCK" if MOCK_MODE else "PROXY (transparent forwarding)"
    print(f"""
╔══════════════════════════════════════════════════╗
║  Star Sailors Private Server v1.0               ║
║  Mode: {mode:<42}║
║  HTTPS: 0.0.0.0:443                             ║
║  HTTP:  0.0.0.0:56727                            ║
║  Logs:  {str(LOG_DIR):<42}║
╚══════════════════════════════════════════════════╝
""")

    # Run HTTPS on 443
    ssl_ctx = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
    ssl_ctx.load_cert_chain(CERT_FILE, KEY_FILE)

    config = uvicorn.Config(
        app=app,
        host="0.0.0.0",
        port=443,
        ssl_certfile=CERT_FILE,
        ssl_keyfile=KEY_FILE,
        log_level="warning",
        access_log=False,
    )
    server = uvicorn.Server(config)

    # Also run HTTP on 56727 in background
    async def run_both():
        config_http = uvicorn.Config(
            app=app,
            host="0.0.0.0",
            port=56727,
            log_level="warning",
            access_log=False,
        )
        server_http = uvicorn.Server(config_http)

        await asyncio.gather(
            server.serve(),
            server_http.serve(),
        )

    asyncio.run(run_both())
