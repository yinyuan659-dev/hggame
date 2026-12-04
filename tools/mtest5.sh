#!/system/bin/sh
PKG=com.com2usholdings.starsailors.android.google.global.normal
PID=$(pidof $PKG | awk '{print $1}')
echo "PID=$PID"
# 找一个高地址(0x76...)的 r-x 文件映射段
line=$(grep -E '^76[0-9a-f]+-.*r-xp.*\.so' /proc/$PID/maps | head -1)
[ -z "$line" ] && line=$(grep -E '^76[0-9a-f]+-' /proc/$PID/maps | grep 'r' | head -1)
range=$(echo "$line" | awk '{print $1}')
path=$(echo "$line" | awk '{print $6}')
s=$((0x$(echo "$range" | cut -d- -f1)))
echo "HIGH region $range path=$path start=$s"
echo "=== plain bs=4096 skip=s/4096 ==="
dd if=/proc/$PID/mem bs=4096 skip=$((s/4096)) count=1 2>/dev/null | od -An -tx1 | head -1
echo "=== bs=1 skip=s count=32 ==="
dd if=/proc/$PID/mem bs=1 skip=$s count=32 2>/dev/null | od -An -tx1 | head -1
echo "=== bs=512 skip=s/512 count=8 ==="
dd if=/proc/$PID/mem bs=512 skip=$((s/512)) count=8 2>/dev/null | od -An -tx1 | head -1
echo "=== busybox? ==="
which busybox toolbox 2>/dev/null
echo DONE
