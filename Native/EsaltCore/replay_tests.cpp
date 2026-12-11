#include "core.h"
#include "replay_ring.h"
#include <vector>
#include <cstdio>
#define CHECK(x) do { if(!(x)) { std::printf("FAIL line %d: %s\n",__LINE__,#x); return 1; } } while(0)
static std::vector<uint8_t> read(const ReplayRing& r) {
    std::vector<uint8_t> v;
    r.write([&](const uint8_t* p,uint32_t n){v.insert(v.end(),p,p+n);return true;});
    return v;
}
int main() {
    ReplayRing r(12,4);
    for(uint64_t i=0;i<8;i++) { uint8_t b[]={uint8_t(i),uint8_t(i)}; CHECK(r.push(b,2,i,i%2==0)); }
    CHECK(r.stats().first==4 && r.stats().last==7 && r.stats().frames==4);
    CHECK(read(r)==(std::vector<uint8_t>{4,4,5,5,6,6,7,7}));
    CHECK(!r.write([](const uint8_t*,uint32_t){return false;}));
    CHECK(r.stats().frames==4);
    ReplayRing m(6,100);
    uint8_t a[]={1,2,3}, b[]={4,5,6}, c[]={7,8,9};
    CHECK(m.push(a,3,0,true)); CHECK(m.push(b,3,1,false));
    CHECK(m.push(c,3,2,true)); CHECK(m.stats().first==2 && m.stats().bytes==3);
    CHECK(m.push(a,3,3,false)); CHECK(!m.push(b,3,4,false));
    CHECK(m.stats().frames==0 && !m.push(a,3,5,false));
    CHECK(m.push(b,3,6,true)); CHECK(!m.push(a,3,8,false));
    CHECK(m.push(c,3,9,true)); CHECK(read(m)==(std::vector<uint8_t>{7,8,9}));
    uint8_t huge[7]{};
    CHECK(!m.push(huge,7,10,true)); CHECK(m.stats().bytes==0);
    ReplayRing w(10,100);
    CHECK(w.push(a,3,0,true)); CHECK(w.push(b,3,1,true)); CHECK(w.push(c,3,2,true));
    CHECK(w.push(a,3,3,true)); CHECK(w.stats().bytes==9);
    CHECK(read(w)==(std::vector<uint8_t>{4,5,6,7,8,9,1,2,3}));
    std::vector<uint8_t> rebuilt;
    uint64_t index=1;
    CHECK(w.packets([&](const uint8_t* a,uint32_t n,const uint8_t* b,uint32_t m,uint64_t frame,bool idr){
        if(frame!=index++ || !idr || n+m!=3) return false;
        rebuilt.insert(rebuilt.end(),a,a+n); rebuilt.insert(rebuilt.end(),b,b+m); return true;
    }));
    CHECK(rebuilt==read(w) && index==4);
    auto snapshot=w.snapshot();
    CHECK(snapshot&&read(*snapshot)==rebuilt);
    CHECK(snapshot->stats().capacity==9&&snapshot->stats().first==1&&snapshot->stats().last==3);
    std::vector<uint8_t> copiedPackets;
    uint64_t copiedIndex=1;
    CHECK(snapshot->packets([&](const uint8_t* a,uint32_t n,const uint8_t* b,uint32_t m,uint64_t frame,bool idr){
        if(frame!=copiedIndex++||!idr||n+m!=3)return false;
        copiedPackets.insert(copiedPackets.end(),a,a+n);copiedPackets.insert(copiedPackets.end(),b,b+m);return true;
    }));
    CHECK(copiedPackets==rebuilt&&copiedIndex==4);
    CHECK(w.push(b,3,4,true));
    CHECK(read(*snapshot)==rebuilt&&read(w)!=rebuilt);
    ReplayRing empty(10,4);CHECK(!empty.snapshot());
    auto multi=r.snapshot();CHECK(multi&&read(*multi)==read(r));
    uint64_t expectedFrame=4;
    CHECK(multi->packets([&](const uint8_t*,uint32_t n,const uint8_t*,uint32_t m,uint64_t frame,bool idr){
        return frame==expectedFrame++&&n+m==2&&idr==(frame%2==0);
    }));
    CHECK(expectedFrame==8);
    // Growth from a wrapped ring preserves the exact packet stream.
    ReplayRing adaptive(10,100,30);
    CHECK(adaptive.push(a,3,0,true));
    CHECK(adaptive.push(b,3,1,false));
    CHECK(adaptive.push(c,3,2,true));
    CHECK(adaptive.push(a,3,3,false));
    CHECK(adaptive.stats().capacity>10&&adaptive.stats().frames==4);
    CHECK(read(adaptive)==(std::vector<uint8_t>{1,2,3,4,5,6,7,8,9,1,2,3}));
    CHECK(adaptive.push(b,3,4,true));
    CHECK(adaptive.push(c,3,5,false));
    CHECK(adaptive.stats().frames==6);
    auto grown=adaptive.snapshot();CHECK(grown&&read(*grown)==read(adaptive));
    ReplayRing bounded(6,100,9);
    CHECK(bounded.push(a,3,0,true)&&bounded.push(b,3,1,false)&&bounded.push(c,3,2,true));
    CHECK(bounded.stats().capacity==9);
    CHECK(bounded.push(a,3,3,false)&&bounded.stats().capacity==9&&bounded.stats().first==2);
    ReplayRing timed(15,4,30);
    for(uint64_t i=0;i<20;i++)CHECK(timed.push(a,3,i,i%2==0));
    CHECK(timed.stats().capacity==15&&timed.stats().frames==4);
    ReplayRing wrappedGrowth(10,100,30);
    CHECK(wrappedGrowth.push(a,3,0,true)&&wrappedGrowth.push(b,3,1,true)&&wrappedGrowth.push(c,3,2,true));
    // A separate short-duration ring exercises growth after the physical wrap.
    ReplayRing wrap(10,3,30);
    for(uint64_t i=0;i<6;i++)CHECK(wrap.push(a,3,i,true));
    uint8_t larger[]={10,11,12,13,14,15};
    CHECK(wrap.push(larger,6,6,true));
    CHECK(wrap.stats().capacity>10);
    CHECK(read(wrap)==(std::vector<uint8_t>{1,2,3,1,2,3,10,11,12,13,14,15}));
    void* adaptiveHandle=nullptr;
    CHECK(esalt_replay_create_adaptive(144,300,6,12,&adaptiveHandle)==0&&adaptiveHandle);
    esalt_replay_destroy(adaptiveHandle);
    CHECK(esalt_replay_create_adaptive(60,300,12,6,&adaptiveHandle)<0&&!adaptiveHandle);
    // ABI integration without any graphics device.
    void* handle=nullptr;
    CHECK(esalt_replay_create(60,2,12,&handle)==0 && handle);
    CHECK(esalt_replay_push(handle,a,3,0,0)==1);
    CHECK(esalt_replay_push(handle,b,3,1,1)==0);
    EsaltReplayStats s{};
    CHECK(esalt_replay_stats(handle,&s)==0 && s.frames==1 && s.bytes==3);
    std::vector<uint8_t> v;
    auto sink=[](const uint8_t* p,uint32_t n,void* user)->int32_t {
        auto& dst=*static_cast<std::vector<uint8_t>*>(user); dst.insert(dst.end(),p,p+n);return 0;
    };
    CHECK(esalt_replay_write(handle,sink,&v)==0 && v==(std::vector<uint8_t>{4,5,6}));
    void* cloned=nullptr;
    CHECK(esalt_replay_snapshot(handle,&cloned)==0&&cloned);
    esalt_replay_destroy(handle);
    v.clear();CHECK(esalt_replay_write(cloned,sink,&v)==0&&v==(std::vector<uint8_t>{4,5,6}));
    esalt_replay_destroy(cloned);
    std::puts("Replay tests passed");
}
