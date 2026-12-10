#ifndef PROTON_DRIVE_SDK_H
#define PROTON_DRIVE_SDK_H

#include <stdint.h>
#include <stdbool.h>

typedef struct {
    const uint8_t* pointer;
    size_t length;
} ByteArray;

typedef void array_action(intptr_t handle, ByteArray array);

void proton_drive_sdk_handle_request(
    ByteArray request,
    intptr_t bindings_handle,
    array_action response_action
);

void proton_drive_sdk_handle_response(
    intptr_t sdk_handle,
    ByteArray response
);

#endif // PROTON_DRIVE_SDK_H
