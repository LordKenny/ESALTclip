#pragma once
#include "audio_ring.h"
#include "audio_timeline.h"
#include <thread>
#include <future>
#include <mutex>
#include <atomic>
#include <string>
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
    std::mutex ringMutex_;
    uint32_t volume_{100};
public:
    AudioRing ring;
    uint64_t packets{},samples{},discontinuities{},badTimestamps{};
    explicit AudioCapture(int64_t capacity):ring(capacity){}
    ~AudioCapture(){stop();if(readyEvent_)CloseHandle(readyEvent_);}
    HANDLE event() const {return readyEvent_;}
    uint64_t snapped() const {return timeline_.snapped;}
    uint64_t resyncs() const {return timeline_.resyncs;}
    HRESULT open(bool loopback,const std::wstring& endpoint=L"",uint32_t volume=100);
    HRESULT openProcess(DWORD pid,uint32_t volume);
    HRESULT initialize(bool loopback,uint32_t volume,bool process=false);
    AudioRing snapshot(){std::lock_guard<std::mutex> lock(ringMutex_);return ring;}
    bool hasAudioPacket(){std::lock_guard<std::mutex> lock(ringMutex_);return ring.end()>0;}
    HRESULT pump(uint64_t epoch);
    void stop(){if(running_){client_->Stop();running_=false;}capture_.Reset();client_.Reset();if(readyEvent_){CloseHandle(readyEvent_);readyEvent_=nullptr;}timeline_=AudioTimeline{};}
};
uint64_t esalt_qpc100ns();

class AudioWorker {
    HANDLE stopEvent_{};
    std::thread thread_;
    std::atomic<HRESULT> status_{S_OK};
public:
    AudioCapture capture;
    explicit AudioWorker(int64_t capacity):capture(capacity){}
    ~AudioWorker(){stop();if(stopEvent_)CloseHandle(stopEvent_);}
    HRESULT start(bool loopback,uint64_t epoch,const std::wstring& endpoint=L"",uint32_t volume=100);
    HRESULT status() const {return status_.load();}
    HRESULT stop();
};

class ProcessTrack {
    std::atomic<DWORD> wanted_{};
    std::atomic<bool> stop_{};
    std::atomic<bool> initialAttemptDone_{};
    std::atomic<DWORD> connectedPid_{};
    std::atomic<HRESULT> lastError_{S_OK};
    std::thread thread_;
public:
    AudioCapture capture;
    explicit ProcessTrack(int64_t capacity):capture(capacity){}
    ~ProcessTrack(){stop();}
    void target(DWORD pid){wanted_=pid;}
    bool primed(){return !wanted_.load() || initialAttemptDone_.load();}
    bool connected() const {auto pid=wanted_.load();return pid!=0&&connectedPid_.load()==pid;}
    HRESULT lastError() const {return lastError_.load();}
    HRESULT start(uint64_t epoch,uint32_t volume);
    void stop(){stop_=true;if(thread_.joinable())thread_.join();}
};
