#include "audio_capture.h"
#include <cmath>
using Microsoft::WRL::ComPtr;
uint64_t esalt_qpc100ns() {
    LARGE_INTEGER q{},freq{};QueryPerformanceCounter(&q);QueryPerformanceFrequency(&freq);
    return uint64_t(q.QuadPart/freq.QuadPart)*10000000ull+
        uint64_t((q.QuadPart%freq.QuadPart)*10000000.0/freq.QuadPart);
}
HRESULT AudioCapture::open(bool loopback) {
    ComPtr<IMMDeviceEnumerator> enumerator;ComPtr<IMMDevice> device;
    auto hr=CoCreateInstance(__uuidof(MMDeviceEnumerator),nullptr,CLSCTX_ALL,IID_PPV_ARGS(&enumerator));
    if(FAILED(hr))return hr;
    if(FAILED(hr=enumerator->GetDefaultAudioEndpoint(loopback?eRender:eCapture,eConsole,&device)))return hr;
    if(FAILED(hr=device->Activate(__uuidof(IAudioClient),CLSCTX_ALL,nullptr,reinterpret_cast<void**>(client_.GetAddressOf()))))return hr;
    WAVEFORMATEX fmt{};fmt.wFormatTag=WAVE_FORMAT_PCM;fmt.nChannels=2;fmt.nSamplesPerSec=48000;
    fmt.wBitsPerSample=16;fmt.nBlockAlign=4;fmt.nAvgBytesPerSec=192000;
    DWORD flags=AUDCLNT_STREAMFLAGS_AUTOCONVERTPCM|AUDCLNT_STREAMFLAGS_SRC_DEFAULT_QUALITY|AUDCLNT_STREAMFLAGS_EVENTCALLBACK;
    readyEvent_=CreateEventW(nullptr,FALSE,FALSE,nullptr);
    if(!readyEvent_)return HRESULT_FROM_WIN32(GetLastError());
    if(loopback)flags|=AUDCLNT_STREAMFLAGS_LOOPBACK;
    if(FAILED(hr=client_->Initialize(AUDCLNT_SHAREMODE_SHARED,flags,0,0,&fmt,nullptr)))return hr;
    if(FAILED(hr=client_->SetEventHandle(readyEvent_)))return hr;
    if(FAILED(hr=client_->GetService(IID_PPV_ARGS(&capture_))))return hr;
    if(FAILED(hr=client_->Start()))return hr;
    running_=true;return S_OK;
}
HRESULT AudioCapture::pump(uint64_t epoch) {
    if(!running_)return E_UNEXPECTED;
    UINT32 available{};
    HRESULT hr{};
    while(SUCCEEDED(hr=capture_->GetNextPacketSize(&available)) && available) {
        BYTE* data{};UINT32 frames{};DWORD flags{};UINT64 time{};
        hr=capture_->GetBuffer(&data,&frames,&flags,nullptr,&time);
        if(FAILED(hr))return hr;
        if(hr==AUDCLNT_S_BUFFER_EMPTY)break;
        ++packets;samples+=frames;
        if(flags&AUDCLNT_BUFFERFLAGS_DATA_DISCONTINUITY)++discontinuities;
        if(flags&AUDCLNT_BUFFERFLAGS_TIMESTAMP_ERROR)++badTimestamps;
        const bool valid=!(flags&AUDCLNT_BUFFERFLAGS_TIMESTAMP_ERROR) && time;
        int64_t measured=valid?int64_t(std::llround((double(time)-double(epoch))*48000.0/10000000.0)):0;
        int64_t pos{};
        if(timeline_.position(valid,measured,frames,(flags&AUDCLNT_BUFFERFLAGS_DATA_DISCONTINUITY)!=0,pos))
            ring.push(pos,(flags&AUDCLNT_BUFFERFLAGS_SILENT)?nullptr:reinterpret_cast<const int16_t*>(data),frames);
        if(FAILED(hr=capture_->ReleaseBuffer(frames)))return hr;
    }
    return hr;
}

HRESULT AudioWorker::start(bool loopback,uint64_t epoch) {
    if(stopEvent_||thread_.joinable())return E_UNEXPECTED;
    stopEvent_=CreateEventW(nullptr,TRUE,FALSE,nullptr);
    if(!stopEvent_)return HRESULT_FROM_WIN32(GetLastError());
    std::promise<HRESULT> ready;auto future=ready.get_future();
    try {
        thread_=std::thread([this,loopback,epoch,p=std::move(ready)]() mutable {
            auto com=CoInitializeEx(nullptr,COINIT_MULTITHREADED);
            auto hr=FAILED(com)?com:capture.open(loopback);
            status_=hr;p.set_value(hr);
            if(SUCCEEDED(hr)) {
                HANDLE events[]={stopEvent_,capture.event()};
                for(;;) {
                    auto wait=WaitForMultipleObjects(2,events,FALSE,50);
                    if(wait==WAIT_OBJECT_0){status_=capture.pump(epoch);break;}
                    if(wait!=WAIT_OBJECT_0+1 && wait!=WAIT_TIMEOUT){status_=HRESULT_FROM_WIN32(GetLastError());break;}
                    status_=capture.pump(epoch);
                    if(FAILED(status_))break;
                }
            }
            capture.stop();
            if(SUCCEEDED(com))CoUninitialize();
        });
    } catch(...) {return E_FAIL;}
    auto hr=future.get();if(FAILED(hr))stop();return hr;
}
HRESULT AudioWorker::stop() {
    if(thread_.joinable()){SetEvent(stopEvent_);thread_.join();}
    return status_;
}
