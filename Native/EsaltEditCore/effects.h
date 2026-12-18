#pragma once
#include <cmath>
#include <algorithm>
#include <vector>
namespace esalt::edit {
struct ImpactStyle {
    float zoom,beatZoom,killZoom,cutZoom,shake,blur,chroma,contrast,saturation,vignette,tint;
};
inline ImpactStyle style(unsigned preset){
    switch(preset){
        case 1:return {1.025f,.035f,.11f,.085f,.006f,.095f,.0015f,1.08f,1.07f,.12f,.01f}; // Smooth
        case 2:return {1.045f,.075f,.22f,.24f,.024f,.19f,.009f,1.17f,1.14f,.22f,.025f}; // Aggressive
        case 3:return {1.035f,.018f,.085f,.12f,.004f,.12f,.001f,1.19f,.78f,.36f,-.04f}; // Cinematic
        case 4:return {1.055f,.095f,.25f,.28f,.029f,.22f,.013f,1.25f,1.30f,.29f,-.025f}; // Phonk
        case 5:return {1.025f,.024f,.08f,.095f,.003f,.075f,.001f,1.04f,.86f,.18f,.035f}; // Emotional
        default:return {1,0,0,0,0,0,0,1,1,0,0};
    }
}
struct ImpactPose {
    float zoom=1,shiftX=0,shiftY=0,rotation=0,flash=0,blur=0,chroma=0;
    float contrast=1,saturation=1,vignette=0,tint=0;
};
inline float easeOut(float t){
    t=std::clamp(t,0.f,1.f);return t*t*(3-2*t);
}
inline float beatPulse(unsigned frame,const std::vector<unsigned>& beats) {
    auto it=std::upper_bound(beats.begin(),beats.end(),frame);
    if(it==beats.begin())return 0;
    return 1-easeOut(float(frame-*--it)/14.f);
}
inline ImpactPose impactPose(unsigned preset,unsigned frame,unsigned first,unsigned impact,unsigned end,
                             unsigned total,const std::vector<unsigned>& beats,bool dropBefore,bool dropAfter){
    ImpactPose p{};
    if(!preset)return p;
    const auto s=style(preset);
    const float d=float(int(frame)-int(impact));
    const float kill=d<0? .35f*(1-easeOut(-d/8.f)):1-easeOut(d/17.f);
    const float beat=beatPulse(frame,beats);
    const float incoming=(first&&!dropBefore)?1-easeOut(float(frame-first)/10.f):0.f;
    const float outgoing=(end<total&&!dropAfter)?1-easeOut(float(end-1-frame)/10.f):0.f;
    const float cut=std::max(incoming,outgoing);
    p.zoom=s.zoom+s.beatZoom*beat+s.killZoom*kill+s.cutZoom*cut;
    p.shiftX=s.shake*kill*std::sin((d+1)*1.5f);
    p.shiftY=s.shake*.65f*kill*std::cos((d+1)*1.9f);
    p.rotation=s.shake*1.1f*kill*std::sin((d+1)*1.2f)+s.cutZoom*.12f*(incoming-outgoing);
    p.flash=(preset==2||preset==4?.11f:.055f)*kill; // brief, bounded accent on kills only
    p.blur=s.blur*std::max(cut,.65f*kill);
    p.chroma=s.chroma*std::max(kill,.65f*cut);
    p.contrast=s.contrast;p.saturation=s.saturation;p.vignette=s.vignette;p.tint=s.tint;
    return p;
}
struct DropPose { float y; float rotation; float opacity; };
inline DropPose dropPose(float progress,float gravity,float turns) {
    const float t=std::clamp(progress,0.f,1.f);
    return {gravity*t*t*.5f,turns*6.28318530718f*t*t,1.f-std::clamp((t-.85f)/.15f,0.f,1.f)};
}
struct TransitionPose {float y,rotation,opacity,world;};
inline TransitionPose transitionPose(float progress){
    const float t=std::clamp(progress,0.f,1.f);
    const float fall=std::clamp((t-.12f)/.88f,0.f,1.f);
    const auto p=dropPose(fall,2.1f,.09f);
    const float fade=std::clamp(t/.25f,0.f,1.f);
    return {p.y,p.rotation,p.opacity,1.f-fade*fade*(3.f-2.f*fade)};
}
inline float differenceMask(float r,float g,float b,float rr,float gg,float bb,float noise,float edge) {
    const float d=std::max({std::abs(r-rr),std::abs(g-gg),std::abs(b-bb)});
    const float t=std::clamp((d-noise)/std::max(edge,0.0001f),0.f,1.f);
    return t*t*(3.f-2.f*t);
}
}
