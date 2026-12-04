#!/system/xbin/busybox sh
PKG=com.com2usholdings.starsailors.android.google.global.normal
PID=$(pidof $PKG | awk '{print $1}')
echo "PID=$PID"
echo "==== libil2cpp.so mappings ===="
grep -i 'libil2cpp' /proc/$PID/maps
echo "==== libil2cpp path / arch ===="
grep -i -m1 'libil2cpp' /proc/$PID/maps | awk '{print $6}'
echo "==== libmain/libunity arch hint ===="
grep -i -m1 'libunity.so' /proc/$PID/maps | awk '{print $6}'
echo "==== is houdini/arm translation present? ===="
grep -i -m1 -E 'houdini|arm' /proc/$PID/maps | head -2
