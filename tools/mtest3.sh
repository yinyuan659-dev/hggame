#!/system/bin/sh
PKG=com.com2usholdings.starsailors.android.google.global.normal
PID=$(pidof $PKG | awk '{print $1}')
echo "PID=$PID TracerPid:"; grep -i tracerpid /proc/$PID/status
# find libil2cpp.so and libc.so file-backed executable regions
for lib in libil2cpp.so libc.so libunity.so; do
  line=$(grep -m1 -E "r-xp.*$lib" /proc/$PID/maps)
  [ -z "$line" ] && line=$(grep -m1 "$lib" /proc/$PID/maps)
  [ -z "$line" ] && { echo "$lib: not mapped"; continue; }
  range=$(echo "$line" | awk '{print $1}')
  s=$((0x$(echo "$range" | cut -d- -f1)))
  echo "=== $lib @ $range ==="
  dd if=/proc/$PID/mem bs=4096 skip=$((s/4096)) count=1 2>/dev/null | od -An -c | head -2
done
echo DONE
