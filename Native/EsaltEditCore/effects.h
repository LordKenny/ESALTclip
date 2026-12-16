#pragma once
#include <cmath>
#include <algorithm>
namespace esalt::edit {
struct DropPose { float y; float rotation; float opacity; };
inline DropPose dropPose(float progress,float gravity,float turns) {
    const float t=std::clamp(progress,0.f,1.f);
    return {gravity*t*t*.5f,turns*6.28318530718f*t*t,1.f-std::clamp((t-.85f)/.15f,0.f,1.f)};
}
inline float differenceMask(float r,float g,float b,float rr,float gg,float bb,float noise,float edge) {
    const float d=std::max({std::abs(r-rr),std::abs(g-gg),std::abs(b-bb)});
    const float t=std::clamp((d-noise)/std::max(edge,0.0001f),0.f,1.f);
    return t*t*(3.f-2.f*t);
}
}
