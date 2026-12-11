#include "core.h"
#include "replay_ring.h"
#include <windows.h>
#include <new>
int32_t esalt_replay_create(uint32_t fps,uint32_t seconds,uint32_t capacity,void** handle) {
    if(!handle) return E_POINTER;
    *handle=nullptr;
    if(!fps || fps>144 || !seconds || seconds>600 || !capacity || capacity>512u*1024u*1024u) return E_INVALIDARG;
    try { *handle=new ReplayRing(capacity,uint64_t(fps)*seconds); return S_OK; }
    catch(const std::bad_alloc&) { return E_OUTOFMEMORY; }
    catch(...) { return E_FAIL; }
}
int32_t esalt_replay_create_adaptive(uint32_t fps,uint32_t seconds,uint32_t initial,uint32_t limit,void** handle) {
    if(!handle)return E_POINTER;
    *handle=nullptr;
    if(!fps||fps>144||!seconds||seconds>600||!initial||limit<initial||limit>2048u*1024u*1024u)return E_INVALIDARG;
    try{*handle=new ReplayRing(initial,uint64_t(fps)*seconds,limit);return S_OK;}
    catch(const std::bad_alloc&){return E_OUTOFMEMORY;}
    catch(...){return E_FAIL;}
}
void esalt_replay_destroy(void* handle) { delete static_cast<ReplayRing*>(handle); }
int32_t esalt_replay_push(void* handle,const uint8_t* data,uint32_t size,uint64_t frame,uint32_t idr) {
    if(!handle || !data || !size || idr>1) return E_INVALIDARG;
    try { return static_cast<ReplayRing*>(handle)->push(data,size,frame,idr!=0) ? S_OK : S_FALSE; }
    catch(const std::bad_alloc&) { return E_OUTOFMEMORY; }
    catch(...) { return E_FAIL; }
}
int32_t esalt_replay_stats(void* handle,EsaltReplayStats* stats) {
    if(!handle || !stats) return E_POINTER;
    auto s=static_cast<ReplayRing*>(handle)->stats();
    *stats={s.first,s.last,s.frames,s.discarded,s.bytes,s.capacity,s.gops};
    return S_OK;
}
int32_t esalt_replay_snapshot(void* handle,void** snapshot) {
    if(!handle||!snapshot)return E_POINTER;
    *snapshot=nullptr;
    try {
        auto copy=static_cast<ReplayRing*>(handle)->snapshot();
        if(!copy)return S_FALSE;
        *snapshot=copy.release();return S_OK;
    }
    catch(const std::bad_alloc&){return E_OUTOFMEMORY;}
    catch(...){return E_FAIL;}
}
int32_t esalt_replay_write(void* handle,EsaltReplayWriteCallback callback,void* user) {
    if(!handle || !callback) return E_INVALIDARG;
    auto* ring=static_cast<ReplayRing*>(handle);
    if(!ring->stats().frames) return S_FALSE;
    return ring->write([&](const uint8_t* data,uint32_t n){ return callback(data,n,user)==0; }) ? S_OK : E_ABORT;
}

int32_t esalt_replay_packets(void* handle,EsaltReplayPacketCallback callback,void* user) {
    if(!handle || !callback) return E_INVALIDARG;
    auto* ring=static_cast<ReplayRing*>(handle);
    if(!ring->stats().frames) return S_FALSE;
    return ring->packets([&](const uint8_t* a,uint32_t n,const uint8_t* b,uint32_t m,uint64_t frame,bool idr){
        return callback(a,n,b,m,frame,idr?1u:0u,user)==0;
    }) ? S_OK : E_ABORT;
}
