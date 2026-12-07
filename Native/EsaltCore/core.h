#pragma once
#include <stdint.h>
#ifdef ESALT_EXPORTS
#define ESALT_API __declspec(dllexport)
#else
#define ESALT_API __declspec(dllimport)
#endif
extern "C" {
struct EsaltStats {
    uint64_t acquired, updated, timeouts, accumulated, errors;
    uint32_t width, height;
};
ESALT_API uint32_t esalt_abi_version();
ESALT_API int32_t esalt_create(uint32_t adapter, uint32_t output, void** handle);
ESALT_API int32_t esalt_poll(void* handle, uint32_t timeout_ms, EsaltStats* stats);
ESALT_API void esalt_destroy(void* handle);
}
