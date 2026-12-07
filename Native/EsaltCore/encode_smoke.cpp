#include "core.h"
#include <chrono>
#include <thread>
#include <cstdio>
#include <memory>
struct Output { std::FILE* file; uint64_t count{},bytes{},idrs{}; };
static int32_t packet(const uint8_t* data,uint32_t size,uint64_t,uint32_t idr,void* user) {
    auto& o=*static_cast<Output*>(user);
    if(!size || std::fwrite(data,1,size,o.file)!=size) return -1;
    ++o.count; o.bytes+=size; o.idrs+=idr; return 0;
}
int main(int argc,char** argv) {
    if(argc!=2) { std::puts("Usage: EsaltCoreEncodeSmoke output.h264"); return 1; }
    void* raw{};
    auto hr=esalt_create(0,0,&raw);
    if(hr<0) {std::printf("DXGI: %08x\n",unsigned(hr));return 2;}
    std::unique_ptr<void,decltype(&esalt_destroy)> session(raw,esalt_destroy);
    EsaltStats s{};
    for(int i=0;i<30 && !s.updated;++i) {
        hr=esalt_poll(raw,100,&s); if(hr<0) return 3;
    }
    if(!s.updated) return 4;
    hr=esalt_nvenc_start(raw,60,22);
    if(hr<0) {std::printf("NVENC start: %08x\n",unsigned(hr));return 5;}
    std::unique_ptr<std::FILE,decltype(&std::fclose)> file(std::fopen(argv[1],"wb"),std::fclose);
    if(!file) return 6;
    Output out{file.get()};
    auto start=std::chrono::steady_clock::now();
    for(uint64_t i=0;i<600;++i) {
        std::this_thread::sleep_until(start+std::chrono::microseconds(i*1000000/60));
        hr=esalt_poll(raw,0,&s); if(hr<0) return 7;
        hr=esalt_nvenc_frame(raw,i,packet,&out);
        if(hr<0) {std::printf("NVENC frame: %08x\n",unsigned(hr));return 8;}
    }
    esalt_nvenc_stop(raw);
    std::printf("frames=%llu bytes=%llu idrs=%llu updates=%llu\n",(unsigned long long)out.count,
        (unsigned long long)out.bytes,(unsigned long long)out.idrs,(unsigned long long)s.updated);
    return out.count==600 && out.idrs>=5 && std::fflush(file.get())==0 ? 0 : 9;
}
