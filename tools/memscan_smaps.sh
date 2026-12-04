#!/system/xbin/busybox sh
PKG=com.com2usholdings.starsailors.android.google.global.normal
PID=$(pidof $PKG | awk '{print $1}')
echo "PID=$PID"
TMP=/data/local/tmp/r.bin
# 解析 smaps：对每个 region 记录其 Rss，Rss>64KB 的才扫
awk '
/^[0-9a-f]+-[0-9a-f]+ / { range=$1; perms=$2; hdr=1; next }
/^Rss:/ { if (hdr && $2+0 > 64) print range, perms, $2; hdr=0 }
' /proc/$PID/smaps > /data/local/tmp/res.txt
echo "resident regions: $(wc -l < /data/local/tmp/res.txt)"
cat /data/local/tmp/res.txt | while read range perms rss; do
  hs=$(echo "$range" | cut -d- -f1); he=$(echo "$range" | cut -d- -f2)
  case "$hs" in ffff*) continue;; esac
  s=$((0x$hs)); e=$((0x$he)); len=$((e-s))
  [ $len -le 0 ] && continue
  [ $len -gt 536870912 ] && continue
  dd if=/proc/$PID/mem bs=4096 skip=$((s/4096)) count=$((len/4096)) conv=noerror,sync 2>/dev/null > $TMP
  cm=$(grep -a -c mscorlib $TMP 2>/dev/null)
  c1=$(grep -a -c TGameConst $TMP 2>/dev/null)
  c2=$(grep -a -c DiffComment $TMP 2>/dev/null)
  c3=$(grep -a -c AttackBase $TMP 2>/dev/null)
  c5=$(grep -a -c tabledata $TMP 2>/dev/null)
  if [ "$cm$c1$c2$c3$c5" != "00000" ]; then
    echo "HIT $range $perms rss=${rss}kB mscorlib=$cm TGameConst=$c1 DiffComment=$c2 AttackBase=$c3 tabledata=$c5"
  fi
done
rm -f $TMP
echo DONE
