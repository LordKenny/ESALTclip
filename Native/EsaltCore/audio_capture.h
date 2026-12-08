#pragma once
#include "audio_ring.h"
#include "audio_timeline.h"
#include <thread>
#include <future>
#include <windows.h>
#include <mmdeviceapi.h>
#include <audioclient.h>
#include <wrl/client.h>
class AudioCapture {
    Microsoft::WRL::ComPtr<IAudioClient> client_;
    Microsoft::WRL::ComPtr<IAudioCaptureClient> capture_;
    bool running_{};
    HANDLE readyEvent_{};
    AudioTimeline timeline_;
public:
    AudioRing ring;
    uint64_t packets{},samples{},discontinuities{},badTimestamps{};
    explicit AudioCapture(int64_t capacity):ring(capacity){}
    ~AudioCapture(){stop();if(readyEvent_)CloseHandle(readyEvent_);}
    HANDLE event() const {return readyEvent_;}
    uint64_t snapped() const {return timeline_.snapped;}
    uint64_t resyncs() const {return timeline_.resyncs;}
    HRESULT open(bool loopback);
    HRESULT pump(uint64_t epoch);
    void stop(){if(running_){client_->Stop();running_=false;}capture_.Reset();client_.Reset();}
};
uint64_t esalt_qpc100ns();

class AudioWorker {
    HANDLE stopEvent_{};
    std::thread thread_;
    HRESULT status_{S_OK};
public:
    AudioCapture capture;
    explicit AudioWorker(int64_t capacity):capture(capacity){}
    ~AudioWorker(){stop();if(stopEvent_)CloseHandle(stopEvent_);}
    HRESULT start(bool loopback,uint64_t epoch);
    HRESULT stop();
};
