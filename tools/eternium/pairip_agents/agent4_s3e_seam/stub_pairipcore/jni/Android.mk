LOCAL_PATH := $(call my-dir)

include $(CLEAR_VARS)
LOCAL_MODULE := pairipcore
LOCAL_SRC_FILES := ../pairipcore_stub.c
LOCAL_CFLAGS := -Wall -O2
include $(BUILD_SHARED_LIBRARY)
