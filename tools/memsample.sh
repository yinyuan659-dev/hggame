#!/system/bin/sh
# dump 第一个含 "DiffComment"（UTF-16 或 ASCII）的可读内存段，供 PC 侧判断格式。
PKG=com.com2usholdings.starsailors.android.google.global.normal
PID=$(pidof $PKG | awk '{print $1}')
echo "PID=$PID"
OUT=/data/local/tmp/sample.bin
rm -f $OUT
cat /proc/$PID/maps | while read line; do
  perms=$(echo "$line" | awk '{print $2}')
  case "$perms" in r*) ;; *) continue;; esac
  range=$(echo "$line" | awk '{print $1}')
  s=$((0x$(echo "$range" | cut -d- -f1)))
  e=$((0x$(echo "$range" | cut -d- -f2)))
  len=$((e - s))
  if [ $len -le 0 ] || [ $len -gt 268435456 ]; then continue; fi
  if dd if=/proc/$PID/mem bs=4096 skip=$((s/4096)) count=$((len/4096)) 2>/dev/null | grep -a -q -E 'D.i.f.f.C.o.m.m.e.n.t|DiffComment' 2>/dev/null; then
    echo "SAMPLE from $range $perms len=$len"
    dd if=/proc/$PID/mem bs=4096 skip=$((s/4096)) count=$((len/4096)) 2>/dev/null > $OUT
    break
  fi
done
ls -la $OUT 2>/dev/null
echo DONE
