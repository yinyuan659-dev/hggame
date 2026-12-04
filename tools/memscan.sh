#!/system/bin/sh
# 只提取 tabledata 的已解析 URL（含动态 GoogleTableVersion）与 hash 文件名，不 dump 其它内容。
PKG=com.com2usholdings.starsailors.android.google.global.normal
PID=$(pidof $PKG | awk '{print $1}')
echo "PID=$PID"
OUT=/data/local/tmp/tabledata_urls.txt
: > $OUT
cat /proc/$PID/maps | while read line; do
  perms=$(echo "$line" | awk '{print $2}')
  case "$perms" in r*) ;; *) continue;; esac
  range=$(echo "$line" | awk '{print $1}')
  s=$((0x$(echo "$range" | cut -d- -f1)))
  e=$((0x$(echo "$range" | cut -d- -f2)))
  len=$((e - s))
  if [ $len -le 0 ] || [ $len -gt 268435456 ]; then continue; fi
  dd if=/proc/$PID/mem bs=4096 skip=$((s/4096)) count=$((len/4096)) 2>/dev/null | \
    grep -a -o 'https://sailor-fn.qpyou.cn/sailor/tabledata[A-Za-z0-9._/{}:-]*' >> $OUT 2>/dev/null
done
echo "---- unique tabledata URLs ----"
sort -u $OUT
echo "---- count ----"
sort -u $OUT | wc -l
