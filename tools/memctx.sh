#!/system/bin/sh
# 打印命中 token 的上下文，判断是 JSON 表数据还是 metadata 字段名列表。
PKG=com.com2usholdings.starsailors.android.google.global.normal
PID=$(pidof $PKG | awk '{print $1}')
echo "PID=$PID"
cat /proc/$PID/maps | while read line; do
  perms=$(echo "$line" | awk '{print $2}')
  case "$perms" in r*) ;; *) continue;; esac
  range=$(echo "$line" | awk '{print $1}')
  s=$((0x$(echo "$range" | cut -d- -f1)))
  e=$((0x$(echo "$range" | cut -d- -f2)))
  len=$((e - s))
  if [ $len -le 0 ] || [ $len -gt 536870912 ]; then continue; fi
  ctx=$(dd if=/proc/$PID/mem bs=4096 skip=$((s/4096)) count=$((len/4096)) 2>/dev/null | grep -a -o -m 2 '.\{0,60\}AttackBase.\{0,160\}' 2>/dev/null)
  if [ -n "$ctx" ]; then
    echo "=== $range $perms ==="
    echo "$ctx"
  fi
done
echo "DONE"
