#pragma once
#include "core.h"
#include <windows.h>
#include <d3d11.h>
#include <ffnvcodec/nvEncodeAPI.h>
class Nvenc {
    HMODULE module_{};
    NV_ENCODE_API_FUNCTION_LIST api_{};
    void* session_{};
    NV_ENC_REGISTERED_PTR resource_{};
    NV_ENC_OUTPUT_PTR output_{};
    uint32_t width_{},height_{},fps_{};
    uint64_t next_{};
    bool failed_{};
public:
    Nvenc()=default;
    Nvenc(const Nvenc&)=delete;
    Nvenc& operator=(const Nvenc&)=delete;
    ~Nvenc();
    int32_t start(ID3D11Device*,ID3D11Texture2D*,uint32_t,uint32_t,uint32_t,uint32_t);
    int32_t encode(uint64_t,EsaltPacketCallback,void*);
};
