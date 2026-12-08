#include "mp4_writer.h"
#include "audio_timeline.h"
#include <mfapi.h>
#include <mfidl.h>
#include <mfreadwrite.h>
#include <wrl/client.h>
#include <array>
#include <cstring>
#include <string>
using Microsoft::WRL::ComPtr;
namespace {
#define TRY_HR(expr) do {const HRESULT hr_=(expr);if(FAILED(hr_))return hr_;}while(0)
struct MfScope {bool started{};~MfScope(){if(started)MFShutdown();}};
HRESULT sample(IMFSinkWriter* writer,DWORD stream,const uint8_t* a,DWORD n,const uint8_t* b,DWORD m,
    LONGLONG time,LONGLONG duration,bool key) {
    ComPtr<IMFMediaBuffer> buffer;ComPtr<IMFSample> s;
    TRY_HR(MFCreateMemoryBuffer(n+m,&buffer));
    BYTE* p{};TRY_HR(buffer->Lock(&p,nullptr,nullptr));
    std::memcpy(p,a,n);if(m)std::memcpy(p+n,b,m);
    TRY_HR(buffer->Unlock());TRY_HR(buffer->SetCurrentLength(n+m));
    TRY_HR(MFCreateSample(&s));TRY_HR(s->AddBuffer(buffer.Get()));
    TRY_HR(s->SetSampleTime(time));TRY_HR(s->SetSampleDuration(duration));
    if(key)TRY_HR(s->SetUINT32(MFSampleExtension_CleanPoint,TRUE));
    return writer->WriteSample(stream,s.Get());
}
HRESULT audioType(IMFMediaType** out,bool aac) {
    ComPtr<IMFMediaType> t;TRY_HR(MFCreateMediaType(&t));
    TRY_HR(t->SetGUID(MF_MT_MAJOR_TYPE,MFMediaType_Audio));TRY_HR(t->SetGUID(MF_MT_SUBTYPE,aac?MFAudioFormat_AAC:MFAudioFormat_PCM));
    TRY_HR(t->SetUINT32(MF_MT_AUDIO_NUM_CHANNELS,2));TRY_HR(t->SetUINT32(MF_MT_AUDIO_SAMPLES_PER_SECOND,48000));
    TRY_HR(t->SetUINT32(MF_MT_AUDIO_BITS_PER_SAMPLE,16));
    TRY_HR(t->SetUINT32(MF_MT_AUDIO_AVG_BYTES_PER_SECOND,aac?16000:192000));
    if(aac){TRY_HR(t->SetUINT32(MF_MT_AAC_PAYLOAD_TYPE,0));TRY_HR(t->SetUINT32(MF_MT_AAC_AUDIO_PROFILE_LEVEL_INDICATION,0x29));}
    else {TRY_HR(t->SetUINT32(MF_MT_AUDIO_BLOCK_ALIGNMENT,4));TRY_HR(t->SetUINT32(MF_MT_ALL_SAMPLES_INDEPENDENT,TRUE));}
    *out=t.Detach();return S_OK;
}
struct Export {
    IMFSinkWriter* writer{};DWORD video{},audio{};
    uint64_t first{},audioPos{},audioOffset{};uint32_t fps{};
    const AudioRing* system{};const AudioRing* mic{};
    HRESULT hr{S_OK};
    HRESULT audioUntil(uint64_t end) {
        if(!system&&!mic)return S_OK;
        std::array<int16_t,2048> pcm{};
        while(audioPos<end) {
            auto n=uint32_t(std::min<uint64_t>(1024,end-audioPos));
            for(uint32_t i=0;i<n;++i)for(int c=0;c<2;++c) {
                auto pos=int64_t(audioOffset+first*48000/fps+audioPos+i);
                pcm[i*2+c]=mixStereoSample(system?system->get(pos,c):mic->get(pos,c),mic&&system?mic->get(pos,c):0,system&&mic);
            }
            auto time=LONGLONG(audioPos*10000000/48000);
            auto duration=LONGLONG((audioPos+n)*10000000/48000)-time;
            TRY_HR(sample(writer,audio,reinterpret_cast<const uint8_t*>(pcm.data()),n*4,nullptr,0,time,duration,true));
            audioPos+=n;
        }
        return S_OK;
    }
    static int32_t packet(const uint8_t* a,uint32_t n,const uint8_t* b,uint32_t m,uint64_t frame,uint32_t idr,void* user) {
        auto& e=*static_cast<Export*>(user);
        auto rel=frame-e.first;
        auto time=LONGLONG(rel*10000000/e.fps);
        auto duration=LONGLONG((rel+1)*10000000/e.fps)-time;
        e.hr=sample(e.writer,e.video,a,n,b,m,time,duration,idr!=0);
        if(SUCCEEDED(e.hr))e.hr=e.audioUntil((rel+1)*48000/e.fps);
        return FAILED(e.hr)?-1:0;
    }
};
HRESULT exportFile(const wchar_t* path,void* ring,uint32_t width,uint32_t height,uint32_t fps,
    const AudioRing* system,const AudioRing* mic,uint64_t audioOffset) {
    EsaltReplayStats stats{};TRY_HR(esalt_replay_stats(ring,&stats));if(!stats.frames)return E_INVALIDARG;
    ComPtr<IMFSinkWriter> writer;ComPtr<IMFMediaType> video;
    TRY_HR(MFCreateSinkWriterFromURL(path,nullptr,nullptr,&writer));
    TRY_HR(MFCreateMediaType(&video));TRY_HR(video->SetGUID(MF_MT_MAJOR_TYPE,MFMediaType_Video));
    TRY_HR(video->SetGUID(MF_MT_SUBTYPE,MFVideoFormat_H264));
    TRY_HR(MFSetAttributeSize(video.Get(),MF_MT_FRAME_SIZE,width,height));
    TRY_HR(MFSetAttributeRatio(video.Get(),MF_MT_FRAME_RATE,fps,1));
    TRY_HR(MFSetAttributeRatio(video.Get(),MF_MT_PIXEL_ASPECT_RATIO,1,1));
    TRY_HR(video->SetUINT32(MF_MT_INTERLACE_MODE,MFVideoInterlace_Progressive));
    TRY_HR(video->SetUINT32(MF_MT_AVG_BITRATE,8000000));
    // Same compressed input and output type: H264 pass-through, no encoder transform.
    Export e{};e.writer=writer.Get();e.first=stats.first_frame;e.fps=fps;e.system=system;e.mic=mic;e.audioOffset=audioOffset;
    TRY_HR(writer->AddStream(video.Get(),&e.video));TRY_HR(writer->SetInputMediaType(e.video,video.Get(),nullptr));
    if(system||mic) {
        ComPtr<IMFMediaType> out,in;TRY_HR(audioType(&out,true));TRY_HR(audioType(&in,false));
        TRY_HR(writer->AddStream(out.Get(),&e.audio));TRY_HR(writer->SetInputMediaType(e.audio,in.Get(),nullptr));
    }
    TRY_HR(writer->BeginWriting());
    auto hr=esalt_replay_packets(ring,Export::packet,&e);
    if(FAILED(e.hr))return e.hr;
    if(hr!=S_OK)return E_FAIL;
    return writer->Finalize();
}
}
HRESULT esalt_write_mp4(const wchar_t* path,void* ring,uint32_t width,uint32_t height,uint32_t fps,
    const AudioRing* system,const AudioRing* mic,uint64_t audioOffset) {
    if(!path||!ring||!width||!height||!fps)return E_INVALIDARG;
    MfScope scope;TRY_HR(MFStartup(MF_VERSION));scope.started=true;
    std::wstring temp=std::wstring(path)+L".partial.mp4";
    if(GetFileAttributesW(path)!=INVALID_FILE_ATTRIBUTES || GetFileAttributesW(temp.c_str())!=INVALID_FILE_ATTRIBUTES)
        return HRESULT_FROM_WIN32(ERROR_FILE_EXISTS);
    auto hr=exportFile(temp.c_str(),ring,width,height,fps,system,mic,audioOffset);
    if(SUCCEEDED(hr)&&!MoveFileExW(temp.c_str(),path,MOVEFILE_WRITE_THROUGH))hr=HRESULT_FROM_WIN32(GetLastError());
    if(FAILED(hr))DeleteFileW(temp.c_str());
    return hr;
}
