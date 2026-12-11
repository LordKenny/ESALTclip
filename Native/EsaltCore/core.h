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
// Callback is synchronous; compressed bytes remain valid only until it returns.
// Return zero on success, nonzero to abort. Never reenter the session.
typedef int32_t (*EsaltPacketCallback)(const uint8_t*, uint32_t, uint64_t, uint32_t, void*);
ESALT_API int32_t esalt_nvenc_start(void* handle, uint32_t fps, uint32_t qp);
ESALT_API int32_t esalt_nvenc_frame(void* handle, uint64_t frame, EsaltPacketCallback callback, void* user);
ESALT_API void esalt_nvenc_stop(void* handle);
// Video-only Annex B ring. All calls on a ring must be serialized by its owner.
// Push returns S_FALSE when an entire undecodable GOP was dropped.
// The sink is synchronous, must not reenter and returns zero on success.
struct EsaltReplayStats {
    uint64_t first_frame,last_frame,frames,discarded_frames;
    uint32_t bytes,capacity,gops;
};
typedef int32_t (*EsaltReplayWriteCallback)(const uint8_t*,uint32_t,void*);
ESALT_API int32_t esalt_replay_create(uint32_t fps,uint32_t seconds,uint32_t capacity,void** handle);
ESALT_API int32_t esalt_replay_create_adaptive(uint32_t fps,uint32_t seconds,uint32_t initial,uint32_t limit,void** handle);
ESALT_API void esalt_replay_destroy(void* handle);
ESALT_API int32_t esalt_replay_push(void* handle,const uint8_t* data,uint32_t size,uint64_t frame,uint32_t idr);
ESALT_API int32_t esalt_replay_stats(void* handle,EsaltReplayStats* stats);
// Independent compact snapshot; S_FALSE for an empty ring. Caller destroys it.
ESALT_API int32_t esalt_replay_snapshot(void* handle,void** snapshot);
ESALT_API int32_t esalt_replay_write(void* handle,EsaltReplayWriteCallback callback,void* user);
// Individual encoded access units, with up to two spans when the byte ring wraps.
typedef int32_t (*EsaltReplayPacketCallback)(const uint8_t*,uint32_t,const uint8_t*,uint32_t,uint64_t,uint32_t,void*);
ESALT_API int32_t esalt_replay_packets(void* handle,EsaltReplayPacketCallback callback,void* user);
}
