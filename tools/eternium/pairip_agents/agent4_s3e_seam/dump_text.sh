#!/system/bin/sh
# dump libs3e code/rodata region (file 0xc000..0xbe000) from decrypted memory
PID=$1
BASE=$2   # 0x0b9bc000
VA=$(( $BASE + 0xc000 ))
PG=4096
SKIP=$(( VA / PG ))
CNT=$(( (0xbe000 - 0xc000) / PG ))   # 178 pages
echo "VA=$VA SKIP=$SKIP CNT=$CNT bytes=$(( CNT * PG ))"
dd if=/proc/$PID/mem of=/data/local/tmp/s3e_text_mem.bin bs=$PG skip=$SKIP count=$CNT 2>/dev/null
chmod 644 /data/local/tmp/s3e_text_mem.bin
ls -l /data/local/tmp/s3e_text_mem.bin
