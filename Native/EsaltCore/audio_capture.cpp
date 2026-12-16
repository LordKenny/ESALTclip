#include "audio_capture.h"
#include <cmath>
#include <chrono>
#include <cstdio>
#include <audioclientactivationparams.h>
#include <wrl/implements.h>
using Microsoft::WRL::ComPtr;
uint64_t esalt_qpc100ns() {
    LARGE_INTEGER q{},freq{};QueryPerformanceCounter(&q);QueryPerformanceFrequency(&freq);
    return uint64_t(q.QuadPart/freq.QuadPart)*10000000ull+
        uint64_t((q.QuadPart%freq.QuadPart)*10000000.0/freq.QuadPart);
}
HRESULT AudioCapture::open(bool loopback,const std::wstring& endpoint,uint32_t volume) {
    ComPtr<IMMDeviceEnumerator> enumerator;ComPtr<IMMDevice> device;
    auto hr=CoCreateInstance(__uuidof(MMDeviceEnumerator),nullptr,CLSCTX_ALL,IID_PPV_ARGS(&enumerator));
    if(FAILED(hr))return hr;
    hr=endpoint.empty()?enumerator->GetDefaultAudioEndpoint(loopback?eRender:eCapture,eConsole,&device):enumerator->GetDevice(endpoint.c_str(),&device);
    if(FAILED(hr))return hr;
    if(FAILED(hr=device->Activate(__uuidof(IAudioClient),CLSCTX_ALL,nullptr,reinterpret_cast<void**>(client_.GetAddressOf()))))return hr;
    return initialize(loopback,volume);
}
HRESULT AudioCapture::initialize(bool loopback,uint32_t volume,bool process) {
    volume_=std::min(volume,100u);
    HRESULT hr;
    WAVEFORMATEX fmt{};fmt.wFormatTag=WAVE_FORMAT_PCM;fmt.nChannels=2;fmt.nSamplesPerSec=48000;
    fmt.wBitsPerSample=16;fmt.nBlockAlign=4;fmt.nAvgBytesPerSec=192000;
    DWORD flags=AUDCLNT_STREAMFLAGS_AUTOCONVERTPCM|AUDCLNT_STREAMFLAGS_SRC_DEFAULT_QUALITY|AUDCLNT_STREAMFLAGS_EVENTCALLBACK;
    readyEvent_=CreateEventW(nullptr,FALSE,FALSE,nullptr);
    if(!readyEvent_)return HRESULT_FROM_WIN32(GetLastError());
    if(loopback)flags|=AUDCLNT_STREAMFLAGS_LOOPBACK;
    if(process)flags&=~AUDCLNT_STREAMFLAGS_SRC_DEFAULT_QUALITY;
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
        if(timeline_.position(valid,measured,frames,(flags&AUDCLNT_BUFFERFLAGS_DATA_DISCONTINUITY)!=0,pos)) {
            std::lock_guard<std::mutex> lock(ringMutex_);
            ring.push(pos,(flags&AUDCLNT_BUFFERFLAGS_SILENT)?nullptr:reinterpret_cast<const int16_t*>(data),frames,volume_);
        }
        if(FAILED(hr=capture_->ReleaseBuffer(frames)))return hr;
    }
    return hr;
}

