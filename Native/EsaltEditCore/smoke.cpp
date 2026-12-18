#include "compositor.h"
#include "effects.h"
#include <cstdio>
#include <cstdint>
using Microsoft::WRL::ComPtr;
using namespace esalt::edit;
#define CHECK(expr) do { if(!(expr)){std::fprintf(stderr,"failed at %d: %s\n",__LINE__,#expr);return 1;} } while(0)
int main(){
    CHECK(dropPose(0,2,1).y==0);CHECK(dropPose(1,2,1).y==1);CHECK(dropPose(1,2,1).opacity<.001f);
    CHECK(differenceMask(0,0,0,0,0,0,.02f,.1f)==0);CHECK(differenceMask(1,0,0,0,0,0,.02f,.1f)==1);
    ComPtr<ID3D11Device> d;ComPtr<ID3D11DeviceContext> ctx;
    CHECK(SUCCEEDED(D3D11CreateDevice(nullptr,D3D_DRIVER_TYPE_WARP,nullptr,0,nullptr,0,D3D11_SDK_VERSION,&d,nullptr,&ctx)));
    Compositor compositor;CHECK(SUCCEEDED(compositor.initialize(d.Get())));
    D3D11_TEXTURE2D_DESC desc{};desc.Width=4;desc.Height=4;desc.MipLevels=1;desc.ArraySize=1;desc.Format=DXGI_FORMAT_R8G8B8A8_UNORM;desc.SampleDesc.Count=1;desc.BindFlags=D3D11_BIND_SHADER_RESOURCE;
    uint32_t src[16]{},bg[16]{};for(int i=0;i<16;++i){src[i]=0xff000000;bg[i]=0xff000000;}src[5]=0xff0000ff;
    D3D11_SUBRESOURCE_DATA sd{src,16,0},bd{bg,16,0};
    ComPtr<ID3D11Texture2D> a,b,o,read;CHECK(SUCCEEDED(d->CreateTexture2D(&desc,&sd,&a)));CHECK(SUCCEEDED(d->CreateTexture2D(&desc,&bd,&b)));
    ComPtr<ID3D11ShaderResourceView> av,bv;CHECK(SUCCEEDED(d->CreateShaderResourceView(a.Get(),nullptr,&av)));CHECK(SUCCEEDED(d->CreateShaderResourceView(b.Get(),nullptr,&bv)));
    desc.BindFlags=D3D11_BIND_RENDER_TARGET;CHECK(SUCCEEDED(d->CreateTexture2D(&desc,nullptr,&o)));
    ComPtr<ID3D11RenderTargetView> ov;CHECK(SUCCEEDED(d->CreateRenderTargetView(o.Get(),nullptr,&ov)));
    desc.BindFlags=0;desc.Usage=D3D11_USAGE_STAGING;desc.CPUAccessFlags=D3D11_CPU_ACCESS_READ;CHECK(SUCCEEDED(d->CreateTexture2D(&desc,nullptr,&read)));
    CHECK(SUCCEEDED(compositor.render(ctx.Get(),av.Get(),bv.Get(),ov.Get(),4,4,Parameters{})));
    ctx->CopyResource(read.Get(),o.Get());D3D11_MAPPED_SUBRESOURCE mapped{};CHECK(SUCCEEDED(ctx->Map(read.Get(),0,D3D11_MAP_READ,0,&mapped)));
    auto at=[&](int x,int y){return reinterpret_cast<const uint32_t*>(static_cast<const unsigned char*>(mapped.pData)+mapped.RowPitch*y)[x];};
    bool ok=at(0,0)==0&&at(1,1)==0xff0000ff;ctx->Unmap(read.Get(),0);CHECK(ok);
    auto start=transitionPose(0),middle=transitionPose(.5f),end=transitionPose(1);
    CHECK(start.world==1&&start.y==0&&middle.world==0&&middle.y>0&&end.y>middle.y&&end.opacity<.001f);
    Parameters drop{};drop.shiftY=.25f;
    CHECK(SUCCEEDED(compositor.render(ctx.Get(),av.Get(),bv.Get(),ov.Get(),4,4,drop)));
    ctx->CopyResource(read.Get(),o.Get());CHECK(SUCCEEDED(ctx->Map(read.Get(),0,D3D11_MAP_READ,0,&mapped)));
    ok=at(1,1)==0&&at(1,2)==0xff0000ff;ctx->Unmap(read.Get(),0);CHECK(ok);
    drop.opacity=0;
    CHECK(SUCCEEDED(compositor.render(ctx.Get(),av.Get(),bv.Get(),ov.Get(),4,4,drop)));
    ctx->CopyResource(read.Get(),o.Get());CHECK(SUCCEEDED(ctx->Map(read.Get(),0,D3D11_MAP_READ,0,&mapped)));
    ok=at(1,2)==0;ctx->Unmap(read.Get(),0);CHECK(ok);
    std::vector<unsigned> beats{30,60,90,120,150};
    auto clean=impactPose(0,90,0,90,180,360,beats,false,false);
    CHECK(clean.zoom==1&&clean.flash==0&&clean.blur==0&&clean.contrast==1);
    auto beat=impactPose(2,30,0,90,180,360,beats,false,false);
    auto rest=impactPose(2,50,0,90,180,360,beats,false,false);
    auto kill=impactPose(2,90,0,90,180,360,beats,false,false);
    auto cut=impactPose(2,179,0,90,180,360,beats,false,false);
    auto protectedCut=impactPose(2,179,0,90,180,360,beats,false,true);
    CHECK(beat.zoom-rest.zoom>.06f&&kill.zoom>1.3f&&kill.chroma>0&&kill.flash>0);
    CHECK(cut.blur>.15f&&cut.zoom>protectedCut.zoom+.2f&&protectedCut.blur==0);
    CHECK(impactPose(4,90,0,90,180,360,beats,false,false).zoom>kill.zoom);
    // Test actual opaque shader output, including the mask-disabled Clean path.
    Parameters opaque{};opaque.maskNoise=-1;
    CHECK(SUCCEEDED(compositor.render(ctx.Get(),av.Get(),av.Get(),ov.Get(),4,4,opaque)));
    ctx->CopyResource(read.Get(),o.Get());CHECK(SUCCEEDED(ctx->Map(read.Get(),0,D3D11_MAP_READ,0,&mapped)));
    ok=true;for(int y=0;y<4;++y)for(int x=0;x<4;++x)ok=ok&&at(x,y)==src[y*4+x];
    ctx->Unmap(read.Get(),0);CHECK(ok);
    Parameters effect=opaque;effect.zoom=kill.zoom;effect.shiftX=kill.shiftX;effect.shiftY=kill.shiftY;
    effect.rotation=kill.rotation;effect.flash=kill.flash;effect.blur=kill.blur;effect.chroma=kill.chroma;
    effect.contrast=kill.contrast;effect.saturation=kill.saturation;effect.vignette=kill.vignette;effect.tint=kill.tint;
    CHECK(SUCCEEDED(compositor.render(ctx.Get(),av.Get(),av.Get(),ov.Get(),4,4,effect)));
    ctx->CopyResource(read.Get(),o.Get());CHECK(SUCCEEDED(ctx->Map(read.Get(),0,D3D11_MAP_READ,0,&mapped)));
    unsigned changed=0;ok=true;for(int y=0;y<4;++y)for(int x=0;x<4;++x){
        changed+=at(x,y)!=src[y*4+x];ok=ok&&(at(x,y)>>24)==255;
    }
    ctx->Unmap(read.Get(),0);CHECK(ok&&changed>=4);
    std::printf("Aggressive effect changed %u/16 pixels; beat, kill and cut envelopes validated\n",changed);
    std::puts("Esalt Edit Core WARP compositor smoke passed");return 0;
}
