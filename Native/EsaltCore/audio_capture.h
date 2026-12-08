#pragma once
#include "audio_ring.h"
#include <windows.h>
#include <mmdeviceapi.h>
#include <audioclient.h>
#include <wrl/client.h>
class AudioCapture {
    Microsoft::WRL::ComPtr<IAudioClient> client_;
    Microsoft::WRL::ComPtr<IAudioCaptureClient> capture_;
    bool running_{};
public:
    AudioRing ring;
    uint64_t packets{},samples{},discontinuities{},badTimestamps{};
    explicit AudioCapture(int64_t capacity):ring(capacity){}
    ~AudioCapture(){stop();}
    HRESULT open(bool loopback);
    HRESULT pump(uint64_t epoch);
    void stop(){if(running_){client_->Stop();running_=false;}}
};
uint64_t esalt_qpc100ns();
