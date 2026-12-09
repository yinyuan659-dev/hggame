/*
 * Minimal libpairipcore.so stub for POST-DECRYPT peel builds only.
 *
 * Exports expected by libs3e_android.so / Amazon IAP:
 *   JNI_OnLoad / JNI_OnUnload / ExecuteProgram
 *
 * This does NOT implement the pairip VM and does NOT decrypt s3e ctors.
 * Using it in place of the real libpairipcore on a still-encrypted
 * libs3e_android.so will SIGILL in .init_array (HANDOFF §P).
 *
 * Safe only when:
 *   A) libs3e ctors already baked plaintext + DT_INIT neutered, OR
 *   B) libs3e replaced with clean Marmalade 8.6.1 (no ExecuteProgram call),
 *      and this stub only satisfies a leftover DT_NEEDED from a helper SO.
 *
 * Build (NDK r21+, armeabi-v7a):
 *   $NDK/ndk-build   (see jni/Android.mk)
 * or:
 *   clang -shared -o libpairipcore.so pairipcore_stub.c -Wl,-soname,libpairipcore.so
 */
#include <jni.h>
#include <stdint.h>

JNIEXPORT jint JNICALL JNI_OnLoad(JavaVM *vm, void *reserved) {
    (void)vm;
    (void)reserved;
    return JNI_VERSION_1_6;
}

JNIEXPORT void JNICALL JNI_OnUnload(JavaVM *vm, void *reserved) {
    (void)vm;
    (void)reserved;
}

/*
 * Real signature (from DT_INIT trampoline usage):
 *   ExecuteProgram(const void *progData, void *out, int flag)
 * progData for s3e init is the 16-byte id "IvxicbPFMBtXkQQn".
 * Returning 0 = "success / no-op" for post-decrypt peels.
 */
JNIEXPORT jint JNICALL ExecuteProgram(const void *progData, void *out, jint flag) {
    (void)progData;
    (void)out;
    (void)flag;
    return 0;
}
