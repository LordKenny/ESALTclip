#include "core.h"
#include "audio_capture.h"
#include "mp4_writer.h"
#include <chrono>
#include <thread>
#include <cstdio>
#include <cwchar>
#include <memory>
struct ComScope {HRESULT hr=CoInitializeEx(nullptr,COINIT_MULTITHREADED);~ComScope(){if(SUCCEEDED(hr))CoUninitialize();}};
static int32_t packet(const uint8_t* p,uint32_t n,uint64_t f,uint32_t idr,void* user) {
    return esalt_replay_push(user,p,n,f,idr)<0?-1:0;
}
static int fail(const char* stage,HRESULT hr){std::printf("%s failed: 0x%08x\n",stage,unsigned(hr));return 1;}
int wmain(int argc,wchar_t** argv) {
    if(argc<2||argc>3||(argc==3&&std::wcscmp(argv[2],L"--mic")!=0)){
        std::puts("Usage: EsaltCoreAvSmoke output.mp4 [--mic]");return 1;
    }
    if(GetFileAttributesW(argv[1])!=INVALID_FILE_ATTRIBUTES)return fail("output exists",HRESULT_FROM_WIN32(ERROR_FILE_EXISTS));
    ComScope com;if(FAILED(com.hr))return fail("COM",com.hr);
    void* raw{};auto hr=esalt_create(0,0,&raw);if(FAILED(hr))return fail("DXGI",hr);
    std::unique_ptr<void,decltype(&esalt_destroy)> session(raw,esalt_destroy);
    EsaltStats s{};
    for(int i=0;i<30&&!s.updated;++i){hr=esalt_poll(raw,100,&s);if(FAILED(hr))return fail("capture",hr);}
    if(!s.updated)return fail("no desktop frame",E_FAIL);
    hr=esalt_nvenc_start(raw,60,22);if(FAILED(hr))return fail("NVENC",hr);
    void* r{};hr=esalt_replay_create(60,6,64u*1024u*1024u,&r);if(FAILED(hr))return fail("ring",hr);
    std::unique_ptr<void,decltype(&esalt_replay_destroy)> ring(r,esalt_replay_destroy);
    const auto audioEpoch=esalt_qpc100ns();
    AudioWorker systemWorker(48000*10);std::unique_ptr<AudioWorker> micWorker;
    if(FAILED(hr=systemWorker.start(true,audioEpoch)))return fail("WASAPI loopback",hr);
    if(argc==3){micWorker=std::make_unique<AudioWorker>(48000*10);if(FAILED(hr=micWorker->start(false,audioEpoch)))return fail("WASAPI microphone",hr);}
    auto& system=systemWorker.capture;auto* mic=micWorker?&micWorker->capture:nullptr;
    std::puts("Recording 12 seconds; saving the last 6. Play audio and move a window.");
    auto epoch=esalt_qpc100ns();auto start=std::chrono::steady_clock::now();
    const auto audioOffset=(epoch-audioEpoch)*48000/10000000;
    for(uint64_t i=0;i<720;++i) {
        std::this_thread::sleep_until(start+std::chrono::microseconds(i*1000000/60));
        hr=esalt_poll(raw,0,&s);if(FAILED(hr))return fail("desktop",hr);
        hr=esalt_nvenc_frame(raw,i,packet,r);if(FAILED(hr))return fail("encode",hr);
    }
    std::this_thread::sleep_until(start+std::chrono::seconds(12));
    auto elapsed=std::chrono::duration<double>(std::chrono::steady_clock::now()-start).count();
    // Drain audio just after the nominal end so the last packet can arrive.
    std::this_thread::sleep_for(std::chrono::milliseconds(30));
    if(FAILED(hr=systemWorker.stop()))return fail("system audio worker",hr);
    if(micWorker&&FAILED(hr=micWorker->stop()))return fail("mic audio worker",hr);
    esalt_nvenc_stop(raw);
    EsaltReplayStats stats{};esalt_replay_stats(r,&stats);
    std::printf("captured=720 elapsed=%.3fs saved=%llu first=%llu last=%llu bytes=%u updates=%llu\n",
       elapsed,(unsigned long long)stats.frames,(unsigned long long)stats.first_frame,(unsigned long long)stats.last_frame,
       stats.bytes,(unsigned long long)s.updated);
    std::printf("system packets=%llu samples=%llu glitches=%llu bad_timestamps=%llu\n",
        (unsigned long long)system.packets,(unsigned long long)system.samples,(unsigned long long)system.discontinuities,(unsigned long long)system.badTimestamps);
    if(mic)std::printf("mic packets=%llu samples=%llu glitches=%llu bad_timestamps=%llu\n",
        (unsigned long long)mic->packets,(unsigned long long)mic->samples,(unsigned long long)mic->discontinuities,(unsigned long long)mic->badTimestamps);
    std::printf("system timestamp corrections=%llu resyncs=%llu\n",(unsigned long long)system.snapped(),(unsigned long long)system.resyncs());
    if(mic)std::printf("mic timestamp corrections=%llu resyncs=%llu\n",(unsigned long long)mic->snapped(),(unsigned long long)mic->resyncs());
    hr=esalt_write_mp4(argv[1],r,s.width,s.height,60,&system.ring,mic?&mic->ring:nullptr,audioOffset);
    if(FAILED(hr))return fail("MP4",hr);
    std::puts("MP4 saved. H264 video pass-through + AAC stereo.");
    if(elapsed>12.5 || stats.first_frame!=360 || stats.last_frame!=719 || stats.frames!=360){
        std::puts("WARNING: capture cadence or replay duration outside target.");return 2;
    }
    return 0;
}
