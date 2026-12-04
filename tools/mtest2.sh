#!/system/bin/sh
PKG=com.com2usholdings.starsailors.android.google.global.normal
PID=$(pidof $PKG | awk '{print $1}')
echo "PID=$PID"
TMP=/data/local/tmp/chunk.bin
# 遍历所有 rw/r 可读段，用 conv=noerror,sync 读（上限128MB/段），grep 关键 token
while read line; do
  perms=$(echo "$line" | awk '{print $2}')
  case "$perms" in r*) ;; *) continue;; esac
  range=$(echo "$line" | awk '{print $1}')
  hs=$(echo "$range" | cut -d- -f1)
  case "$hs" in ffff*) continue;; esac
  he=$(echo "$range" | cut -d- -f2)
  s=$((0x$hs)); e=$((0x$he)); len=$((e - s))
  if [ $len -le 0 ]; then continue; fi
  pages=$((len/4096)); if [ $pages -gt 32768 ]; then pages=32768; fi
  dd if=/proc/$PID/mem bs=4096 skip=$((s/4096)) count=$pages conv=noerror,sync 2>/dev/null > $TMP
  g=$(grep -a -c -E 'TGameConst|TCharacterStat|Sailor.Table|tabledata|AttackBase' $TMP 2>/dev/null)
  m=$(grep -a -c -E 'mscorlib|System.String' $TMP 2>/dev/null)
  if [ "$g" != "0" ] || [ "$m" != "0" ]; then
    echo "HIT $range $perms gameTok=$g dotnetTok=$m"
  fi
done < /proc/$PID/maps
rm -f $TMP
echo DONE
