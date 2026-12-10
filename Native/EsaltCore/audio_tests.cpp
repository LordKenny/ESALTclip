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
