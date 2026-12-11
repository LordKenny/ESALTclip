#include "audio_ring.h"
#include "audio_timeline.h"
#include <cstdio>
#define CHECK(x) do{if(!(x)){std::printf("FAIL %d\n",__LINE__);return 1;}}while(0)
int main(){
    AudioRing r(4);
    int16_t data[]={1,2,3,4,5,6};
    r.push(-1,data,3);CHECK(r.end()==2&&r.get(0,0)==3&&r.get(1,1)==6);
    r.push(3,data,1);CHECK(r.get(2,0)==0&&r.get(3,1)==2);
    r.push(3,data,3);CHECK(r.end()==6&&r.get(4,0)==3&&r.get(5,1)==6&&r.get(1,0)==0);
    r.push(10,nullptr,1);CHECK(r.get(9,0)==0&&r.get(10,1)==0&&r.get(6,0)==0);
    // Compare block reads with the existing single-sample semantics across
    // wrap, negative positions, expired history, and future silence.
    AudioRing wrapped(5);
    int16_t ramp[]={2,-2,4,-4,6,-6,8,-8,10,-10,12,-12,14,-14,16,-16};
    wrapped.push(0,ramp,3);
    wrapped.push(3,ramp+6,5,50);
    CHECK(wrapped.get(3,0)==4&&wrapped.get(7,1)==-8);
    wrapped.push(11,ramp,2);
    CHECK(wrapped.get(10,0)==0&&wrapped.get(11,0)==2);
    for(int64_t first=-3;first<16;++first)for(uint32_t count=1;count<12;++count){
        int16_t block[24]{};
        wrapped.copyFrames(first,count,block);
        for(uint32_t i=0;i<count;++i)for(int c=0;c<2;++c)
            CHECK(block[2*i+c]==wrapped.get(first+i,c));
    }
    AudioRing oversized(3);
    oversized.push(0,ramp,8);
    CHECK(oversized.end()==8&&oversized.get(5,0)==12&&oversized.get(7,1)==-16);
    AudioTimeline t;int64_t pos{};
    CHECK(!t.position(false,0,480,false,pos));
    CHECK(t.position(true,0,480,false,pos)&&pos==0);
    CHECK(t.position(true,482,480,false,pos)&&pos==480);
    CHECK(t.position(true,957,480,false,pos)&&pos==960);
    CHECK(t.position(false,0,480,false,pos)&&pos==1440);
    CHECK(t.position(true,2200,480,true,pos)&&pos==2200);
    CHECK(t.position(true,5000,480,false,pos)&&pos==5000);
    CHECK(t.snapped==2&&t.resyncs==2);
    CHECK(mixStereoSample(32767,32767,true)==32767);
    CHECK(mixStereoSample(-32768,-32768,true)==-32768);
    CHECK(mixStereoSample(12345,0,false)==12345);
    AudioRing lead(96000);
    int16_t firstTone[]={-32768,100};
    lead.push(48000,firstTone,1);
    CHECK(lead.peak(0,48000)==0);
    CHECK(lead.peak(48000,1)==32768);
    CHECK(lead.peak(48001,100)==0);
    std::puts("Audio ring and timing tests passed");
}
