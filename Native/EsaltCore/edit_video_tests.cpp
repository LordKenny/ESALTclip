#include "edit_video_reader.h"
using namespace esalt::video;

void require(bool ok,const char* stage){if(!ok)throw Failure{E_FAIL,stage};}

void layouts(){
    ComPtr<IMFMediaType> type;check(MFCreateMediaType(&type),"test type");
    check(type->SetGUID(MF_MT_MAJOR_TYPE,MFMediaType_Video),"major");
    check(type->SetGUID(MF_MT_SUBTYPE,MFVideoFormat_RGB32),"subtype");
    check(MFSetAttributeSize(type.Get(),MF_MT_FRAME_SIZE,1920,1088),"padded frame");
    check(type->SetUINT32(MF_MT_DEFAULT_STRIDE,UINT32(-7680)),"bottom up");
    auto a=rgbLayout(type.Get(),1920,1080);
    require(a.height==1080&&a.rows==1088&&a.stride==-7680,"padded RGB32");
    MFVideoArea area{};area.OffsetY.value=4;area.Area.cx=1920;area.Area.cy=1080;
    check(type->SetBlob(MF_MT_MINIMUM_DISPLAY_APERTURE,reinterpret_cast<UINT8*>(&area),sizeof area),"aperture");
    require(rgbLayout(type.Get(),1920,1080).y==4,"aperture offset");
    check(type->SetGUID(MF_MT_SUBTYPE,MFVideoFormat_NV12),"change to NV12");
    try {rgbLayout(type.Get(),1920,1080);} catch(const Failure& e){if(e.hr==E_INVALIDARG)return;throw;}
    throw Failure{E_FAIL,"accepted incompatible output"};
}

// Fixture: four H.264 frames at 60 fps, white upper half and black lower half.
// Exercise the real render decoder with no dependency on a Windows runner GPU.
int wmain(int argc,wchar_t** argv){
    try{
        Platform platform;
        require(argc==2,"fixture argument");
        layouts();
        Decoder d(argv[1]);
        unsigned frames=0;LONGLONG previous=-1;
        while(d.next){
            auto sample=d.next.Get();auto time=d.nextTime;
            d.handleFlags(frames%2?MF_SOURCE_READERF_NATIVEMEDIATYPECHANGED:MF_SOURCE_READERF_CURRENTMEDIATYPECHANGED);
            require(d.next.Get()==sample&&time==d.nextTime&&time>previous,"sample lost or retimed");
            previous=time;
            d.decode();
            require(d.w==1920&&d.h==1080,"decoded dimensions");
            require(d.pixels[100*d.w*4]>200&&d.pixels[970*d.w*4]<50,"decoded orientation");
            ++frames;d.read();
        }
        require(d.ended&&frames==4,"frame count");
        d.w=2;d.h=2;d.layout={2,2,1,1,3,-16};
        BYTE test[48]{};test[20]=55;test[4]=99;
        require(d.copyRows(test+32,-16,test,48)&&d.pixels[0]==55&&d.pixels[8]==99,"negative pitch");
        require(!d.copyRows(test+32,-16,test,24),"truncated buffer");
        try{d.handleFlags(MF_SOURCE_READERF_CURRENTMEDIATYPECHANGED);}
        catch(const Failure& e){if(e.hr==E_INVALIDARG)return 0;throw;}
        throw Failure{E_FAIL,"accepted changed visible size"};
    }catch(const Failure& e){std::fprintf(stderr,"%s: 0x%08x\n",e.stage,unsigned(e.hr));return 1;}
}
