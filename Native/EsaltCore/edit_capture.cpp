// Experimental window-only capture. No desktop or software encoder fallback.
#include "nvenc.h"
#include "edit_crop.h"
#include <dwmapi.h>
#include "audio_capture.h"
#include "mp4_writer.h"
#include <winrt/Windows.Foundation.h>
#include <winrt/Windows.Graphics.Capture.h>
#include <winrt/Windows.Graphics.DirectX.h>
#include <winrt/Windows.Graphics.DirectX.Direct3D11.h>
#include <windows.graphics.capture.interop.h>
#include <windows.graphics.directx.direct3d11.interop.h>
#include <wrl/client.h>
#include <dxgi1_6.h>
#include <chrono>
#include <thread>
#include <memory>
#include <iostream>
#include <cstdio>
#include <cwchar>
#include <cmath>
using namespace winrt;
using namespace winrt::Windows::Graphics::Capture;
using namespace winrt::Windows::Graphics::DirectX;
using namespace winrt::Windows::Graphics::DirectX::Direct3D11;
using Microsoft::WRL::ComPtr;
using Clock=std::chrono::steady_clock;
namespace {
struct Apartment {
    Apartment(){winrt::init_apartment(winrt::apartment_type::multi_threaded);}
    ~Apartment(){winrt::uninit_apartment();}
};
edit_capture::Bounds bounds(RECT r) { return {r.left,r.top,r.right,r.bottom}; }
edit_capture::Crop measureClient(HWND hwnd,int w,int h){
    RECT client{},visible{},outer{};
    if(!GetClientRect(hwnd,&client))throw hresult_error(E_FAIL,L"Cannot measure CS2 client");
    POINT origin{client.left,client.top};
    if(!ClientToScreen(hwnd,&origin))throw hresult_error(E_FAIL,L"Cannot locate CS2 client");
    OffsetRect(&client,origin.x-client.left,origin.y-client.top);
    if(FAILED(DwmGetWindowAttribute(hwnd,DWMWA_EXTENDED_FRAME_BOUNDS,&visible,sizeof visible)))visible={};
    if(!GetWindowRect(hwnd,&outer))outer={};
    std::fprintf(stderr,"Edit capture: WGC %dx%d, client %ldx%ld, DWM %ldx%ld, window %ldx%ld\n",
        w,h,client.right-client.left,client.bottom-client.top,visible.right-visible.left,
        visible.bottom-visible.top,outer.right-outer.left,outer.bottom-outer.top);
    auto crop=edit_capture::clientCrop(w,h,bounds(client),bounds(visible),bounds(outer));
    if(!crop)throw hresult_error(E_INVALIDARG,L"Cannot map CS2 client to WGC frame");
    std::fprintf(stderr,"Edit capture: client crop x=%u y=%u output=%ux%u\n",crop->x,crop->y,crop->width,crop->height);
    return *crop;
}
struct WindowCapture {
    ComPtr<ID3D11Device> device;
    ComPtr<ID3D11DeviceContext> context;
    ComPtr<ID3D11Texture2D> texture;
    GraphicsCaptureItem item{nullptr};
    Direct3D11CaptureFramePool pool{nullptr};
    GraphicsCaptureSession session{nullptr};
    winrt::Windows::Graphics::SizeInt32 sourceSize{};
    D3D11_BOX sourceBox{};
    unsigned width{},height{};
    Clock::time_point lastUpdate{};
    ~WindowCapture(){
        try{if(session)session.Close();}catch(...){}
        try{if(pool)pool.Close();}catch(...){}
    }
    void open(HWND hwnd){
        if(!GraphicsCaptureSession::IsSupported())throw hresult_error(E_NOTIMPL);
        ComPtr<IDXGIFactory6> factory;
        check_hresult(CreateDXGIFactory1(IID_PPV_ARGS(&factory)));
        ComPtr<IDXGIAdapter1> gpu;
        for(UINT i=0;;++i){
            ComPtr<IDXGIAdapter1> candidate;
            auto hr=factory->EnumAdapterByGpuPreference(i,DXGI_GPU_PREFERENCE_HIGH_PERFORMANCE,IID_PPV_ARGS(&candidate));
            if(hr==DXGI_ERROR_NOT_FOUND)break;
            check_hresult(hr);
            DXGI_ADAPTER_DESC1 desc{};check_hresult(candidate->GetDesc1(&desc));
            if(desc.VendorId==0x10de && !(desc.Flags&DXGI_ADAPTER_FLAG_SOFTWARE)){gpu=candidate;break;}
        }
        if(!gpu)throw hresult_error(DXGI_ERROR_NOT_FOUND,L"NVIDIA GPU unavailable");
        check_hresult(D3D11CreateDevice(gpu.Get(),D3D_DRIVER_TYPE_UNKNOWN,nullptr,D3D11_CREATE_DEVICE_BGRA_SUPPORT,
            nullptr,0,D3D11_SDK_VERSION,&device,nullptr,&context));
        ComPtr<IDXGIDevice> dxgi;check_hresult(device.As(&dxgi));
        winrt::com_ptr<::IInspectable> inspectable;
        check_hresult(CreateDirect3D11DeviceFromDXGIDevice(dxgi.Get(),inspectable.put()));
        auto runtime=inspectable.as<IDirect3DDevice>();
        auto interop=winrt::get_activation_factory<GraphicsCaptureItem,IGraphicsCaptureItemInterop>();
        check_hresult(interop->CreateForWindow(hwnd,winrt::guid_of<GraphicsCaptureItem>(),winrt::put_abi(item)));
        sourceSize=item.Size();
        const auto crop=measureClient(hwnd,sourceSize.Width,sourceSize.Height);
        width=crop.width;height=crop.height;
        if((width&1)||(height&1))throw hresult_error(E_INVALIDARG,L"Odd CS2 client dimensions");
        sourceBox={crop.x,crop.y,0,crop.x+width,crop.y+height,1};
        D3D11_TEXTURE2D_DESC desc{};
        desc.Width=width;desc.Height=height;desc.MipLevels=1;desc.ArraySize=1;desc.Format=DXGI_FORMAT_B8G8R8A8_UNORM;
        desc.SampleDesc.Count=1;desc.Usage=D3D11_USAGE_DEFAULT;
        check_hresult(device->CreateTexture2D(&desc,nullptr,&texture));
        pool=Direct3D11CaptureFramePool::CreateFreeThreaded(runtime,DirectXPixelFormat::B8G8R8A8UIntNormalized,3,sourceSize);
        session=pool.CreateCaptureSession(item);
        // Fail closed if cursor exclusion is unavailable.
        session.IsCursorCaptureEnabled(false);
        session.StartCapture();
    }
    bool poll(){
        bool updated=false;
        for(int i=0;i<3;++i){
            auto frame=pool.TryGetNextFrame();
            if(!frame)break;
            auto size=frame.ContentSize();
            if(size.Width!=sourceSize.Width||size.Height!=sourceSize.Height)throw hresult_error(DXGI_ERROR_ACCESS_LOST,L"Window resized");
            auto access=frame.Surface().as<::Windows::Graphics::DirectX::Direct3D11::IDirect3DDxgiInterfaceAccess>();
            ComPtr<ID3D11Texture2D> src;
            check_hresult(access->GetInterface(IID_PPV_ARGS(&src)));
            D3D11_TEXTURE2D_DESC desc{};src->GetDesc(&desc);
            if(desc.Width<sourceBox.right||desc.Height<sourceBox.bottom||desc.Format!=DXGI_FORMAT_B8G8R8A8_UNORM)throw hresult_error(E_FAIL);
            context->CopySubresourceRegion(texture.Get(),0,0,0,0,src.Get(),0,&sourceBox);
            frame.Close();updated=true;lastUpdate=Clock::now();
        }
        return updated;
    }
};
int32_t packet(const uint8_t* bytes,uint32_t size,uint64_t frame,uint32_t idr,void* ring){
    return esalt_replay_push(ring,bytes,size,frame,idr)==S_OK?0:-1;
}
bool number(const wchar_t* text,uint64_t& value){
    wchar_t* end{};if(!text||!*text||*text==L'-')return false;
    value=std::wcstoull(text,&end,10);return end!=text&&!*end;
}
void requireForeground(HWND hwnd,DWORD pid){
    DWORD actual{};GetWindowThreadProcessId(GetForegroundWindow(),&actual);
    DWORD owner{};GetWindowThreadProcessId(hwnd,&owner);
    if(!IsWindow(hwnd)||actual!=pid||owner!=pid||IsIconic(hwnd))throw hresult_error(E_ABORT,L"CS2 window lost foreground");
}
int run(HWND hwnd,DWORD pid,uint32_t frames,const wchar_t* path){
    constexpr uint32_t fps=60,qp=23,MiB=1024u*1024u;
    requireForeground(hwnd,pid);
    std::fprintf(stderr,"Edit capture: opening WGC window\n");
    WindowCapture cap;cap.open(hwnd);
    auto until=Clock::now()+std::chrono::seconds(5);
    while(!cap.poll()){
        requireForeground(hwnd,pid);
        if(Clock::now()>until)throw hresult_error(E_FAIL,L"No initial window frame");
        std::this_thread::sleep_for(std::chrono::milliseconds(10));
    }
    std::fprintf(stderr,"Edit capture: WGC ready %ux%u; opening NVENC\n",cap.width,cap.height);
    Nvenc encoder;
    check_hresult(encoder.start(cap.device.Get(),cap.texture.Get(),cap.width,cap.height,fps,qp));
    void* raw{};
    auto seconds=(frames+fps-1)/fps+4;
    check_hresult(esalt_replay_create_adaptive(fps,seconds,64*MiB,512*MiB,&raw));
    std::unique_ptr<void,decltype(&esalt_replay_destroy)> ring(raw,esalt_replay_destroy);
    auto epoch=esalt_qpc100ns();
    ProcessTrack audio(int64_t(seconds+20)*48000);
    audio.target(pid);check_hresult(audio.start(epoch,100));
    std::fprintf(stderr,"Edit capture: waiting for audio connection, not packets\n");
    until=Clock::now()+std::chrono::seconds(12);
    while(!audio.connected()){
        requireForeground(hwnd,pid);cap.poll();
        if(Clock::now()>until){
            auto hr=audio.lastError();
            throw hresult_error(FAILED(hr)?hr:HRESULT_FROM_WIN32(ERROR_TIMEOUT),L"Process audio activation failed");
        }
        std::this_thread::sleep_for(std::chrono::milliseconds(15));
    }
    // A paused demo may never emit packets. The initialized WASAPI client is sufficient.
    std::fprintf(stderr,"Edit capture: audio connected (packets=%d); READY\n",int(audio.capture.hasAudioPacket()));
    std::cout<<"READY "<<cap.width<<" "<<cap.height<<std::endl;
    std::string command;
    if(!std::getline(std::cin,command)||command!="START")return 3;
    requireForeground(hwnd,pid);
    cap.poll();
    auto start=Clock::now();
    uint64_t audioOffset=(esalt_qpc100ns()-epoch)*48000/10000000;
    std::fprintf(stderr,"Edit capture: START received\n");
    uint64_t updates=0,late=0;
    for(uint64_t i=0;i<frames;++i){
        auto deadline=start+std::chrono::microseconds(i*1000000/fps);
        std::this_thread::sleep_until(deadline);
        requireForeground(hwnd,pid);
        if(!audio.connected())throw hresult_error(E_FAIL,L"Process audio disconnected during capture");
        if(Clock::now()-deadline>std::chrono::milliseconds(250))throw hresult_error(E_FAIL,L"Capture cannot maintain frame timing");
        if(Clock::now()-deadline>std::chrono::milliseconds(16))++late;
        if(cap.poll())++updates;
        if(i>60&&Clock::now()-cap.lastUpdate>std::chrono::seconds(1))throw hresult_error(E_FAIL,L"Stalled window capture");
        check_hresult(encoder.encode(i,packet,raw));
    }
    std::this_thread::sleep_until(start+std::chrono::microseconds(uint64_t(frames)*1000000/fps));
    std::cout<<"CAPTURED"<<std::endl;
    EsaltReplayStats stats{};check_hresult(esalt_replay_stats(raw,&stats));
    if(stats.first_frame!=0||stats.frames!=frames||stats.discarded_frames||!updates)
        throw hresult_error(E_FAIL,L"Incomplete encoded segment");
    auto required=audioOffset+uint64_t(frames)*48000/fps;
    // Allow the last WASAPI packet to arrive before freezing the audio ring.
    std::this_thread::sleep_for(std::chrono::milliseconds(300));
    if(!audio.connected())throw hresult_error(E_FAIL,L"Process audio disconnected before export");
    audio.stop();
    auto pcm=audio.capture.snapshot();
    // WASAPI loopback may omit silent periods, including the final paused tail.
    // AudioRing.copyFrames zero-fills uncovered ranges; never substitute system audio.
    if(pcm.end()<int64_t(required))
        std::fprintf(stderr,"Edit capture: silent/unreported audio tail %lld frames; zero-filled\n",(long long)(int64_t(required)-pcm.end()));
    if(!pcm.end())std::fprintf(stderr,"Edit capture: no process packets during this segment; audio track is silent\n");
    std::fprintf(stderr,"Edit capture: frames=%u updates=%llu late=%llu audioEnd=%lld offset=%llu\n",frames,
        (unsigned long long)updates,(unsigned long long)late,(long long)pcm.end(),(unsigned long long)audioOffset);
    check_hresult(esalt_write_mp4(path,raw,cap.width,cap.height,fps,&pcm,nullptr,audioOffset));
    std::cout<<"SAVED"<<std::endl;
    return 0;
}
}
int wmain(int argc,wchar_t** argv){
    uint64_t hwnd{},pid{},frames{};
    if(argc!=5||!number(argv[1],hwnd)||!number(argv[2],pid)||!number(argv[3],frames)||!hwnd||!pid||pid>UINT32_MAX||frames<30||frames>180*60)return 1;
    // GetWindowRect and ClientToScreen must use the same physical pixels as WGC/DWM.
    if(!SetThreadDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2)){
        std::fprintf(stderr,"Edit capture: cannot enable per-monitor DPI awareness (%lu)\n",GetLastError());
        return 2;
    }
    try{Apartment apartment;return run(reinterpret_cast<HWND>(static_cast<uintptr_t>(hwnd)),DWORD(pid),uint32_t(frames),argv[4]);}
    catch(const winrt::hresult_error& e){std::fprintf(stderr,"Native Edit Capture: 0x%08x %s\n",unsigned(e.code().value),winrt::to_string(e.message()).c_str());return 2;}
    catch(const std::exception& e){std::fprintf(stderr,"Native Edit Capture: %s\n",e.what());return 2;}
    catch(...){return 2;}
}
