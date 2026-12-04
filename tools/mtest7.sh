#!/system/xbin/busybox sh
PKG=com.com2usholdings.starsailors.android.google.global.normal
PID=$(pidof $PKG | awk '{print $1}')
echo "PID=$PID"
# 收集 rw 匿名段，按大小排序取前4
: > /data/local/tmp/rw.txt
cat /proc/$PID/maps | while read line; do
  perms=$(echo "$line" | awk '{print $2}')
  case "$perms" in rw*) ;; *) continue;; esac
  path=$(echo "$line" | awk '{print $6}')
  [ -n "$path" ] && continue
  range=$(echo "$line" | awk '{print $1}')
  hs=$(echo "$range" | cut -d- -f1)
  case "$hs" in ffff*) continue;; esac
  s=$((0x$hs)); e=$((0x$(echo "$range" | cut -d- -f2))); len=$((e-s))
  [ $len -le 0 ] && continue
  echo "$len $range" >> /data/local/tmp/rw.txt
done
sort -rn /data/local/tmp/rw.txt | head -4 | while read len range; do
  hs=$(echo "$range" | cut -d- -f1)
  s=$((0x$hs)); skip=$((s/4096))
  rd=$((len/4096)); [ $rd -gt 16384 ] && rd=16384
  dd if=/proc/$PID/mem bs=4096 skip=$skip count=$rd conv=noerror,sync 2>/dev/null > /data/local/tmp/c.bin
  echo "=== $range len=$len read=$(wc -c </data/local/tmp/c.bin) ==="
  echo "tokens: mscorlib=$(grep -a -c mscorlib /data/local/tmp/c.bin) UnityEngine=$(grep -a -c UnityEngine /data/local/tmp/c.bin) Sailor=$(grep -a -c Sailor /data/local/tmp/c.bin) TGameConst=$(grep -a -c TGameConst /data/local/tmp/c.bin) brace=$(grep -a -c '{' /data/local/tmp/c.bin)"
  echo "strings sample:"; strings -n 8 /data/local/tmp/c.bin 2>/dev/null | head -5
done
rm -f /data/local/tmp/c.bin
echo DONE
