#!/system/bin/sh
PKG=com.com2usholdings.starsailors.android.google.global.normal
PID=$(pidof $PKG | awk '{print $1}')
echo "PID=$PID"
: > /data/local/tmp/big.txt
while read line; do
  perms=$(echo "$line" | awk '{print $2}')
  case "$perms" in r*) ;; *) continue;; esac
  range=$(echo "$line" | awk '{print $1}')
  hs=$(echo "$range" | cut -d- -f1); he=$(echo "$range" | cut -d- -f2)
  # skip kernel high pages
  case "$hs" in ffff*) continue;; esac
  s=$((0x$hs)); e=$((0x$he)); len=$((e - s))
  if [ $len -le 0 ]; then continue; fi
  path=$(echo "$line" | awk '{print $6}')
  echo "$len $range $perms $path" >> /data/local/tmp/big.txt
done < /proc/$PID/maps
echo "===== top 8 biggest readable regions ====="
sort -rn /data/local/tmp/big.txt | head -8
echo "===== sampling each ====="
sort -rn /data/local/tmp/big.txt | head -8 | while read len range perms path; do
  s=$((0x$(echo "$range" | cut -d- -f1)))
  dd if=/proc/$PID/mem bs=4096 skip=$((s/4096)) count=1 2>/dev/null > /data/local/tmp/s.bin
  rb=$(wc -c < /data/local/tmp/s.bin)
  smp=$(strings -n 6 /data/local/tmp/s.bin 2>/dev/null | head -3 | tr '\n' '|')
  echo "$range perms=$perms len=$len read=$rb ascii=[$smp]"
done
echo DONE
