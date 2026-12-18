#pragma once
#include <d3d11.h>
#include <wrl/client.h>
namespace esalt::edit {
// UV-space translation, rotation in radians, alpha and impact flash.
struct Parameters {
    float shiftX=0,shiftY=0,rotation=0,zoom=1;
    float opacity=1,flash=0,maskNoise=.025f,maskEdge=.12f;
    float worldOpacity=0,blur=0,chroma=0,contrast=1;
    float saturation=1,vignette=0,tint=0,pad=0;
};
class Compositor {
    Microsoft::WRL::ComPtr<ID3D11VertexShader> vs_;
    Microsoft::WRL::ComPtr<ID3D11PixelShader> ps_;
    Microsoft::WRL::ComPtr<ID3D11Buffer> constants_;
    Microsoft::WRL::ComPtr<ID3D11SamplerState> sampler_;
    Microsoft::WRL::ComPtr<ID3D11RasterizerState> raster_;
    Microsoft::WRL::ComPtr<ID3D11DepthStencilState> depth_;
    Microsoft::WRL::ComPtr<ID3D11BlendState> blend_;
public:
    HRESULT initialize(ID3D11Device* device);
    // Source is gameplay with viewmodel. Background is matched gameplay without viewmodel.
    // maskNoise < 0 selects opaque full-frame composition. Output must be a distinct texture. Difference produces a heuristic mask, not recovered true alpha.
    HRESULT render(ID3D11DeviceContext* context,ID3D11ShaderResourceView* source,
        ID3D11ShaderResourceView* background,ID3D11RenderTargetView* target,
        unsigned width,unsigned height,const Parameters& parameters);
};
}
