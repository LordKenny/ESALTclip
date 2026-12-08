#pragma once
#include "core.h"
#include "audio_ring.h"
#include <windows.h>
// Export on the owning thread after stopping capture. Video is copied, audio encoded to AAC.
HRESULT esalt_write_mp4(const wchar_t* path,void* ring,uint32_t width,uint32_t height,uint32_t fps,
    const AudioRing* system,const AudioRing* mic,uint64_t audioOffset=0,
    const AudioRing* const* tracks=nullptr,uint32_t trackCount=0);
HRESULT esalt_write_track_wav(const wchar_t* path,const AudioRing* track,uint64_t first,uint64_t frames);
