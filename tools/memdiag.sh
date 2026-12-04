#!/system/bin/sh
PKG=com.com2usholdings.starsailors.android.google.global.normal
PID=$(pidof $PKG | awk '{print $1}')
echo "PID=$PID"
TMP=/data/local/tmp/r.bin
cat /proc/$PID/maps | while read line; do
  perms=$(echo "$line" | awk '{print $2}')
  case "$perms" in r*) ;; *) continue;; esac
  range=$(echo "$line" | awk '{print $1}')
  path=$(echo "$line" | awk '{print $6}')
  s=$((0x$(echo "$range" | cut -d- -f1)))
  e=$((0x$(echo "$range" | cut -d- -f2)))
  len=$((e - s))
  if [ $len -le 0 ] || [ $len -gt 268435456 ]; then continue; fi
  dd if=/proc/$PID/mem bs=4096 skip=$((s/4096)) count=$((len/4096)) conv=noerror,sync 2>/dev/null > $TMP
  c1=$(grep -a -c 'TCharacterStat' $TMP 2>/dev/null)
  c2=$(grep -a -c 'DiffComment' $TMP 2>/dev/null)
  c3=$(grep -a -c 'AttackBase' $TMP 2>/dev/null)
  c4=$(grep -a -c 'GameConst' $TMP 2>/dev/null)
  if [ "$c1$c2$c3$c4" != "0000" ]; then
    echo "HIT $range $perms TCharStat=$c1 DiffComment=$c2 AttackBase=$c3 GameConst=$c4 [$path]"
  fi
done
rm -f $TMP
echo DONE
