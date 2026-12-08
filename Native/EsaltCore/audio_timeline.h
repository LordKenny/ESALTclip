#pragma once
#include <cstdint>
#include <algorithm>
class AudioTimeline {
    bool initialized_{};
    int64_t next_{};
public:
    uint64_t snapped{},resyncs{};
    bool position(bool valid,int64_t measured,uint32_t frames,bool discontinuity,int64_t& pos) {
        if(!initialized_&&!valid)return false;
        if(!initialized_) {pos=measured;initialized_=true;}
        else if(!valid)pos=next_;
        else if(!discontinuity && measured>=next_-480 && measured<=next_+480) {
            pos=next_;if(measured!=next_)++snapped;
        } else {pos=measured;if(pos!=next_)++resyncs;}
        next_=pos+frames;
        return true;
    }
};
// Fixed headroom when mixing two full-scale sources; no hard clipping.
inline int16_t mixStereoSample(int16_t system,int16_t mic,bool twoSources) {
    return static_cast<int16_t>(twoSources ? (int32_t(system)+int32_t(mic))/2 : system);
}
