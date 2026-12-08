#include "audio_ring.h"
#include <cstdio>
#define CHECK(x) do{if(!(x)){std::printf("FAIL %d\n",__LINE__);return 1;}}while(0)
int main(){
    AudioRing r(4);
    int16_t data[]={1,2,3,4,5,6};
    r.push(-1,data,3);CHECK(r.end()==2&&r.get(0,0)==3&&r.get(1,1)==6);
    r.push(3,data,1);CHECK(r.get(2,0)==0&&r.get(3,1)==2);
    r.push(3,data,3);CHECK(r.end()==6&&r.get(4,0)==3&&r.get(5,1)==6&&r.get(1,0)==0);
    r.push(10,nullptr,1);CHECK(r.get(9,0)==0&&r.get(10,1)==0&&r.get(6,0)==0);
    std::puts("Audio ring tests passed");
}
