#!/system/xbin/busybox sh
# 用 busybox(64位算术) 修正偏移；conv=noerror,sync 跳过未映射页。
PKG=com.com2usholdings.starsailors.android.google.global.normal
PID=$(pidof $PKG | awk '{print $1}')
echo "PID=$PID"
TMP=/data/local/tmp/r.bin
cat /proc/$PID/maps | while read line; do
  perms=$(echo "$line" | awk '{print $2}')
  case "$perms" in r*) ;; *) continue;; esac
  range=$(echo "$line" | awk '{print $1}')
  hs=$(echo "$range" | cut -d- -f1); he=$(echo "$range" | cut -d- -f2)
  case "$hs" in ffff*) continue;; esac
  s=$((0x$hs)); e=$((0x$he)); len=$((e - s))
  [ $len -le 0 ] && continue
  [ $len -gt 536870912 ] && continue
  skip=$((s/4096)); cnt=$((len/4096))
  dd if=/proc/$PID/mem bs=4096 skip=$skip count=$cnt conv=noerror,sync 2>/dev/null > $TMP
  c1=$(grep -a -c 'TGameConst' $TMP 2>/dev/null)
  c2=$(grep -a -c 'TCharacterStat' $TMP 2>/dev/null)
  c3=$(grep -a -c 'DiffComment' $TMP 2>/dev/null)
  c4=$(grep -a -c 'AttackBase' $TMP 2>/dev/null)
  c5=$(grep -a -c 'tabledata' $TMP 2>/dev/null)
  if [ "$c1$c2$c3$c4$c5" != "00000" ]; then
    echo "HIT $range $perms TGameConst=$c1 TCharStat=$c2 DiffComment=$c3 AttackBase=$c4 tabledata=$c5"
  fi
done
rm -f $TMP
echo DONE
