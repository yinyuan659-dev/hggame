#!/bin/bash
# Run the Eternium server inside a python:3.9 (OpenSSL 1.1.1) container so it can
# terminate the game's legacy TLS 1.0 handshake (host OpenSSL 3.0 can't).
set -e
export DEBIAN_FRONTEND=noninteractive

if ! command -v docker >/dev/null 2>&1; then
  echo "== installing docker =="
  apt-get update -y >/dev/null
  apt-get install -y docker.io >/dev/null
fi
systemctl enable --now docker >/dev/null 2>&1 || true

cd /root/eternium_server
cat > Dockerfile <<'EOF'
FROM python:3.9-slim
RUN pip install --no-cache-dir fastapi "uvicorn[standard]"
WORKDIR /app
CMD ["python","run_server.py"]
EOF

echo "== building image =="
docker build -t eternium-tls /root/eternium_server >/tmp/docker_build.log 2>&1 || { tail -20 /tmp/docker_build.log; exit 1; }

echo "== freeing 443 (stop host systemd service) =="
systemctl stop eternium 2>/dev/null || true
systemctl disable eternium 2>/dev/null || true
fuser -k 443/tcp 2>/dev/null || true
docker rm -f eternium 2>/dev/null || true
sleep 1

echo "== running container =="
docker run -d --restart always --network host \
  -v /root/eternium_server:/app \
  -v /etc/letsencrypt:/etc/letsencrypt:ro \
  --name eternium eternium-tls >/dev/null

sleep 5
echo "== status =="
docker ps --format '{{.Names}} {{.Status}} {{.Image}}' | grep eternium || echo "NOT RUNNING"
echo "== logs =="
docker logs eternium 2>&1 | tail -8
