#ifndef OPENRA_PROCESS_RESOURCE_DIAGNOSTICS_H
#define OPENRA_PROCESS_RESOURCE_DIAGNOSTICS_H
#include <mach/mach.h>
#include <os/proc.h>
#include <stdint.h>
#include <string.h>
#include <TargetConditionals.h>

// Fixed-width fields keep the managed/native ABI independent of SDK struct revisions.
typedef struct {
    uint64_t available_bytes;
    uint64_t footprint_bytes;
    uint64_t virtual_bytes;
    uint64_t resident_bytes;
    uint32_t thread_count;
    uint32_t region_count;
    int32_t vm_result;
    int32_t threads_result;
    int32_t cleanup_result;
    uint32_t reserved;
} OpenRAProcessResources;

void OpenRA_iOS_ReadProcessResources(OpenRAProcessResources *result)
{
    memset(result, 0, sizeof(*result));
    result->available_bytes = UINT64_MAX;
#if TARGET_OS_IPHONE
    result->available_bytes = os_proc_available_memory();
#endif
    task_t task = mach_task_self();
    task_vm_info_data_t info = {0};
    mach_msg_type_number_t info_count = TASK_VM_INFO_COUNT;
    result->vm_result = task_info(task, TASK_VM_INFO, (task_info_t)&info, &info_count);
    if (result->vm_result == KERN_SUCCESS) {
        result->virtual_bytes = info.virtual_size;
        result->resident_bytes = info.resident_size;
        result->region_count = info.region_count;
        if (info_count >= TASK_VM_INFO_REV1_COUNT)
            result->footprint_bytes = info.phys_footprint;
    }

    thread_act_array_t threads = NULL;
    mach_msg_type_number_t thread_count = 0;
    result->threads_result = task_threads(task, &threads, &thread_count);
    if (result->threads_result == KERN_SUCCESS) {
        result->thread_count = thread_count;
        // task_threads gives one send right per thread plus a VM allocation.
        // Release every right even if an earlier release reports an error.
        for (mach_msg_type_number_t i = 0; i < thread_count; i++) {
            kern_return_t status = mach_port_deallocate(task, threads[i]);
            if (status != KERN_SUCCESS && result->cleanup_result == KERN_SUCCESS)
                result->cleanup_result = status;
        }
        if (threads != NULL) {
            kern_return_t status = vm_deallocate(task, (vm_address_t)threads,
                (vm_size_t)thread_count * sizeof(*threads));
            if (status != KERN_SUCCESS && result->cleanup_result == KERN_SUCCESS)
                result->cleanup_result = status;
        }
    }
}
#endif
