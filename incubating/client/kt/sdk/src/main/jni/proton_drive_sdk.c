#include <string.h>
#include <jni.h>
#include <android/log.h>
#include "proton_drive_sdk.h"
#include "global.h"

void onResponse(intptr_t bindings_handle, ByteArray value) {
    pushDataToVoidMethod(bindings_handle, value, "onResponse");
}

void Java_me_proton_drive_sdk_internal_ProtonDriveSdkNativeClient_handleRequest(
        JNIEnv *env,
        jclass clazz,
        jlong ref,
        jbyteArray request
) {
    jbyte *bufferElems = (*env)->GetByteArrayElements(env, request, 0);
    ByteArray byteArray;
    byteArray.pointer = (const uint8_t *) bufferElems;
    byteArray.length = (*env)->GetArrayLength(env, request);

    proton_drive_sdk_handle_request(
            byteArray,
            (intptr_t) ref,
            onResponse
    );

    (*env)->ReleaseByteArrayElements(env, request, bufferElems, 0);
}

void Java_me_proton_drive_sdk_internal_ProtonDriveSdkNativeClient_handleResponse(
        JNIEnv *env,
        jclass clazz,
        jlong sdk_handle,
        jbyteArray response
) {
    jbyte *bufferElems = (*env)->GetByteArrayElements(env, response, 0);
    ByteArray byteArray;
    byteArray.pointer = (const uint8_t *) bufferElems;
    byteArray.length = (*env)->GetArrayLength(env, response);

    proton_drive_sdk_handle_response(
            (intptr_t) sdk_handle,
            byteArray
    );

    (*env)->ReleaseByteArrayElements(env, response, bufferElems, 0);
}

void onLogCallback(intptr_t bindings_handle, ByteArray value) {
    pushDataToVoidMethod(bindings_handle, value, "onCallback");
}

long onRead(
        intptr_t bindings_handle,
        ByteArray value,
        intptr_t sdk_handle
) {
    return pushDataAndLongToLongMethod(bindings_handle, value, sdk_handle, "onRead");
}

long onWrite(
        intptr_t bindings_handle,
        ByteArray value,
        intptr_t sdk_handle
) {
    return pushDataAndLongToLongMethod(bindings_handle, value, sdk_handle, "onWrite");
}

void onSeek(
        intptr_t bindings_handle,
        ByteArray value,
        intptr_t sdk_handle
) {
    pushDataAndLongToVoidMethod(bindings_handle, value, sdk_handle, "onSeek");
}

void onYield(intptr_t bindings_handle, ByteArray value) {
    pushDataToVoidMethod(bindings_handle, value, "onYield");
}

void onProgress(intptr_t bindings_handle, ByteArray value) {
    pushDataToVoidMethod(bindings_handle, value, "onProgress");
}

long onSendHttpRequest(
        intptr_t bindings_handle,
        ByteArray value,
        intptr_t sdk_handle
) {
    return pushDataAndLongToLongMethod(bindings_handle, value, sdk_handle, "onSendHttpRequest");
}

void onHttpResponseRead(
        intptr_t bindings_handle,
        ByteArray value,
        intptr_t sdk_handle
) {
    pushDataAndLongToVoidMethod(bindings_handle, value, sdk_handle, "onHttpResponseRead");
}

void onAccountRequest(
        intptr_t bindings_handle,
        ByteArray value,
        intptr_t sdk_handle
) {
    pushDataAndLongToVoidMethod(bindings_handle, value, sdk_handle, "onAccountRequest");
}

void onRecordMetric(
        intptr_t bindings_handle,
        ByteArray value
) {
    pushDataToVoidMethod(bindings_handle, value, "onRecordMetric");
}

long onFeatureEnabled(
        intptr_t bindings_handle,
        ByteArray value
) {
    return pushDataToLongMethod(bindings_handle, value, "onFeatureEnabled");
}

void onSha1(
        intptr_t bindings_handle,
        ByteArray output
) {
    pushDataToVoidMethod(bindings_handle, output, "onSha1");
}

void onSha1Request(
        intptr_t bindings_handle,
        ByteArray value,
        intptr_t sdk_handle
) {
    pushDataAndLongToVoidMethod(bindings_handle, value, sdk_handle, "onSha1Request");
}

void onDispose(
        intptr_t bindings_handle
) {
    pushToVoidMethod(bindings_handle, "onDispose");
}

jlong Java_me_proton_drive_sdk_internal_ProtonDriveSdkNativeClient_getCallbackPointer(
        JNIEnv *env,
        jclass clazz
) {
    return (jlong) (intptr_t) &onLogCallback;
}

jlong Java_me_proton_drive_sdk_internal_ProtonDriveSdkNativeClient_getReadPointer(
        JNIEnv *env,
        jclass clazz
) {
    return (jlong) (intptr_t) &onRead;
}

jlong Java_me_proton_drive_sdk_internal_ProtonDriveSdkNativeClient_getWritePointer(
        JNIEnv *env,
        jclass clazz
) {
    return (jlong) (intptr_t) &onWrite;
}

jlong Java_me_proton_drive_sdk_internal_ProtonDriveSdkNativeClient_getSeekPointer(
        JNIEnv *env,
        jclass clazz
) {
    return (jlong) (intptr_t) &onSeek;
}

jlong Java_me_proton_drive_sdk_internal_ProtonDriveSdkNativeClient_getYieldPointer(
        JNIEnv *env,
        jclass clazz
) {
    return (jlong) (intptr_t) &onYield;
}

jlong Java_me_proton_drive_sdk_internal_ProtonDriveSdkNativeClient_getProgressPointer(
        JNIEnv *env,
        jclass clazz
) {
    return (jlong) (intptr_t) &onProgress;
}

jlong Java_me_proton_drive_sdk_internal_ProtonDriveSdkNativeClient_getHttpClientRequestPointer(
        JNIEnv *env,
        jclass clazz
) {
    return (jlong) (intptr_t) &onSendHttpRequest;
}

jlong Java_me_proton_drive_sdk_internal_ProtonDriveSdkNativeClient_getHttpResponseReadPointer(
        JNIEnv *env,
        jclass clazz
) {
    return (jlong) (intptr_t) &onHttpResponseRead;
}

jlong Java_me_proton_drive_sdk_internal_ProtonDriveSdkNativeClient_getAccountRequestPointer(
        JNIEnv *env,
        jclass clazz
) {
    return (jlong) (intptr_t) &onAccountRequest;
}

jlong Java_me_proton_drive_sdk_internal_ProtonDriveSdkNativeClient_getRecordMetricPointer(
        JNIEnv *env,
        jclass clazz
) {
    return (jlong) (intptr_t) &onRecordMetric;
}

jlong Java_me_proton_drive_sdk_internal_ProtonDriveSdkNativeClient_getFeatureEnabledPointer(
        JNIEnv *env,
        jclass clazz
) {
    return (jlong) (intptr_t) &onFeatureEnabled;
}

jlong Java_me_proton_drive_sdk_internal_ProtonDriveSdkNativeClient_getSha1Pointer(
        JNIEnv *env,
        jclass clazz
) {
    return (jlong) (intptr_t) &onSha1;
}

jlong Java_me_proton_drive_sdk_internal_ProtonDriveSdkNativeClient_getSha1RequestPointer(
        JNIEnv *env,
        jclass clazz
) {
    return (jlong) (intptr_t) &onSha1Request;
}

jlong Java_me_proton_drive_sdk_internal_ProtonDriveSdkNativeClient_getDisposePointer(
        JNIEnv *env,
        jclass clazz
) {
    return (jlong) (intptr_t) &onDispose;
}
