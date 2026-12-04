# Star Sailors Server - One-click Deploy Script
# Usage: .\deploy.ps1

$server = "103.146.124.205"
$pw = "KmAr6nfJ95"
$hostkey = "SHA256:zhSDYG+eS1cLENgarkxhlIonWn19I1J9oHsStOt06qc"
$plink = "E:\gameqifei\plink.exe"
$pscp = "E:\gameqifei\pscp.exe"

Write-Host "=== Star Sailors Server Deploy ===" -ForegroundColor Cyan

# Step 1: Stop old server
Write-Host "[1/4] Stopping old server..." -ForegroundColor Yellow
& $plink -ssh root@$server -pw $pw -hostkey $hostkey "pkill -f request_logger.py; pkill -f proxy_server.py; sleep 1; echo 'Stopped'"

# Step 2: Upload server code
Write-Host "[2/4] Uploading server code..." -ForegroundColor Yellow
& $pscp -pw $pw -hostkey $hostkey "E:\gameqifei\sailor_server\proxy_server.py" "root@${server}:/root/sailor_server/proxy_server.py"

# Step 3: Start new server
Write-Host "[3/4] Starting proxy server..." -ForegroundColor Yellow
& $plink -ssh root@$server -pw $pw -hostkey $hostkey "cd /root/sailor_server && nohup python3 proxy_server.py > /root/sailor_logs_proxy/stdout.log 2>&1 &; sleep 2; ss -tlnp | grep -E '443|56727'; echo 'Server started'"

# Step 4: Verify
Write-Host "[4/4] Verifying..." -ForegroundColor Yellow
& $plink -ssh root@$server -pw $pw -hostkey $hostkey "curl -sk https://127.0.0.1/ 2>/dev/null || echo 'Waiting for startup...'; sleep 3; curl -sk https://127.0.0.1/"

Write-Host ""
Write-Host "=== DEPLOY COMPLETE ===" -ForegroundColor Green
Write-Host ""
Write-Host "Next steps for testing:" -ForegroundColor Cyan
Write-Host "1. On emulator, add to /etc/hosts (or use DNS):" -ForegroundColor White
Write-Host "   $server sailor-live-game.qpyou.cn" -ForegroundColor Yellow
Write-Host "   $server sailor-fn.qpyou.cn" -ForegroundColor Yellow
Write-Host "   $server provision.qpyou.cn" -ForegroundColor Yellow
Write-Host "   $server auth.qpyou.cn" -ForegroundColor Yellow
Write-Host "   $server promotion.qpyou.cn" -ForegroundColor Yellow
Write-Host "   $server notification.qpyou.cn" -ForegroundColor Yellow
Write-Host "   $server timezone.qpyou.cn" -ForegroundColor Yellow
Write-Host "   $server analytics-log.withhive.com" -ForegroundColor Yellow
Write-Host "   $server aas.withhive.com" -ForegroundColor Yellow
Write-Host ""
Write-Host "2. Install server CA cert on emulator (trust user certs)" -ForegroundColor White
Write-Host "3. Launch game - all traffic will be proxied + logged" -ForegroundColor White
Write-Host "4. Game API logs: /root/sailor_logs_proxy/game_api.jsonl" -ForegroundColor White
