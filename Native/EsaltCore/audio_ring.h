#pragma once
#include <algorithm>
#include <cstdint>
#include <vector>
// Interleaved signed PCM16 stereo, timeline indexed in 48 kHz sample frames.
class AudioRing {
    std::vector<int16_t> pcm_;
    int64_t capacity_, end_{};
public:
    explicit AudioRing(int64_t capacity):pcm_(size_t(capacity)*2),capacity_(capacity){}
    int64_t end() const {return end_;}
    // Diagnostic only: distinguish retained PCM from leading silence in a clip.
    uint32_t peak(int64_t first,uint32_t frames) const {
        uint32_t result=0;
        for(uint32_t i=0;i<frames;++i)for(int c=0;c<2;++c){
            int32_t x=get(first+i,c);result=std::max(result,uint32_t(x<0?-x:x));
        }
        return result;
    }
    void push(int64_t start,const int16_t* input,uint32_t count,uint32_t volume=100) {
        // Negative positions are before video epoch. Preserve only monotonic tail.
        int64_t skip=std::max<int64_t>(0,end_-start);
        if(skip>=count)return;
        start+=skip;count-=static_cast<uint32_t>(skip);
        if(input)input+=skip*2;
        if(start>end_) {
            int64_t begin=std::max(end_,start-capacity_);
            for(int64_t i=begin;i<start;++i){auto at=size_t(i%capacity_)*2;pcm_[at]=pcm_[at+1]=0;}
        }
        if(count>capacity_) {
            auto excess=count-capacity_;start+=excess;count-=static_cast<uint32_t>(excess);
            if(input)input+=excess*2;
        }
        for(uint32_t i=0;i<count;++i) {
            auto at=size_t((start+i)%capacity_)*2;
            pcm_[at]=input?int16_t(int32_t(input[i*2])*int32_t(volume)/100):0;
            pcm_[at+1]=input?int16_t(int32_t(input[i*2+1])*int32_t(volume)/100):0;
        }
        end_=start+count;
    }
    int16_t get(int64_t frame,int channel) const {
        if(frame<0 || frame>=end_ || frame<end_-capacity_)return 0;
        return pcm_[size_t(frame%capacity_)*2+channel];
    }
};