HRESULT AudioWorker::start(bool loopback,uint64_t epoch,const std::wstring& endpoint,uint32_t volume) {
    if(stopEvent_||thread_.joinable())return E_UNEXPECTED;
    stopEvent_=CreateEventW(nullptr,TRUE,FALSE,nullptr);
    if(!stopEvent_)return HRESULT_FROM_WIN32(GetLastError());
    std::promise<HRESULT> ready;auto future=ready.get_future();
    try {
        thread_=std::thread([this,loopback,epoch,endpoint,volume,p=std::move(ready)]() mutable {
            auto com=CoInitializeEx(nullptr,COINIT_MULTITHREADED);
            auto hr=FAILED(com)?com:capture.open(loopback,endpoint,volume);
            status_=hr;p.set_value(hr);
            if(SUCCEEDED(hr)) {
                HANDLE events[]={stopEvent_,capture.event()};
                for(;;) {
                    auto wait=WaitForMultipleObjects(2,events,FALSE,50);
                    if(wait==WAIT_OBJECT_0){status_=capture.pump(epoch);break;}
                    if(wait!=WAIT_OBJECT_0+1 && wait!=WAIT_TIMEOUT){status_=HRESULT_FROM_WIN32(GetLastError());break;}
                    status_=capture.pump(epoch);
                    if(FAILED(status_.load()))break;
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
    return status_.load();
}

namespace {
class Activation final : public Microsoft::WRL::RuntimeClass<
    Microsoft::WRL::RuntimeClassFlags<Microsoft::WRL::ClassicCom>,
    IActivateAudioInterfaceCompletionHandler,Microsoft::WRL::FtmBase> {
public:
    HANDLE done=CreateEventW(nullptr,TRUE,FALSE,nullptr);
    HRESULT result=E_FAIL;
    ComPtr<IAudioClient> client;
    AUDIOCLIENT_ACTIVATION_PARAMS params{};
    PROPVARIANT blob{};
    ~Activation(){if(done)CloseHandle(done);}
    HRESULT STDMETHODCALLTYPE ActivateCompleted(IActivateAudioInterfaceAsyncOperation* op) override {
        HRESULT activation{};ComPtr<IUnknown> obj;
        result=op->GetActivateResult(&activation,&obj);
        if(SUCCEEDED(result))result=activation;
        if(SUCCEEDED(result))result=obj.As(&client);
        SetEvent(done);return S_OK;
    }
};
}
HRESULT AudioCapture::openProcess(DWORD pid,uint32_t volume) {
    auto cb=Microsoft::WRL::Make<Activation>();
    if(!cb||!cb->done)return E_OUTOFMEMORY;
    cb->params.ActivationType=AUDIOCLIENT_ACTIVATION_TYPE_PROCESS_LOOPBACK;
    cb->params.ProcessLoopbackParams.TargetProcessId=pid;
    cb->params.ProcessLoopbackParams.ProcessLoopbackMode=PROCESS_LOOPBACK_MODE_INCLUDE_TARGET_PROCESS_TREE;
    cb->blob.vt=VT_BLOB;cb->blob.blob.cbSize=sizeof(cb->params);
    cb->blob.blob.pBlobData=reinterpret_cast<BYTE*>(&cb->params);
    ComPtr<IActivateAudioInterfaceAsyncOperation> op;
    auto hr=ActivateAudioInterfaceAsync(VIRTUAL_AUDIO_DEVICE_PROCESS_LOOPBACK,__uuidof(IAudioClient),&cb->blob,cb.Get(),&op);
    if(FAILED(hr))return hr;
    if(WaitForSingleObject(cb->done,3000)!=WAIT_OBJECT_0)return HRESULT_FROM_WIN32(ERROR_TIMEOUT);
    if(FAILED(cb->result))return cb->result;
    client_=cb->client;
    return initialize(true,volume,true);
}
HRESULT ProcessTrack::start(uint64_t epoch,uint32_t volume){
    try{
        thread_=std::thread([this,epoch,volume]{
            auto com=CoInitializeEx(nullptr,COINIT_MULTITHREADED);
            if(FAILED(com)){lastError_=com;std::fprintf(stderr,"Process audio COM failed: %08x\n",unsigned(com));initialAttemptDone_=true;return;}
            DWORD active=0,previous=0;
            auto retry=std::chrono::steady_clock::now();
            while(!stop_){
                DWORD pid=wanted_.load();
                if(pid!=active){
                    connectedPid_=0;capture.stop();active=0;
                    if(pid!=previous){retry=std::chrono::steady_clock::now();previous=pid;}
                    if(pid && std::chrono::steady_clock::now()>=retry){
                        auto hr=capture.openProcess(pid,volume);
                        lastError_=hr;
                        if(SUCCEEDED(hr)){active=pid;connectedPid_=pid;}
                        initialAttemptDone_=true;
                        if(FAILED(hr))
                        {std::fprintf(stderr,"Process audio PID=%lu: 0x%08x\n",static_cast<unsigned long>(pid),unsigned(hr));capture.stop();retry=std::chrono::steady_clock::now()+std::chrono::seconds(2);}
                    }
                }
                if(active){
                    WaitForSingleObject(capture.event(),25);
                    auto hr=capture.pump(epoch);
                    if(FAILED(hr)){lastError_=hr;connectedPid_=0;capture.stop();active=0;retry=std::chrono::steady_clock::now()+std::chrono::seconds(2);}
                }else std::this_thread::sleep_for(std::chrono::milliseconds(50));
            }
            connectedPid_=0;capture.stop();CoUninitialize();
        });
        return S_OK;
    }catch(...){return E_FAIL;}
}
