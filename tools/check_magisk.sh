#!/system/bin/sh
echo "==== android/kernel ===="
getprop ro.build.version.release
getprop ro.build.version.sdk
getprop ro.product.cpu.abi
uname -a
echo "==== selinux ===="
getenforce
echo "==== su / root type ===="
which su
su --version 2>/dev/null
ls -l /system/bin/su /system/xbin/su 2>/dev/null
echo "==== magisk traces ===="
which magisk
ls -la /data/adb/magisk 2>/dev/null | head
ls -la /data/adb/modules 2>/dev/null | head
magisk -v 2>/dev/null
magisk --version 2>/dev/null
echo "==== magisk app ===="
pm list packages 2>/dev/null | grep -i -E 'magisk|topjohnwu|zygisk'
echo "==== zygote / zygisk ===="
getprop | grep -i -E 'zygote|zygisk' 2>/dev/null
ls -la /data/adb/ 2>/dev/null
echo "==== ld / init (writable system?) ===="
mount 2>/dev/null | grep -E ' /system | /system_ext | / ' | head
