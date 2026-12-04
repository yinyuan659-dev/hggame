#!/system/bin/sh
PKG=com.com2usholdings.starsailors.android.google.global.normal
PID=$(pidof $PKG | awk '{print $1}')
echo "PID=$PID"
echo "dumpable:"; cat /proc/$PID/status 2>/dev/null | grep -i -E 'Dumpable|TracerPid'
echo "maps count:"; wc -l /proc/$PID/maps 2>/dev/null
# read first rw anon region, count bytes we can read, and look for any ascii
cnt=0
cat /proc/$PID/maps | while read line; do
  perms=$(echo "$line" | awk '{print $2}')
  case "$perms" in rw*) ;; *) continue;; esac
  range=$(echo "$line" | awk '{print $1}')
  s=$((0x$(echo "$range" | cut -d- -f1)))
  e=$((0x$(echo "$range" | cut -d- -f2)))
  len=$((e - s)); if [ $len -le 0 ] || [ $len -gt 67108864 ]; then continue; fi
  got=$(dd if=/proc/$PID/mem bs=4096 skip=$((s/4096)) count=16 2>/dev/null | wc -c)
  echo "region $range len=$len read=$got bytes"
  cnt=$((cnt+1))
  if [ $cnt -ge 5 ]; then break; fi
done
echo DONE
