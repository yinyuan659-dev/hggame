#!/system/bin/sh
# dump decrypted libs3e ctor window from /proc/<pid>/mem
# args: PID BASE_HEX
PID=$1
BASE=$2   # e.g. 0x0b9bc000
# window file-offset 0xc000 .. 0x19000  (page aligned)
# VA = BASE + 0xc000 ; count = 0xd000 bytes = 13 pages
VA=$(printf '%d' $(( $BASE + 0xc000 )) )
PG=4096
SKIP=$(( VA / PG ))
CNT=13
echo "VA=$VA SKIP=$SKIP CNT=$CNT"
dd if=/proc/$PID/mem of=/data/local/tmp/s3e_ctor_mem.bin bs=$PG skip=$SKIP count=$CNT 2>/dev/null
ls -l /data/local/tmp/s3e_ctor_mem.bin
# also hexdump first ctor @ file 0xd45c -> offset within window = 0xd45c-0xc000 = 0x145c
busybox xxd -s 0x145c -l 16 /data/local/tmp/s3e_ctor_mem.bin 2>/dev/null || xxd -s 0x145c -l 16 /data/local/tmp/s3e_ctor_mem.bin 2>/dev/null || od -A x -t x1 -j 0x145c -N 16 /data/local/tmp/s3e_ctor_mem.bin
