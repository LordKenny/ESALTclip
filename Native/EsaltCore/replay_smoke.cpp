#include "core.h"
#include <chrono>
#include <thread>
#include <cstdio>
#include <memory>
static int32_t packet(const uint8_t* data,uint32_t size,uint64_t frame,uint32_t idr,void* user) {
    return esalt_replay_push(user,data,size,frame,idr)<0 ? -1 : 0;
}
static int32_t write(const uint8_t* data,uint32_t size,void* user) {
    return std::fwrite(data,1,size,static_cast<std::FILE*>(user))==size ? 0 : -1;
}
int main(int argc,char** argv) {
    if(argc!=2) {std::puts("Usage: EsaltCoreReplaySmoke output.h264");return 1;}
    void* raw{};
    auto hr=esalt_create(0,0,&raw);
    if(hr<0) {std::printf("DXGI: %08x\n",unsigned(hr));return 2;}
    std::unique_ptr<void,decltype(&esalt_destroy)> session(raw,esalt_destroy);
    EsaltStats s{};
    for(int i=0;i<30 && !s.updated;++i) {hr=esalt_poll(raw,100,&s);if(hr<0)return 3;}
    if(!s.updated)return 4;
    hr=esalt_nvenc_start(raw,60,22);
    if(hr<0){std::printf("NVENC: %08x\n",unsigned(hr));return 5;}
    void* r{};
    if(esalt_replay_create(60,6,64u*1024u*1024u,&r)<0)return 6;
    std::unique_ptr<void,decltype(&esalt_replay_destroy)> ring(r,esalt_replay_destroy);
    auto start=std::chrono::steady_clock::now();
    for(uint64_t i=0;i<720;++i) {
        std::this_thread::sleep_until(start+std::chrono::microseconds(i*1000000/60));
        hr=esalt_poll(raw,0,&s);if(hr<0)return 7;
        hr=esalt_nvenc_frame(raw,i,packet,r);
        if(hr<0){std::printf("frame: %08x\n",unsigned(hr));return 8;}
    }
    auto elapsed=std::chrono::duration<double>(std::chrono::steady_clock::now()-start).count();
    esalt_nvenc_stop(raw);
    EsaltReplayStats stats{};
    if(esalt_replay_stats(r,&stats)<0 || !stats.frames)return 9;
    std::unique_ptr<std::FILE,decltype(&std::fclose)> file(std::fopen(argv[1],"wb"),std::fclose);
    if(!file || esalt_replay_write(r,write,file.get())!=0 || std::fflush(file.get())!=0)return 10;
    std::printf("captured=720 elapsed=%.3fs first=%llu last=%llu saved=%llu bytes=%u gops=%u capacity=%u discarded=%llu updates=%llu\n",
       elapsed,(unsigned long long)stats.first_frame,(unsigned long long)stats.last_frame,
       (unsigned long long)stats.frames,stats.bytes,stats.gops,stats.capacity,
       (unsigned long long)stats.discarded_frames,(unsigned long long)s.updated);
    return stats.last_frame==719 && stats.first_frame==360 && stats.frames==360 ? 0 : 11;
}
