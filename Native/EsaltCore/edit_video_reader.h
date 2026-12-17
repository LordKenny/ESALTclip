#pragma once
#include <windows.h>
#include <mfapi.h>
#include <mfidl.h>
#include <mfreadwrite.h>
#include <wrl/client.h>
#include <cstdint>
#include <cstdio>
#include <cstring>
#include <cstdlib>
#include <vector>

namespace esalt::video {
using Microsoft::WRL::ComPtr;
struct Failure {HRESULT hr;const char* stage;};
inline void check(HRESULT hr,const char* stage){if(FAILED(hr))throw Failure{hr,stage};}
struct Platform {
    bool com{},mf{};
    Platform(){check(CoInitializeEx(nullptr,COINIT_MULTITHREADED),"COM");com=true;
        auto hr=MFStartup(MF_VERSION);if(FAILED(hr)){CoUninitialize();com=false;check(hr,"MF");}mf=true;}
    ~Platform(){if(mf)MFShutdown();if(com)CoUninitialize();}
};

struct Layout {
    unsigned width{},height{},x{},y{},rows{};
    LONG stride{};
};

inline Layout rgbLayout(IMFMediaType* type,unsigned nativeWidth,unsigned nativeHeight){
    GUID major{},sub{};
    check(type->GetGUID(MF_MT_MAJOR_TYPE,&major),"video major type");
    check(type->GetGUID(MF_MT_SUBTYPE,&sub),"video subtype");
    if(major!=MFMediaType_Video||sub!=MFVideoFormat_RGB32)
        throw Failure{E_INVALIDARG,"decoder output is not RGB32"};
    unsigned w{},h{};
    check(MFGetAttributeSize(type,MF_MT_FRAME_SIZE,&w,&h),"frame size");
    if(!w||!h||w>3840||h>2160)throw Failure{E_INVALIDARG,"invalid decoded frame size"};
    Layout layout{w,h,0,0,h};
    UINT32 value{};
    if(SUCCEEDED(type->GetUINT32(MF_MT_DEFAULT_STRIDE,&value)))layout.stride=static_cast<LONG>(value);
    else check(MFGetStrideForBitmapInfoHeader(MFVideoFormat_RGB32.Data1,w,&layout.stride),"stride");
    if(std::abs(int64_t(layout.stride))<int64_t(w)*4)throw Failure{E_INVALIDARG,"invalid RGB32 pitch"};

    // H.264 decoders can report an aligned surface rather than its visible area.
    MFVideoArea area{};
    UINT32 bytes{};
    auto readArea=[&](REFGUID key){
        return SUCCEEDED(type->GetBlob(key,reinterpret_cast<UINT8*>(&area),sizeof area,&bytes))&&bytes==sizeof area;
    };
    if(readArea(MF_MT_MINIMUM_DISPLAY_APERTURE)||readArea(MF_MT_GEOMETRIC_APERTURE)){
        if(area.OffsetX.fract||area.OffsetY.fract||area.OffsetX.value<0||area.OffsetY.value<0||
           area.Area.cx<=0||area.Area.cy<=0||int64_t(area.OffsetX.value)+area.Area.cx>w||
           int64_t(area.OffsetY.value)+area.Area.cy>h)throw Failure{E_INVALIDARG,"invalid video aperture"};
        layout.x=unsigned(area.OffsetX.value);layout.y=unsigned(area.OffsetY.value);
        layout.width=unsigned(area.Area.cx);layout.height=unsigned(area.Area.cy);
    }else if(w==1920&&h==1088&&nativeWidth==1920&&nativeHeight==1080){
        layout.height=1080;
    }
    if(layout.width*9!=layout.height*16)throw Failure{E_INVALIDARG,"only 16:9 cache supported"};
    return layout;
}

struct Decoder {
    ComPtr<IMFSourceReader> reader;
    ComPtr<IMFSample> next;
    LONGLONG nextTime{};
    bool ended{};
    unsigned w{},h{},nativeWidth{},nativeHeight{};
    Layout layout{};
    std::vector<uint8_t> pixels;
    explicit Decoder(const wchar_t* path){
        ComPtr<IMFAttributes> attrs;check(MFCreateAttributes(&attrs,2),"reader attrs");
        check(attrs->SetUINT32(MF_SOURCE_READER_ENABLE_VIDEO_PROCESSING,TRUE),"video conversion");
        check(MFCreateSourceReaderFromURL(path,attrs.Get(),&reader),"open cached video");
        check(reader->SetStreamSelection(MF_SOURCE_READER_ALL_STREAMS,FALSE),"deselect streams");
        check(reader->SetStreamSelection(MF_SOURCE_READER_FIRST_VIDEO_STREAM,TRUE),"select video");
        ComPtr<IMFMediaType> type;check(MFCreateMediaType(&type),"media type");
        check(type->SetGUID(MF_MT_MAJOR_TYPE,MFMediaType_Video),"video type");
        check(type->SetGUID(MF_MT_SUBTYPE,MFVideoFormat_RGB32),"RGB32");
        check(reader->SetCurrentMediaType(MF_SOURCE_READER_FIRST_VIDEO_STREAM,nullptr,type.Get()),"decode H264");
        ComPtr<IMFMediaType> native;
        if(SUCCEEDED(reader->GetNativeMediaType(MF_SOURCE_READER_FIRST_VIDEO_STREAM,0,&native)))
            MFGetAttributeSize(native.Get(),MF_MT_FRAME_SIZE,&nativeWidth,&nativeHeight);
        refresh(0);
        pixels.resize(size_t(w)*h*4);
        read();
    }
    void refresh(DWORD flags){
        ComPtr<IMFMediaType> type;
        check(reader->GetCurrentMediaType(MF_SOURCE_READER_FIRST_VIDEO_STREAM,&type),"query decoded video format");
        auto fresh=rgbLayout(type.Get(),nativeWidth,nativeHeight);
        std::fprintf(stderr,"Edit decode: flags=0x%lx RGB32 %ux%u offset=%u,%u rows=%u stride=%ld\n",
                     flags,fresh.width,fresh.height,fresh.x,fresh.y,fresh.rows,fresh.stride);
        if(w&&(fresh.width!=w||fresh.height!=h))throw Failure{E_INVALIDARG,"visible resolution changed inside cached clip"};
        layout=fresh;w=fresh.width;h=fresh.height;
    }
    void handleFlags(DWORD flags){
        if(flags&MF_SOURCE_READERF_ERROR)throw Failure{E_FAIL,"video stream error"};
        if(flags&(MF_SOURCE_READERF_CURRENTMEDIATYPECHANGED|MF_SOURCE_READERF_NATIVEMEDIATYPECHANGED))
            refresh(flags);
        if(flags&MF_SOURCE_READERF_ENDOFSTREAM)ended=true;
    }
    void read(){
        next.Reset();
        for(unsigned empty=0;!ended&&!next;++empty){
            if(empty>=128)throw Failure{E_FAIL,"decoder produced no video samples"};
            DWORD flags{};
            check(reader->ReadSample(MF_SOURCE_READER_FIRST_VIDEO_STREAM,0,nullptr,&flags,&nextTime,&next),"read video");
            // A notification can accompany a valid sample. Keep its timestamp and buffer.
            handleFlags(flags);
        }
    }
    bool copyRows(BYTE* row,LONG pitch,BYTE* base,DWORD length){
        if(!row||!base||std::abs(int64_t(pitch))<int64_t(layout.x+w)*4)return false;
        int64_t start=(row-base)+int64_t(layout.y)*pitch+int64_t(layout.x)*4;
        int64_t last=start+int64_t(h-1)*pitch;
        if(start<0||last<0||start+int64_t(w)*4>length||last+int64_t(w)*4>length)return false;
        for(unsigned y=0;y<h;++y)
            std::memcpy(pixels.data()+size_t(y)*w*4,base+(start+int64_t(y)*pitch),size_t(w)*4);
        return true;
    }
    void decode(){
        ComPtr<IMFMediaBuffer> buffer;check(next->ConvertToContiguousBuffer(&buffer),"video buffer");
        ComPtr<IMF2DBuffer2> two;
        BYTE* data{};DWORD len{};bool ok{};
        if(SUCCEEDED(buffer.As(&two))){
            BYTE* row{};LONG pitch{};
            check(two->Lock2DSize(MF2DBuffer_LockFlags_Read,&row,&pitch,&data,&len),"lock video 2D");
            ok=copyRows(row,pitch,data,len);
            check(two->Unlock2D(),"unlock 2D");
        }else{
            check(buffer->Lock(&data,nullptr,&len),"lock video");
            auto offset=layout.stride<0?int64_t(layout.rows-1)*-int64_t(layout.stride):0;
            if(data&&offset<len)ok=copyRows(data+offset,layout.stride,data,len);
            check(buffer->Unlock(),"unlock video");
        }
        if(!ok)throw Failure{E_FAIL,"RGB32 buffer shorter than decoded layout"};
    }
};
}
