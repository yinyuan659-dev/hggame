#!/system/bin/sh
# 在匿名 rw 内存段里找解密后的 Unity AssetBundle（UnityFS 魔数）。
# 命中则 dump 该段，供 PC 侧用 UnityPy 读取其中的 TextAsset（数值表）。
PKG=com.com2usholdings.starsailors.android.google.global.normal
PID=$(pidof $PKG | awk '{print $1}')
echo "PID=$PID"
OUTDIR=/data/local/tmp/ufs
rm -rf $OUTDIR; mkdir -p $OUTDIR
cat /proc/$PID/maps | while read line; do
  perms=$(echo "$line" | awk '{print $2}')
  path=$(echo "$line" | awk '{print $6}')
  case "$perms" in rw*) ;; *) continue;; esac
  # 只看匿名段（无文件路径），排除磁盘 bundle 的 mmap
  if [ -n "$path" ]; then continue; fi
  range=$(echo "$line" | awk '{print $1}')
  s=$((0x$(echo "$range" | cut -d- -f1)))
  e=$((0x$(echo "$range" | cut -d- -f2)))
  len=$((e - s))
  if [ $len -le 0 ] || [ $len -gt 536870912 ]; then continue; fi
  if dd if=/proc/$PID/mem bs=4096 skip=$((s/4096)) count=$((len/4096)) 2>/dev/null | grep -a -q 'UnityFS' 2>/dev/null; then
    echo "UNITYFS-HIT $range len=$len"
    dd if=/proc/$PID/mem bs=4096 skip=$((s/4096)) count=$((len/4096)) 2>/dev/null > $OUTDIR/region_${range}.bin
  fi
done
echo "---- dumps ----"
ls -la $OUTDIR 2>/dev/null
echo DONE
