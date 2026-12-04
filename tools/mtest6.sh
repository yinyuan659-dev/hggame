#!/system/bin/sh
echo "sh:    $((0x763860c53000))"
/system/xbin/busybox sh -c 'echo "bbox:  $((0x763860c53000))"'
/system/xbin/busybox awk 'BEGIN{printf "awk:   %d\n", 0x763860c53000}'
# verify real read at high address using busybox-computed skip
PKG=com.com2usholdings.starsailors.android.google.global.normal
PID=$(pidof $PKG | awk '{print $1}')
line=$(grep -E '^76[0-9a-f]+-.*r-xp.*\.so' /proc/$PID/maps | head -1)
range=$(echo "$line" | awk '{print $1}')
hs=$(echo "$range" | cut -d- -f1)
skip=$(/system/xbin/busybox sh -c "echo \$((0x$hs/4096))")
echo "region $range hs=$hs skip=$skip"
echo "read with busybox-skip:"
dd if=/proc/$PID/mem bs=4096 skip=$skip count=1 2>/dev/null | od -An -tx1 | head -1
echo DONE
