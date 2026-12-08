#include "core.h"
#include <cstdio>
#include <cstring>
#include <chrono>
#include <memory>
int main(int argc, char** argv) {
    if (esalt_abi_version() != 4) return 1;
    if (esalt_create(0,0,nullptr) >= 0 || esalt_poll(nullptr,0,nullptr) >= 0) return 2;
    if(esalt_nvenc_start(nullptr,60,22)>=0 || esalt_nvenc_frame(nullptr,0,nullptr,nullptr)>=0) return 6;
    if(esalt_replay_create(60,5,0,nullptr)>=0 || esalt_replay_stats(nullptr,nullptr)>=0) return 7;
    esalt_replay_destroy(nullptr);
    esalt_nvenc_stop(nullptr);
    esalt_destroy(nullptr);
    if (argc > 1 && std::strcmp(argv[1],"--abi")==0) return 0;
    void* raw = nullptr;
    auto hr = esalt_create(0,0,&raw);
    if (hr < 0) { std::printf("DXGI unavailable: 0x%08x\n",unsigned(hr)); return 3; }
    std::unique_ptr<void,decltype(&esalt_destroy)> session(raw,esalt_destroy);
    EsaltStats stats{};
    auto end=std::chrono::steady_clock::now()+std::chrono::seconds(10);
    while(std::chrono::steady_clock::now()<end) {
        hr=esalt_poll(raw,100,&stats);
        if(hr<0) { std::printf("Capture error: 0x%08x\n",unsigned(hr)); return 4; }
    }
    std::printf("%ux%u acquired=%llu updated=%llu timeout=%llu accumulated=%llu errors=%llu\n",
       stats.width,stats.height,(unsigned long long)stats.acquired,(unsigned long long)stats.updated,
       (unsigned long long)stats.timeouts,(unsigned long long)stats.accumulated,(unsigned long long)stats.errors);
    return stats.updated ? 0 : 5;
}
