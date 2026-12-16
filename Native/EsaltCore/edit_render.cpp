// Offline 1080p60 edit rendering. Media Foundation decode, D3D11 effects, shared NVENC/MP4.
#include "nvenc.h"
#include "mp4_writer.h"
#include "../EsaltEditCore/compositor.h"
#include "../EsaltEditCore/effects.h"
#include <wincodec.h>
#include <mfapi.h>
#include <mfidl.h>
#include <mfreadwrite.h>
#include <dxgi1_6.h>
#include <wrl/client.h>
#include <vector>
#include <memory>
#include <string>
#include <iostream>
#include <cstdio>
#include <cwchar>
#include <cstring>
#include <cmath>
#include <algorithm>
#include <stdexcept>
using Microsoft::WRL::ComPtr;
namespace {
constexpr unsigned width=1920,height=1080,fps=60,MiB=1024u*1024u;
struct Failure {HRESULT hr;const char* stage;};
void check(HRESULT hr,const char* stage){if(FAILED(hr))throw Failure{hr,stage};}
struct Platform {
    bool com{},mf{};
    Platform(){check(CoInitializeEx(nullptr,COINIT_MULTITHREADED),"COM");com=true;
        auto hr=MFStartup(MF_VERSION);if(FAILED(hr)){CoUninitialize();com=false;check(hr,"MF");}mf=true;}
    ~Platform(){if(mf)MFShutdown();if(com)CoUninitialize();}
};
struct Shot{std::wstring path;unsigned first,impact,end;double before,kill,after;};
struct Device {
    ComPtr<ID3D11Device> d;ComPtr<ID3D11DeviceContext> ctx;
    ComPtr<ID3D11Texture2D> output;ComPtr<ID3D11RenderTargetView> target;
    esalt::edit::Compositor compositor;
    Device(){
        ComPtr<IDXGIFactory6> factory;check(CreateDXGIFactory1(IID_PPV_ARGS(&factory)),"DXGI");
        ComPtr<IDXGIAdapter1> gpu;
        for(UINT i=0;;++i){ComPtr<IDXGIAdapter1> a;
            auto hr=factory->EnumAdapterByGpuPreference(i,DXGI_GPU_PREFERENCE_HIGH_PERFORMANCE,IID_PPV_ARGS(&a));
            if(hr==DXGI_ERROR_NOT_FOUND)break;check(hr,"adapter");
            DXGI_ADAPTER_DESC1 desc{};check(a->GetDesc1(&desc),"adapter desc");
            if(desc.VendorId==0x10de&&!(desc.Flags&DXGI_ADAPTER_FLAG_SOFTWARE)){gpu=a;break;}}
        if(!gpu)throw Failure{DXGI_ERROR_NOT_FOUND,"NVIDIA GPU"};
        check(D3D11CreateDevice(gpu.Get(),D3D_DRIVER_TYPE_UNKNOWN,nullptr,D3D11_CREATE_DEVICE_BGRA_SUPPORT,nullptr,0,D3D11_SDK_VERSION,&d,nullptr,&ctx),"D3D11");
        D3D11_TEXTURE2D_DESC desc{};desc.Width=width;desc.Height=height;desc.MipLevels=1;desc.ArraySize=1;desc.Format=DXGI_FORMAT_B8G8R8A8_UNORM;desc.SampleDesc.Count=1;desc.BindFlags=D3D11_BIND_RENDER_TARGET;
        check(d->CreateTexture2D(&desc,nullptr,&output),"output texture");
        check(d->CreateRenderTargetView(output.Get(),nullptr,&target),"output view");
        check(compositor.initialize(d.Get()),"HLSL compositor");
    }
};
struct Png {
    ComPtr<ID3D11Texture2D> texture;
    ComPtr<ID3D11ShaderResourceView> view;
    unsigned w{},h{};
    std::vector<uint8_t> pixels;
    Png(Device& gpu,const wchar_t* path){
        ComPtr<IWICImagingFactory> factory;
        check(CoCreateInstance(CLSID_WICImagingFactory,nullptr,CLSCTX_INPROC_SERVER,IID_PPV_ARGS(&factory)),"WIC factory");
        ComPtr<IWICBitmapDecoder> decoder;
        check(factory->CreateDecoderFromFilename(path,nullptr,GENERIC_READ,WICDecodeMetadataCacheOnLoad,&decoder),"open drop PNG");
        GUID format{};check(decoder->GetContainerFormat(&format),"PNG container");
        if(format!=GUID_ContainerFormatPng)throw Failure{E_INVALIDARG,"drop reference must be PNG"};
        ComPtr<IWICBitmapFrameDecode> frame;check(decoder->GetFrame(0,&frame),"PNG frame");
        check(frame->GetSize(&w,&h),"PNG dimensions");
        if(!w||!h||w>3840||h>2160||uint64_t(w)*9!=uint64_t(h)*16)
            throw Failure{E_INVALIDARG,"drop PNG must be 16:9"};
        ComPtr<IWICFormatConverter> convert;
        check(factory->CreateFormatConverter(&convert),"PNG converter");
        check(convert->Initialize(frame.Get(),GUID_WICPixelFormat32bppBGRA,WICBitmapDitherTypeNone,nullptr,0,WICBitmapPaletteTypeCustom),"PNG BGRA");
        pixels.resize(size_t(w)*h*4);
        check(convert->CopyPixels(nullptr,w*4,UINT(pixels.size()),pixels.data()),"read PNG");
        D3D11_TEXTURE2D_DESC desc{};desc.Width=w;desc.Height=h;desc.MipLevels=1;desc.ArraySize=1;desc.Format=DXGI_FORMAT_B8G8R8A8_UNORM;desc.SampleDesc.Count=1;desc.BindFlags=D3D11_BIND_SHADER_RESOURCE;
        D3D11_SUBRESOURCE_DATA data{pixels.data(),w*4,0};
        check(gpu.d->CreateTexture2D(&desc,&data,&texture),"drop texture");
        check(gpu.d->CreateShaderResourceView(texture.Get(),nullptr,&view),"drop texture view");
    }
};
struct Drop {
    unsigned shot,frames;
    Png full,hidden;
    Drop(Device& gpu,unsigned index,unsigned length,const wchar_t* a,const wchar_t* b):shot(index),frames(length),full(gpu,a),hidden(gpu,b){
        if(full.w!=hidden.w||full.h!=hidden.h)throw Failure{E_INVALIDARG,"PNG size mismatch"};
        uint64_t changed=0,top=0,total=uint64_t(full.w)*full.h;
        for(unsigned y=0;y<full.h;++y)for(unsigned x=0;x<full.w;++x){
            auto i=(size_t(y)*full.w+x)*4;
            int d=std::max({std::abs(int(full.pixels[i])-int(hidden.pixels[i])),std::abs(int(full.pixels[i+1])-int(hidden.pixels[i+1])),std::abs(int(full.pixels[i+2])-int(hidden.pixels[i+2]))});
            if(d>22){++changed;if(y<full.h/4)++top;}
        }
        if(changed<total/1000||changed>total*40/100||top>total*4/100)
            throw Failure{E_INVALIDARG,"drop mask empty or world moved; recapture same paused tick"};
        std::fprintf(stderr,"Viewmodel Drop changed pixels %.2f%%, top %.2f%%\n",100.0*changed/total,100.0*top/total);
    }
};
struct Reader {
    ComPtr<IMFSourceReader> reader;ComPtr<ID3D11Texture2D> texture;ComPtr<ID3D11ShaderResourceView> view;
    ComPtr<IMFSample> next;
    LONGLONG nextTime{},currentTime{};bool ended{},loaded{};unsigned w{},h{};LONG stride{};
    std::vector<uint8_t> pixels;
    Reader(Device& gpu,const Shot& shot){
        ComPtr<IMFAttributes> attrs;check(MFCreateAttributes(&attrs,2),"reader attrs");
        check(attrs->SetUINT32(MF_SOURCE_READER_ENABLE_VIDEO_PROCESSING,TRUE),"video conversion");
        check(MFCreateSourceReaderFromURL(shot.path.c_str(),attrs.Get(),&reader),"open cached video");
        check(reader->SetStreamSelection(MF_SOURCE_READER_ALL_STREAMS,FALSE),"deselect streams");
        check(reader->SetStreamSelection(MF_SOURCE_READER_FIRST_VIDEO_STREAM,TRUE),"select video");
        ComPtr<IMFMediaType> type;check(MFCreateMediaType(&type),"media type");
        check(type->SetGUID(MF_MT_MAJOR_TYPE,MFMediaType_Video),"video type");
        check(type->SetGUID(MF_MT_SUBTYPE,MFVideoFormat_RGB32),"RGB32");
        check(reader->SetCurrentMediaType(MF_SOURCE_READER_FIRST_VIDEO_STREAM,nullptr,type.Get()),"decode H264");
        type.Reset();check(reader->GetCurrentMediaType(MF_SOURCE_READER_FIRST_VIDEO_STREAM,&type),"video dimensions");
        check(MFGetAttributeSize(type.Get(),MF_MT_FRAME_SIZE,&w,&h),"frame size");
        if(!w||!h||w>3840||h>2160||uint64_t(w)*9!=uint64_t(h)*16)throw Failure{E_INVALIDARG,"only 16:9 cache supported"};
        UINT32 value{};if(SUCCEEDED(type->GetUINT32(MF_MT_DEFAULT_STRIDE,&value)))stride=static_cast<LONG>(value);
        else check(MFGetStrideForBitmapInfoHeader(MFVideoFormat_RGB32.Data1,w,&stride),"stride");
        D3D11_TEXTURE2D_DESC desc{};desc.Width=w;desc.Height=h;desc.MipLevels=1;desc.ArraySize=1;desc.Format=DXGI_FORMAT_B8G8R8A8_UNORM;desc.SampleDesc.Count=1;desc.BindFlags=D3D11_BIND_SHADER_RESOURCE;
        check(gpu.d->CreateTexture2D(&desc,nullptr,&texture),"source texture");
        check(gpu.d->CreateShaderResourceView(texture.Get(),nullptr,&view),"source view");
        pixels.resize(size_t(w)*h*4);
        // Sequential decode from zero is intentional: no inaccurate keyframe seeks.
        read();
    }
    void read(){
        next.Reset();
        while(!ended&&!next){
            DWORD flags{};check(reader->ReadSample(MF_SOURCE_READER_FIRST_VIDEO_STREAM,0,nullptr,&flags,&nextTime,&next),"read video");
            if(flags&MF_SOURCE_READERF_ERROR)throw Failure{E_FAIL,"video stream error"};
            if(flags&(MF_SOURCE_READERF_CURRENTMEDIATYPECHANGED|MF_SOURCE_READERF_NATIVEMEDIATYPECHANGED))throw Failure{E_FAIL,"video format changed"};
            if(flags&MF_SOURCE_READERF_ENDOFSTREAM)ended=true;
        }
    }
    void upload(Device& gpu){
        ComPtr<IMFMediaBuffer> buffer;check(next->ConvertToContiguousBuffer(&buffer),"video buffer");
        ComPtr<IMF2DBuffer> two;
        if(SUCCEEDED(buffer.As(&two))){
            BYTE* row{};LONG pitch{};check(two->Lock2D(&row,&pitch),"lock 2D");
            if(std::abs(int64_t(pitch))<int64_t(w)*4){two->Unlock2D();throw Failure{E_FAIL,"bad 2D stride"};}
            for(unsigned y=0;y<h;++y)std::memcpy(pixels.data()+size_t(y)*w*4,row+int64_t(y)*pitch,size_t(w)*4);
            check(two->Unlock2D(),"unlock 2D");
        }else{
            BYTE* data{};DWORD len{};check(buffer->Lock(&data,nullptr,&len),"lock video");
            auto pitch=std::abs(int64_t(stride));
            if(pitch<int64_t(w)*4||uint64_t(pitch)*h>len){buffer->Unlock();throw Failure{E_FAIL,"bad RGB stride"};}
            BYTE* row=stride<0?data+size_t(h-1)*pitch:data;
            for(unsigned y=0;y<h;++y)std::memcpy(pixels.data()+size_t(y)*w*4,row+int64_t(y)*stride,size_t(w)*4);
            check(buffer->Unlock(),"unlock video");
        }
        gpu.ctx->UpdateSubresource(texture.Get(),0,nullptr,pixels.data(),w*4,0);
        loaded=true;currentTime=nextTime;
    }
    void frame(Device& gpu,double sec){
        auto wanted=LONGLONG(sec*10000000+.5);
        while(next&&(!loaded||nextTime<=wanted)){upload(gpu);read();}
        if(!loaded||wanted-currentTime>1000000)throw Failure{E_FAIL,"source frame missing or stale"};
    }
};
int32_t packet(const uint8_t* b,uint32_t n,uint64_t frame,uint32_t key,void* ring){return esalt_replay_push(ring,b,n,frame,key)==S_OK?0:-1;}
double source(const Shot& s,unsigned frame){
    if(frame<=s.impact)return s.before+(s.kill-s.before)*double(frame-s.first)/double(s.impact-s.first);
    return s.kill+(s.after-s.kill)*double(frame-s.impact)/double(s.end-s.impact);
}
unsigned integer(const wchar_t* s,unsigned max){wchar_t* end{};auto v=std::wcstoul(s,&end,10);if(!*s||*s==L'-'||*end||v>max)throw Failure{E_INVALIDARG,"integer"};return unsigned(v);}
double number(const wchar_t* s){wchar_t* end{};auto v=std::wcstod(s,&end);if(!*s||*end||!std::isfinite(v)||v<0||v>180)throw Failure{E_INVALIDARG,"source time"};return v;}
int run(int argc,wchar_t** argv){
    if(argc<12)throw Failure{E_INVALIDARG,"render arguments"};
    int firstArg=5;bool hasDrop=std::wcscmp(argv[5],L"--drop")==0;
    unsigned dropShot=0,dropFrames=0;
    if(hasDrop){if(argc<17)throw Failure{E_INVALIDARG,"drop arguments"};dropShot=integer(argv[6],11);dropFrames=integer(argv[7],45);firstArg=10;}
    if((argc-firstArg)%7!=0)throw Failure{E_INVALIDARG,"render arguments"};
    unsigned frames=integer(argv[3],1800),preset=integer(argv[4],5);
    if(frames<900)throw Failure{E_INVALIDARG,"duration"};
    std::vector<Shot> shots;unsigned expected=0;
    for(int i=firstArg;i<argc;i+=7){
        Shot s{argv[i],integer(argv[i+1],frames),integer(argv[i+2],frames),integer(argv[i+3],frames),number(argv[i+4]),number(argv[i+5]),number(argv[i+6])};
        if(s.first!=expected||s.first>=s.impact||s.impact>=s.end||s.before>=s.kill||s.kill>=s.after)throw Failure{E_INVALIDARG,"shot continuity"};
        expected=s.end;shots.push_back(s);
    }
    if(expected!=frames||shots.size()<3||shots.size()>12)throw Failure{E_INVALIDARG,"incomplete timeline"};
    auto audioFrames=uint64_t(frames)*48000/fps;
    std::vector<int16_t> pcm(size_t(audioFrames)*2);
    FILE* file{};if(_wfopen_s(&file,argv[2],L"rb")||!file)throw Failure{E_FAIL,"open PCM"};
    auto n=std::fread(pcm.data(),sizeof(int16_t),pcm.size(),file);auto extra=std::fgetc(file);std::fclose(file);
    if(n!=pcm.size()||extra!=EOF)throw Failure{E_FAIL,"PCM length"};
    AudioRing audio{int64_t(audioFrames)};audio.push(0,pcm.data(),uint32_t(audioFrames));
    Device gpu;
    std::unique_ptr<Drop> drop;
    if(hasDrop){
        if(dropShot>=shots.size()-1||dropFrames<15||dropFrames+6>shots[dropShot].end-shots[dropShot].impact)
            throw Failure{E_INVALIDARG,"drop timing outside outgoing shot"};
        drop=std::make_unique<Drop>(gpu,dropShot,dropFrames,argv[8],argv[9]);
    }
    Nvenc encoder;check(encoder.start(gpu.d.Get(),gpu.output.Get(),width,height,fps,20),"NVENC init");
    void* raw{};check(esalt_replay_create_adaptive(fps,frames/fps+3,64*MiB,512*MiB,&raw),"render ring");
    std::unique_ptr<void,decltype(&esalt_replay_destroy)> ring(raw,esalt_replay_destroy);
    for(size_t index=0;index<shots.size();++index){
        const auto& s=shots[index];Reader reader(gpu,s);
        if(drop&&index==drop->shot&&(reader.w!=drop->full.w||reader.h!=drop->full.h))throw Failure{E_INVALIDARG,"drop PNG and source dimensions differ"};
        for(unsigned i=s.first;i<s.end;++i){
            if(drop&&index==drop->shot&&i>=s.end-drop->frames){
                if(i==s.end-drop->frames){
                    reader.frame(gpu,source(s,i));
                    double sum=0;uint64_t count=0;
                    for(unsigned y=0;y<reader.h;y+=8)for(unsigned x=0;x<reader.w;x+=8){
                        size_t at=(size_t(y)*reader.w+x)*4;
                        for(unsigned ch=0;ch<3;++ch){sum+=std::abs(int(reader.pixels[at+ch])-int(drop->full.pixels[at+ch]));++count;}
                    }
                    if(!count||sum/count>35)throw Failure{E_INVALIDARG,"drop reference does not match outgoing gameplay"};
                }
                const float t=float(i-(s.end-drop->frames))/float(drop->frames-1);
                auto pose=esalt::edit::transitionPose(t);
                esalt::edit::Parameters p{};p.shiftY=pose.y;p.rotation=pose.rotation;p.opacity=pose.opacity;p.worldOpacity=pose.world;
                p.maskNoise=.025f;p.maskEdge=.095f;
                check(gpu.compositor.render(gpu.ctx.Get(),drop->full.view.Get(),drop->hidden.view.Get(),gpu.target.Get(),width,height,p),"Viewmodel Drop");
                check(encoder.encode(i,packet,raw),"NVENC drop frame");
                if(i%30==0)std::cout<<"PROGRESS "<<i<<" "<<frames<<std::endl;
                continue;
            }
            reader.frame(gpu,source(s,i));
            esalt::edit::Parameters p{};p.maskNoise=-1;
            double distance=double(int(i)-int(s.impact))/fps;
            float hit=float(std::exp(-std::abs(distance)*16));
            if(preset!=0){
                const float intensity=preset==2||preset==4?1.f:.35f;
                p.zoom=1.015f+hit*.06f*intensity;
                p.flash=hit*.12f*intensity;
                p.shiftX=float(std::sin(distance*70))*hit*.004f*intensity;
                p.rotation=float(std::sin(distance*45))*hit*.007f*intensity;
            }
            check(gpu.compositor.render(gpu.ctx.Get(),reader.view.Get(),reader.view.Get(),gpu.target.Get(),width,height,p),"GPU effect");
            check(encoder.encode(i,packet,raw),"NVENC frame");
            if(i%30==0)std::cout<<"PROGRESS "<<i<<" "<<frames<<std::endl;
        }
    }
    EsaltReplayStats stats{};check(esalt_replay_stats(raw,&stats),"render stats");
    if(stats.first_frame!=0||stats.frames!=frames||stats.discarded_frames)throw Failure{E_FAIL,"incomplete render ring"};
    check(esalt_write_mp4(argv[1],raw,width,height,fps,&audio,nullptr),"MP4/AAC");
    std::cout<<"SAVED"<<std::endl;return 0;
}
}
int wmain(int argc,wchar_t** argv){
    try{Platform platform;return run(argc,argv);}
    catch(const Failure& e){std::fprintf(stderr,"%s: 0x%08x\n",e.stage,unsigned(e.hr));return 2;}
    catch(const std::exception& e){std::fprintf(stderr,"render: %s\n",e.what());return 2;}
    catch(...){return 2;}
}
