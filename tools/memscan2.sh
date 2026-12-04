#!/system/bin/sh
# 被动内存扫描：定位“解密后表文本”所在的可读内存段。
# C# 字符串为 UTF-16LE：用 grep 的 "." 匹配字符间的 \x00（如 "GameConst" -> "G.a.m.e.C.o.n.s.t"）。
# 命中则把该内存段 dump 到 /data/local/tmp/memdump/ 供后续拉取解析。
PKG=com.com2usholdings.starsailors.android.google.global.normal
PID=$(pidof $PKG | awk '{print $1}')
echo "PID=$PID"
OUTDIR=/data/local/tmp/memdump
rm -rf $OUTDIR; mkdir -p $OUTDIR
# 特征 token（UTF-16LE，用 . 代替 \0）。涵盖多张表的独特列名。
PATTERNS='A.t.t.a.c.k.B.a.s.e|G.a.c.h.a.R.e.w.a.r.d.T.y.p.e|D.i.f.f.C.o.m.m.e.n.t|G.a.m.e.C.o.n.s.t|H.P.B.a.s.e.P.r.o.b'
# 也试 ASCII/UTF-8 原文
PATTERNS_ASCII='AttackBase|GachaRewardType|DiffComment|HPBaseProb'
hits=0
cat /proc/$PID/maps | while read line; do
  perms=$(echo "$line" | awk '{print $2}')
  case "$perms" in r*) ;; *) continue;; esac
  range=$(echo "$line" | awk '{print $1}')
  s=$((0x$(echo "$range" | cut -d- -f1)))
  e=$((0x$(echo "$range" | cut -d- -f2)))
  len=$((e - s))
  if [ $len -le 0 ] || [ $len -gt 536870912 ]; then continue; fi
  tmp=$OUTDIR/region_${range}.bin
  dd if=/proc/$PID/mem bs=4096 skip=$((s/4096)) count=$((len/4096)) 2>/dev/null > $tmp
  if grep -a -E -q "$PATTERNS" $tmp 2>/dev/null || grep -a -E -q "$PATTERNS_ASCII" $tmp 2>/dev/null; then
    echo "HIT region $range size=$len"
  else
    rm -f $tmp
  fi
done
echo "---- kept dumps ----"
ls -la $OUTDIR 2>/dev/null
du -sh $OUTDIR 2>/dev/null
