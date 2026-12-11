#include "core.h"
#include "recovery_policy.h"
#include "audio_capture.h"
#include "mp4_writer.h"
#include <algorithm>
#include <atomic>
#include <chrono>
#include <cstdio>
#include <cwchar>
#include <future>
#include <iostream>
#include <memory>
#include <mutex>
#include <string>
#include <thread>
#include <vector>
#include <array>
#include <sstream>
namespace {
constexpr uint32_t MiB=1024u*1024u;
using RingPtr=std::unique_ptr<void,decltype(&esalt_replay_destroy)>;
struct Config {uint32_t seconds,qp,systemVolume,micVolume;std::wstring system,mic;bool multi{},gameAudio{};std::array<uint32_t,3> initialPids{};uint32_t fps=60,initialMiB=128,limitMiB=128;};
struct State {
    std::atomic<bool> stop{},failed{},recovering{};
    std::mutex videoMutex;
    RingPtr ring{nullptr,esalt_replay_destroy};
    std::unique_ptr<AudioWorker> system,mic;
    std::array<std::unique_ptr<ProcessTrack>,3> tracks;
    uint32_t width{},height{};
    uint64_t audioOffset{};
    // Only the capture thread updates these lifetime counters.
    uint64_t encoded{},encodeUs{},lateFrames{},rejected{},recoveries{},updates{};
    uint64_t maxEncodeUs{};
};
struct Com {HRESULT hr=CoInitializeEx(nullptr,COINIT_MULTITHREADED);~Com(){if(SUCCEEDED(hr))CoUninitialize();}};
void error(const char* stage,HRESULT hr){std::fprintf(stderr,"%s: 0x%08x\n",stage,unsigned(hr));std::fflush(stderr);}
struct Startup {
    std::promise<HRESULT> promise;
    bool sent{};
    void send(HRESULT hr){if(!sent){sent=true;promise.set_value(hr);}}
};
static int32_t push(const uint8_t* p,uint32_t n,uint64_t f,uint32_t idr,void* user){
    auto& s=*static_cast<State*>(user);
    std::lock_guard<std::mutex> lock(s.videoMutex);
    auto hr=esalt_replay_push(s.ring.get(),p,n,f,idr);
    if(hr==S_FALSE)++s.rejected;
    return FAILED(hr)?-1:0;
}
using SessionPtr=std::unique_ptr<void,decltype(&esalt_destroy)>;
HRESULT openVideo(SessionPtr& session,EsaltStats& st,const Config& cfg) {
    void* raw{};
    auto hr=esalt_create(0,0,&raw);
    if(FAILED(hr))return hr;
    SessionPtr next(raw,esalt_destroy);
    st={};
    for(int i=0;i<20&&!st.updated;++i){
        hr=esalt_poll(raw,100,&st);
        if(FAILED(hr))return hr;
    }
    if(!st.updated)return DXGI_ERROR_NOT_CURRENTLY_AVAILABLE;
    if(FAILED(hr=esalt_nvenc_start(raw,cfg.fps,cfg.qp)))return hr;
    session=std::move(next);
    return S_OK;
}
HRESULT openWithRetry(State& s,SessionPtr& session,EsaltStats& st,const Config& cfg){
    auto until=std::chrono::steady_clock::now()+std::chrono::seconds(20);
    HRESULT hr=E_ABORT;
    while(!s.stop){
        hr=openVideo(session,st,cfg);
        if(SUCCEEDED(hr))return hr;
        if(!recoverableCapture(hr)||std::chrono::steady_clock::now()>=until)return hr;
        for(int i=0;i<5&&!s.stop;++i)std::this_thread::sleep_for(std::chrono::milliseconds(100));
    }
    return E_ABORT;
}
HRESULT resetRing(State& s,const Config& cfg,const EsaltStats& st,uint64_t audioEpoch){
    // Free old compressed data before allocating a fresh, compatible GOP history.
    std::lock_guard<std::mutex> lock(s.videoMutex);
    s.ring.reset();
    void* r{};
    auto hr=esalt_replay_create_adaptive(cfg.fps,cfg.seconds,cfg.initialMiB*MiB,cfg.limitMiB*MiB,&r);
    if(FAILED(hr))return hr;
    s.ring.reset(r);s.width=st.width;s.height=st.height;
    s.audioOffset=(esalt_qpc100ns()-audioEpoch)*48000/10000000;
    return S_OK;
}
HRESULT capture(State& s,const Config& cfg,Startup& startup){
    Com com;if(FAILED(com.hr))return com.hr;
    SessionPtr session(nullptr,esalt_destroy);
    EsaltStats st{};
    auto hr=openWithRetry(s,session,st,cfg);
    if(FAILED(hr))return s.stop?S_OK:hr;
    const auto audioEpoch=esalt_qpc100ns();
    if(cfg.multi&&cfg.gameAudio){
        for(size_t k=0;k<s.tracks.size();++k){
            auto& t=s.tracks[k];t=std::make_unique<ProcessTrack>(48000ll*(cfg.seconds+5));
            t->target(cfg.initialPids[k]);
            if(FAILED(hr=t->start(audioEpoch,cfg.systemVolume)))return hr;
        }
    }
    if(!cfg.multi&&cfg.system!=L"-"){s.system=std::make_unique<AudioWorker>(48000ll*(cfg.seconds+5));
        if(FAILED(hr=s.system->start(true,audioEpoch,cfg.system,cfg.systemVolume)))return hr;}
    if(cfg.mic!=L"-"){s.mic=std::make_unique<AudioWorker>(48000ll*(cfg.seconds+5));
        if(FAILED(hr=s.mic->start(false,audioEpoch,cfg.mic,cfg.micVolume)))return hr;}
    // Allow existing audio sources to activate before the first video frame.
    // Silence is legitimate, so wait only a bounded time and never require nonzero samples.
    auto warmUntil=std::chrono::steady_clock::now()+std::chrono::milliseconds(3500);
    while(!s.stop&&std::chrono::steady_clock::now()<warmUntil){
        bool ready=(!s.system||s.system->capture.hasAudioPacket())&&(!s.mic||s.mic->capture.hasAudioPacket());
        for(size_t k=0;k<s.tracks.size();++k)
            if(s.tracks[k]&&cfg.initialPids[k])ready=ready&&s.tracks[k]->primed()&&s.tracks[k]->capture.hasAudioPacket();
        if(ready)break;
        std::this_thread::sleep_for(std::chrono::milliseconds(20));
        // Keep DXGI acquisition alive during audio initialization.
        if(FAILED(hr=esalt_poll(session.get(),0,&st)))return hr;
    }
    if(s.stop)return S_OK;
    if(FAILED(hr=resetRing(s,cfg,st,audioEpoch)))return hr;
    auto start=std::chrono::steady_clock::now();
    uint64_t i=0;
    auto nextStats=start+std::chrono::seconds(1);
    uint64_t previousUpdated=st.updated;
    while(!s.stop){
        auto deadline=start+std::chrono::microseconds(i*1000000/cfg.fps);
        std::this_thread::sleep_until(deadline);
        if(s.stop)break;
        if(std::chrono::steady_clock::now()-deadline>std::chrono::microseconds(1000000/cfg.fps))++s.lateFrames;
        if(s.system&&FAILED(hr=s.system->status()))return hr;
        if(s.mic&&FAILED(hr=s.mic->status()))return hr;
        if(std::chrono::steady_clock::now()-deadline>std::chrono::seconds(2))hr=DXGI_ERROR_ACCESS_LOST;
        else hr=esalt_poll(session.get(),0,&st);
        if(FAILED(hr)){
            if(!recoverableCapture(hr))return hr;
            s.recovering=true;
            ++s.recoveries;
            error("RECOVERING capture",hr);
            session.reset();
            // The previous frame size and encoder headers may no longer match.
            // Never mix old and new resolution/encoder epochs in one MP4.
            {std::lock_guard<std::mutex> lock(s.videoMutex);s.ring.reset();}
            hr=openWithRetry(s,session,st,cfg);
            if(FAILED(hr))return s.stop?S_OK:hr;
            if(FAILED(hr=resetRing(s,cfg,st,audioEpoch)))return hr;
            i=0;start=std::chrono::steady_clock::now();
            previousUpdated=st.updated;
            continue;
        }
        if(st.updated>=previousUpdated)s.updates+=st.updated-previousUpdated;
        previousUpdated=st.updated;
        auto encodeStart=std::chrono::steady_clock::now();
        if(FAILED(hr=esalt_nvenc_frame(session.get(),i,push,&s)))return hr;
        auto elapsedUs=uint64_t(std::chrono::duration_cast<std::chrono::microseconds>(
            std::chrono::steady_clock::now()-encodeStart).count());
        ++s.encoded;s.encodeUs+=elapsedUs;
        if(elapsedUs>s.maxEncodeUs)s.maxEncodeUs=elapsedUs;
        auto now=std::chrono::steady_clock::now();
        if(now>=nextStats){
            EsaltReplayStats info{};
            {std::lock_guard<std::mutex> lock(s.videoMutex);esalt_replay_stats(s.ring.get(),&info);}
            // A single, low frequency structured record on stderr. No media or names.
            std::fprintf(stderr,"BENCH2 %llu %llu %llu %llu %llu %llu %llu %llu %u %u %u %u %u %u\n",
                (unsigned long long)s.encoded,(unsigned long long)s.encodeUs,
                (unsigned long long)s.maxEncodeUs,(unsigned long long)s.lateFrames,
                (unsigned long long)s.rejected,(unsigned long long)s.recoveries,
                (unsigned long long)s.updates,(unsigned long long)info.frames,
                info.bytes,info.capacity,st.width,st.height,cfg.fps,cfg.limitMiB);
            std::fflush(stderr);
            s.maxEncodeUs=0;
            nextStats=now+std::chrono::seconds(1);
        }
        if((!startup.sent||s.recovering)&&i>=cfg.fps*2-1){
            EsaltReplayStats stats{};
            {std::lock_guard<std::mutex> lock(s.videoMutex);esalt_replay_stats(s.ring.get(),&stats);}
            if(stats.frames>=cfg.fps){
                startup.send(S_OK);
                if(s.recovering.exchange(false)){std::fprintf(stderr,"RECOVERED capture %ux%u\n",st.width,st.height);std::fflush(stderr);}
            }
        }
        ++i;
    }
    return S_OK;
}
HRESULT save(State& s,const Config& cfg,const std::wstring& path) {
    RingPtr copy(nullptr,esalt_replay_destroy);
    std::unique_ptr<AudioRing> system,mic;
    std::array<std::unique_ptr<AudioRing>,3> tracks;
    uint32_t width{},height{};uint64_t audioOffset{};
    {
        std::lock_guard<std::mutex> lock(s.videoMutex);
        if(s.recovering||!s.ring)return HRESULT_FROM_WIN32(ERROR_RETRY);
        width=s.width;height=s.height;audioOffset=s.audioOffset;
        void* r{};
        auto hr=esalt_replay_snapshot(s.ring.get(),&r);
        if(hr!=S_OK)return FAILED(hr)?hr:E_FAIL;
        copy.reset(r);
    }
    // Audio clocks remain in the continuous epoch even if DXGI recovers.
    // Snapshot audio after releasing the video lock; each audio ring has
    // its own mutex and retains five additional seconds of history.
    if(s.system)system=std::make_unique<AudioRing>(s.system->capture.snapshot());
    if(s.mic)mic=std::make_unique<AudioRing>(s.mic->capture.snapshot());
    if(cfg.multi)for(size_t i=0;i<tracks.size();++i)if(s.tracks[i])tracks[i]=std::make_unique<AudioRing>(s.tracks[i]->capture.snapshot());
    EsaltReplayStats clip{};esalt_replay_stats(copy.get(),&clip);
    auto first=audioOffset+clip.first_frame*48000/cfg.fps;
    auto frames=uint32_t(std::min<uint64_t>(48000,clip.frames*48000/cfg.fps));
    auto report=[&](const char* name,const AudioRing* track){
        if(!track)return;
        std::fprintf(stderr,"AUDIO export %s first=%llu end=%lld peak_first_second=%u\n",name,
            (unsigned long long)first,(long long)track->end(),track->peak(int64_t(first),frames));
    };
    report("system",system.get());report("mic",mic.get());
    for(size_t k=0;k<tracks.size();++k){const char* names[]={"app0","app1","app2"};report(names[k],tracks[k].get());}
    std::fflush(stderr);
    if(!cfg.multi)return esalt_write_mp4(path.c_str(),copy.get(),width,height,cfg.fps,system.get(),mic.get(),audioOffset);
    std::array<const AudioRing*,4> sources={tracks[0].get(),tracks[1].get(),tracks[2].get(),mic.get()};
    EsaltReplayStats stats{};esalt_replay_stats(copy.get(),&stats);
    auto hr=esalt_write_mp4(path.c_str(),copy.get(),width,height,cfg.fps,nullptr,nullptr,audioOffset,sources.data(),4);
    if(FAILED(hr))return hr;
    for(size_t i=0;i<sources.size();++i){
        auto name=path+L".track"+std::to_wstring(i)+L".wav";
        hr=esalt_write_track_wav(name.c_str(),sources[i],audioOffset+stats.first_frame*48000/cfg.fps,stats.frames*48000/cfg.fps);
        if(FAILED(hr))return hr;
    }
    return S_OK;
}
std::wstring widen(const std::string& str){
    int n=MultiByteToWideChar(CP_UTF8,MB_ERR_INVALID_CHARS,str.data(),int(str.size()),nullptr,0);
    if(!n)return {};
    std::wstring result(n,L'\0');if(!MultiByteToWideChar(CP_UTF8,MB_ERR_INVALID_CHARS,str.data(),int(str.size()),result.data(),n))return {};
    return result;
}
bool number(const wchar_t* text,uint32_t& result,uint32_t lo,uint32_t hi){
    wchar_t* end{};auto value=std::wcstoul(text,&end,10);
    if(end==text||*end||value<lo||value>hi)return false;result=uint32_t(value);return true;
}
}
int wmain(int argc,wchar_t** argv){
    Config cfg{};
    // Preserve old worker command lines; new hosts append a versioned profile.
    if(argc>=11&&std::wcscmp(argv[argc-4],L"profile")==0){
        if(!number(argv[argc-3],cfg.fps,30,144)||
           (cfg.fps!=30&&cfg.fps!=60&&cfg.fps!=120&&cfg.fps!=144)||
           !number(argv[argc-2],cfg.initialMiB,64,2048)||
           !number(argv[argc-1],cfg.limitMiB,0,2048))return 1;
        argc-=4;
        if(cfg.limitMiB==0){
            MEMORYSTATUSEX memory{};memory.dwLength=sizeof(memory);
            uint64_t limit=512;
            if(GlobalMemoryStatusEx(&memory))
                limit=std::min<uint64_t>(memory.ullTotalPhys/MiB/8,memory.ullAvailPhys/MiB/4);
            cfg.limitMiB=uint32_t(std::clamp<uint64_t>(limit,128,2048));
        }
        if(cfg.limitMiB<cfg.initialMiB)return 1;
    }
    if((argc!=7&&argc!=9&&argc!=12)||!number(argv[1],cfg.seconds,5,300)||!number(argv[2],cfg.qp,15,35)||
       !number(argv[5],cfg.systemVolume,0,100)||!number(argv[6],cfg.micVolume,0,100))return 1;
    cfg.system=argv[3];cfg.mic=argv[4];
    if(argc>=9){cfg.multi=std::wcscmp(argv[7],L"multi")==0;cfg.gameAudio=std::wcscmp(argv[8],L"1")==0;}
    if(argc==12)for(size_t k=0;k<3;++k)if(!number(argv[9+k],cfg.initialPids[k],0,UINT32_MAX))return 1;
    Com com;if(FAILED(com.hr))return 2;
    std::fprintf(stderr,"PROFILE %u FPS %u s ring initial=%u MiB limit=%u MiB\n",cfg.fps,cfg.seconds,cfg.initialMiB,cfg.limitMiB);
    State state;Startup startup;auto ready=startup.promise.get_future();
    std::thread thread([&]{
        HRESULT hr=E_FAIL;
        try{hr=capture(state,cfg,startup);}catch(...){hr=E_FAIL;}
        if(FAILED(hr)){state.failed=true;error("FATAL capture",hr);}
        startup.send(FAILED(hr)?hr:E_ABORT);
    });
    int exit=0;
    auto hr=ready.get();
    if(FAILED(hr)){exit=3;}
    else {
        std::cout<<"READY"<<std::endl;
        std::string command;
        while(std::getline(std::cin,command)){
            if(command=="STOP")break;
            if(cfg.multi&&command.rfind("PIDS ",0)==0){
                std::istringstream input(command.substr(5));std::array<DWORD,3> ids{};std::string extra;
                if((input>>ids[0]>>ids[1]>>ids[2])&&!(input>>extra)){
                    for(size_t i=0;i<ids.size();++i)if(state.tracks[i])state.tracks[i]->target(ids[i]);
                    std::cout<<"OK"<<std::endl;
                }else std::cout<<"ERROR invalid PIDS"<<std::endl;
                continue;
            }
            if(command.rfind("SAVE ",0)==0&&!state.failed){
                auto path=widen(command.substr(5));
                HRESULT result=E_FAIL;
                try{if(!path.empty())result=save(state,cfg,path);}catch(...){result=E_OUTOFMEMORY;}
                if(SUCCEEDED(result))std::cout<<"SAVED"<<std::endl;
                else {error("export",result);std::cout<<"ERROR "<<std::hex<<unsigned(result)<<std::endl;}
            }else std::cout<<"ERROR invalid command or capture stopped"<<std::endl;
        }
    }
    state.stop=true;thread.join();
    if(state.system)state.system->stop();
    if(state.mic)state.mic->stop();
    for(auto& t:state.tracks)if(t)t->stop();
    return state.failed?4:exit;
}
