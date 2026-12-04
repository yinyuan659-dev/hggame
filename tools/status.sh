#!/system/bin/sh
PKG=com.com2usholdings.starsailors.android.google.global.normal
PID=$(pidof $PKG | awk '{print $1}')
echo "PID=$PID"
grep -i -E 'TracerPid|State' /proc/$PID/status 2>/dev/null
echo "threads:"; ls /proc/$PID/task 2>/dev/null | wc -l
echo "frida in maps?"; grep -i -E 'frida|gum|gadget|re.frida' /proc/$PID/maps 2>/dev/null | head -3
echo "children (possible guard watcher):"; ps -A 2>/dev/null | grep $PKG
