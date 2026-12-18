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

// Sets the thread pool's maximum to max_threads, lowering the minimum to it if needed, process-wide; call it before creating the first client.
// Returns false for a value below 1 or one the runtime rejects.
bool limit_managed_thread_pool(int32_t max_threads);

// Blocks until a full collection and pending finalizers have run, process-wide.
// A call made while a collection runs returns when that collection ends, without starting another.
void collect_managed_memory(void);

#endif // PROTON_DRIVE_SDK_H
