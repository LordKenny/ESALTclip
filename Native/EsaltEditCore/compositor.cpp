#include "compositor.h"
#include <d3dcompiler.h>
#include <cmath>
using Microsoft::WRL::ComPtr;
namespace esalt::edit {
static const char shader[]=R"hlsl(
cbuffer Params : register(b0) { float2 shift; float rotation; float zoom; float opacity; float flash; float noise; float edge; float worldOpacity; float blur; float chroma; float contrast; float saturation; float vignette; float tint; float padding; };
Texture2D source : register(t0); Texture2D background : register(t1); SamplerState samp : register(s0);
struct V { float4 pos:SV_POSITION; float2 uv:TEXCOORD0; };
V vs(uint id:SV_VertexID) {
    V v; v.uv=float2((id<<1)&2,id&2); v.pos=float4(v.uv*float2(2,-2)+float2(-1,1),0,1); return v;
}
float4 ps(V v):SV_Target {
    float3 world=background.Sample(samp,v.uv).rgb*saturate(worldOpacity);
    float2 uv=(v.uv-.5-shift)/max(zoom,.01);
    float s=sin(rotation),c=cos(rotation); uv=float2(c*uv.x+s*uv.y,-s*uv.x+c*uv.y)+.5;
    if(noise<0){
        // All effects are composed on the current video frame; no CPU filter or extra decode.
        float2 radial=uv-.5;
        float3 rgb=source.Sample(samp,uv).rgb;
        if(blur>0){
            float2 delta=radial*blur;
            rgb=(rgb*3+source.Sample(samp,uv-delta*.5).rgb*2+source.Sample(samp,uv-delta).rgb+
                 source.Sample(samp,uv+delta*.5).rgb*2+source.Sample(samp,uv+delta).rgb)/9;
        }
        if(chroma>0){
            float2 split=radial*chroma*3;
            rgb.r=lerp(rgb.r,source.Sample(samp,uv+split).r,.8);
            rgb.b=lerp(rgb.b,source.Sample(samp,uv-split).b,.8);
        }
        float lum=dot(rgb,float3(.2126,.7152,.0722));
        rgb=lerp(lum.xxx,rgb,saturation);
        rgb=(rgb-.5)*contrast+.5+float3(tint,0,-tint)+flash;
        rgb*=1-vignette*smoothstep(.15,.72,length(v.uv-.5));
        return float4(saturate(rgb),1);
    }
    if(any(uv<0)||any(uv>1))return float4(world,saturate(worldOpacity));
    float3 fg=source.Sample(samp,uv).rgb,bg=background.Sample(samp,uv).rgb;
    float3 d=abs(fg-bg);float a=(noise<0?1:smoothstep(noise,noise+max(edge,.0001),max(d.r,max(d.g,d.b))))*saturate(opacity);
    return float4(saturate(fg+flash)*a+world*(1-a),a+saturate(worldOpacity)*(1-a));
}
)hlsl";
HRESULT Compositor::initialize(ID3D11Device* d) {
    if(!d)return E_INVALIDARG;
    ComPtr<ID3DBlob> v,p,errors;
    HRESULT hr=D3DCompile(shader,sizeof(shader)-1,nullptr,nullptr,nullptr,"vs","vs_5_0",D3DCOMPILE_ENABLE_STRICTNESS,0,&v,&errors);
    if(FAILED(hr))return hr;
    errors.Reset();
    if(FAILED(hr=D3DCompile(shader,sizeof(shader)-1,nullptr,nullptr,nullptr,"ps","ps_5_0",D3DCOMPILE_ENABLE_STRICTNESS,0,&p,&errors)))return hr;
    if(FAILED(hr=d->CreateVertexShader(v->GetBufferPointer(),v->GetBufferSize(),nullptr,&vs_)))return hr;
    if(FAILED(hr=d->CreatePixelShader(p->GetBufferPointer(),p->GetBufferSize(),nullptr,&ps_)))return hr;
    D3D11_BUFFER_DESC b{};b.ByteWidth=sizeof(Parameters);b.Usage=D3D11_USAGE_DEFAULT;b.BindFlags=D3D11_BIND_CONSTANT_BUFFER;
    if(FAILED(hr=d->CreateBuffer(&b,nullptr,&constants_)))return hr;
    D3D11_SAMPLER_DESC sampler{};sampler.Filter=D3D11_FILTER_MIN_MAG_MIP_LINEAR;sampler.AddressU=sampler.AddressV=sampler.AddressW=D3D11_TEXTURE_ADDRESS_CLAMP;sampler.ComparisonFunc=D3D11_COMPARISON_NEVER;sampler.MaxLOD=D3D11_FLOAT32_MAX;sampler.MaxAnisotropy=1;
    if(FAILED(hr=d->CreateSamplerState(&sampler,&sampler_)))return hr;
    D3D11_RASTERIZER_DESC raster{};raster.FillMode=D3D11_FILL_SOLID;raster.CullMode=D3D11_CULL_NONE;raster.DepthClipEnable=TRUE;
    if(FAILED(hr=d->CreateRasterizerState(&raster,&raster_)))return hr;
    D3D11_DEPTH_STENCIL_DESC depth{};depth.DepthEnable=FALSE;depth.DepthWriteMask=D3D11_DEPTH_WRITE_MASK_ZERO;depth.DepthFunc=D3D11_COMPARISON_ALWAYS;depth.StencilReadMask=D3D11_DEFAULT_STENCIL_READ_MASK;depth.StencilWriteMask=D3D11_DEFAULT_STENCIL_WRITE_MASK;depth.FrontFace.StencilFailOp=depth.FrontFace.StencilDepthFailOp=depth.FrontFace.StencilPassOp=D3D11_STENCIL_OP_KEEP;depth.FrontFace.StencilFunc=D3D11_COMPARISON_ALWAYS;depth.BackFace=depth.FrontFace;
    if(FAILED(hr=d->CreateDepthStencilState(&depth,&depth_)))return hr;
    D3D11_BLEND_DESC blend{};blend.RenderTarget[0].RenderTargetWriteMask=D3D11_COLOR_WRITE_ENABLE_ALL;blend.RenderTarget[0].SrcBlend=D3D11_BLEND_ONE;blend.RenderTarget[0].DestBlend=D3D11_BLEND_ZERO;blend.RenderTarget[0].BlendOp=D3D11_BLEND_OP_ADD;blend.RenderTarget[0].SrcBlendAlpha=D3D11_BLEND_ONE;blend.RenderTarget[0].DestBlendAlpha=D3D11_BLEND_ZERO;blend.RenderTarget[0].BlendOpAlpha=D3D11_BLEND_OP_ADD;
    return d->CreateBlendState(&blend,&blend_);
}
HRESULT Compositor::render(ID3D11DeviceContext* ctx,ID3D11ShaderResourceView* src,ID3D11ShaderResourceView* bg,ID3D11RenderTargetView* dst,unsigned w,unsigned h,const Parameters& p) {
    if(!ctx||!src||!bg||!dst||!w||!h||!vs_||!ps_||!constants_||!sampler_||!blend_||!depth_||!raster_||
       !std::isfinite(p.shiftX)||!std::isfinite(p.shiftY)||!std::isfinite(p.rotation)||!std::isfinite(p.zoom)||p.zoom<=0||
       !std::isfinite(p.opacity)||!std::isfinite(p.flash)||!std::isfinite(p.maskNoise)||!std::isfinite(p.maskEdge)||!std::isfinite(p.worldOpacity)||
       !std::isfinite(p.blur)||!std::isfinite(p.chroma)||!std::isfinite(p.contrast)||!std::isfinite(p.saturation)||
       !std::isfinite(p.vignette)||!std::isfinite(p.tint))return E_INVALIDARG;
    ComPtr<ID3D11Resource> a,b,o;src->GetResource(&a);bg->GetResource(&b);dst->GetResource(&o);
    if(a.Get()==o.Get()||b.Get()==o.Get())return E_INVALIDARG;
    ctx->UpdateSubresource(constants_.Get(),0,nullptr,&p,0,0);
    D3D11_VIEWPORT viewport{0,0,float(w),float(h),0,1};
    ctx->RSSetViewports(1,&viewport);ctx->RSSetState(raster_.Get());
    ctx->OMSetDepthStencilState(depth_.Get(),0);ctx->OMSetBlendState(blend_.Get(),nullptr,0xffffffff);
    ctx->OMSetRenderTargets(1,&dst,nullptr);
    ctx->IASetInputLayout(nullptr);ctx->IASetPrimitiveTopology(D3D11_PRIMITIVE_TOPOLOGY_TRIANGLELIST);
    ctx->VSSetShader(vs_.Get(),nullptr,0);ctx->GSSetShader(nullptr,nullptr,0);ctx->HSSetShader(nullptr,nullptr,0);ctx->DSSetShader(nullptr,nullptr,0);
    ctx->PSSetShader(ps_.Get(),nullptr,0);ID3D11Buffer* cb=constants_.Get();ctx->PSSetConstantBuffers(0,1,&cb);
    ID3D11ShaderResourceView* resources[]={src,bg};ctx->PSSetShaderResources(0,2,resources);
    ID3D11SamplerState* sampler=sampler_.Get();ctx->PSSetSamplers(0,1,&sampler);
    ctx->Draw(3,0);
    ID3D11ShaderResourceView* empty[]={nullptr,nullptr};ctx->PSSetShaderResources(0,2,empty);ctx->OMSetRenderTargets(0,nullptr,nullptr);
    return S_OK;
}
static_assert(sizeof(Parameters)==64,"HLSL constant-buffer layout");
}
