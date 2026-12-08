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
    DWORD flags=AUDCLNT_STREAMFLAGS_AUTOCONVERTPCM|AUDCLNT_STREAMFLAGS_SRC_DEFAULT_QUALITY;
    if(loopback)flags|=AUDCLNT_STREAMFLAGS_LOOPBACK;
    if(FAILED(hr=client_->Initialize(AUDCLNT_SHAREMODE_SHARED,flags,2000000,0,&fmt,nullptr)))return hr;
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
        if(!(flags&AUDCLNT_BUFFERFLAGS_TIMESTAMP_ERROR) && time) {
            auto pos=int64_t(std::llround((double(time)-double(epoch))*48000.0/10000000.0));
            ring.push(pos,(flags&AUDCLNT_BUFFERFLAGS_SILENT)?nullptr:reinterpret_cast<const int16_t*>(data),frames);
        } else if(ring.end()>0) {
            ring.push(ring.end(),(flags&AUDCLNT_BUFFERFLAGS_SILENT)?nullptr:reinterpret_cast<const int16_t*>(data),frames);
        }
        if(FAILED(hr=capture_->ReleaseBuffer(frames)))return hr;
    }
    return hr;
}
