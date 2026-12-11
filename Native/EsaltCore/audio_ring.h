#pragma once
#include <algorithm>
#include <cstdint>
#include <cstring>
#include <vector>
// Interleaved signed PCM16 stereo, timeline indexed in 48 kHz sample frames.
class AudioRing {
    std::vector<int16_t> pcm_;
    int64_t capacity_, end_{};
    // Split at wrap boundaries, avoiding division for every stereo sample.
    void write(int64_t start,const int16_t* input,int64_t count,uint32_t volume) {
        while(count>0) {
            int64_t at=start%capacity_;
            int64_t n=std::min(count,capacity_-at);
            auto* dst=pcm_.data()+size_t(at)*2;
            if(!input)std::fill_n(dst,size_t(n)*2,int16_t(0));
            else if(volume==100)std::memcpy(dst,input,size_t(n)*2*sizeof(int16_t));
            else for(size_t i=0;i<size_t(n)*2;++i)dst[i]=int16_t(int32_t(input[i])*int32_t(volume)/100);
            if(input)input+=n*2;
            start+=n;count-=n;
        }
    }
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
            write(begin,nullptr,start-begin,100);
        }
        if(count>capacity_) {
            auto excess=count-capacity_;start+=excess;count-=static_cast<uint32_t>(excess);
            if(input)input+=excess*2;
        }
        write(start,input,count,volume);
        end_=start+count;
    }
    // Copy an arbitrary timeline range, zero-filling expired and future samples.
    void copyFrames(int64_t first,uint32_t frames,int16_t* output) const {
        std::fill_n(output,size_t(frames)*2,int16_t(0));
        int64_t begin=std::max<int64_t>(first,std::max<int64_t>(0,end_-capacity_));
        int64_t finish=std::min<int64_t>(first+frames,end_);
        if(begin>=finish)return;
        auto* dst=output+size_t(begin-first)*2;
        while(begin<finish){
            int64_t at=begin%capacity_;
            int64_t n=std::min(finish-begin,capacity_-at);
            std::memcpy(dst,pcm_.data()+size_t(at)*2,size_t(n)*2*sizeof(int16_t));
            dst+=n*2;begin+=n;
        }
    }
    int16_t get(int64_t frame,int channel) const {
        if(frame<0 || frame>=end_ || frame<end_-capacity_)return 0;
        return pcm_[size_t(frame%capacity_)*2+channel];
    }
};
