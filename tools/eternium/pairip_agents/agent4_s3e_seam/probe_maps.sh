#!/system/bin/sh
PID=$1
echo "=== libs3e / pairip / APPmage ==="
grep -E 'libs3e|pairipcore|APPmage' /proc/$PID/maps | head -30
echo "=== houdini/arm translation ==="
grep -iE 'houdini|libnb|ndktrans|arm/' /proc/$PID/maps | head -10
echo "=== total .so ==="
grep -c '\.so' /proc/$PID/maps
echo "=== r-xp game-ish ==="
grep '\.so' /proc/$PID/maps | grep -iE 'mage|s3e|pair|marmalade|ideaworks' | head -20
