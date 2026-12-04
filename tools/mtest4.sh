#!/system/bin/sh
PKG=com.com2usholdings.starsailors.android.google.global.normal
PID=$(pidof $PKG | awk '{print $1}')
echo "PID=$PID"
line=$(grep -m1 "libc.so" /proc/$PID/maps)
range=$(echo "$line" | awk '{print $1}')
s=$((0x$(echo "$range" | cut -d- -f1)))
echo "libc region $range start=$s"
echo "=== A: iflag=skip_bytes bs=1M skip=\$s count? ==="
dd if=/proc/$PID/mem bs=1048576 count=1 iflag=skip_bytes skip=$s 2>/dev/null | od -An -c | head -2
echo "=== B: bs=4096 count=1 iflag=skip_bytes skip=\$s ==="
dd if=/proc/$PID/mem bs=4096 count=1 iflag=skip_bytes skip=$s 2>/dev/null | od -An -c | head -2
echo "=== C: dd help (skip_bytes support) ==="
dd --help 2>&1 | grep -i -E 'skip_bytes|iflag' | head -3
echo DONE
