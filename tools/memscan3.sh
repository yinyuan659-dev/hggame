#!/system/bin/sh
# Phase1: detect regions containing decrypted table text. rw regions only, dd|grep, no disk writes.
PKG=com.com2usholdings.starsailors.android.google.global.normal
PID=$(pidof $PKG | awk '{print $1}')
echo "PID=$PID"
PAT='A.t.t.a.c.k.B.a.s.e|G.a.c.h.a.R.e.w.a.r.d.T.y.p.e|D.i.f.f.C.o.m.m.e.n.t|H.P.B.a.s.e.P.r.o.b|AttackBase|DiffComment|GachaRewardType'
cat /proc/$PID/maps | while read line; do
  perms=$(echo "$line" | awk '{print $2}')
  case "$perms" in rw*) ;; *) continue;; esac
  range=$(echo "$line" | awk '{print $1}')
  s=$((0x$(echo "$range" | cut -d- -f1)))
  e=$((0x$(echo "$range" | cut -d- -f2)))
  len=$((e - s))
  if [ $len -le 0 ] || [ $len -gt 536870912 ]; then continue; fi
  n=$(dd if=/proc/$PID/mem bs=4096 skip=$((s/4096)) count=$((len/4096)) 2>/dev/null | grep -a -E -c "$PAT" 2>/dev/null)
  if [ "$n" -gt 0 ] 2>/dev/null; then
    echo "HIT $range len=$len matches=$n"
  fi
done
echo "DONE"
