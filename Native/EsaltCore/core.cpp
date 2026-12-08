#include "core.h"
#include "nvenc.h"
#include <windows.h>
#include <d3d11.h>
#include <dxgi1_2.h>
#include <wrl/client.h>
#include <memory>
#include <new>
using Microsoft::WRL::ComPtr;
namespace {
struct Session {
    ComPtr<ID3D11Device> device;
    ComPtr<ID3D11DeviceContext> context;
    ComPtr<IDXGIOutputDuplication> duplication;
    ComPtr<ID3D11Texture2D> texture;
    EsaltStats stats{};
    std::unique_ptr<Nvenc> encoder;
};
struct FrameGuard {
    IDXGIOutputDuplication* duplication;
    ~FrameGuard() { if (duplication) duplication->ReleaseFrame(); }
};
}
uint32_t esalt_abi_version() { return 3; }
int32_t esalt_create(uint32_t adapter, uint32_t output, void** handle) {
    if (!handle) return E_POINTER;
    *handle = nullptr;
    auto session = std::unique_ptr<Session>(new(std::nothrow) Session);
    if (!session) return E_OUTOFMEMORY;
    ComPtr<IDXGIFactory1> factory;
    HRESULT hr = CreateDXGIFactory1(IID_PPV_ARGS(&factory));
    if (FAILED(hr)) return hr;
    ComPtr<IDXGIAdapter1> gpu;
    if (FAILED(hr = factory->EnumAdapters1(adapter, &gpu))) return hr;
    ComPtr<IDXGIOutput> display;
    if (FAILED(hr = gpu->EnumOutputs(output, &display))) return hr;
    ComPtr<IDXGIOutput1> display1;
    if (FAILED(hr = display.As(&display1))) return hr;
    if (FAILED(hr = D3D11CreateDevice(gpu.Get(), D3D_DRIVER_TYPE_UNKNOWN, nullptr,
        D3D11_CREATE_DEVICE_BGRA_SUPPORT, nullptr, 0, D3D11_SDK_VERSION,
        &session->device, nullptr, &session->context))) return hr;
    if (FAILED(hr = display1->DuplicateOutput(session->device.Get(), &session->duplication))) return hr;
    *handle = session.release();
    return S_OK;
}
int32_t esalt_poll(void* handle, uint32_t timeout_ms, EsaltStats* stats) {
    if (!handle || !stats) return E_POINTER;
    auto& s = *static_cast<Session*>(handle);
    DXGI_OUTDUPL_FRAME_INFO info{};
    ComPtr<IDXGIResource> resource;
    HRESULT hr = s.duplication->AcquireNextFrame(timeout_ms > 1000 ? 1000 : timeout_ms, &info, &resource);
    if (hr == DXGI_ERROR_WAIT_TIMEOUT) {
        ++s.stats.timeouts; *stats = s.stats; return S_FALSE;
    }
    if (FAILED(hr)) { ++s.stats.errors; *stats = s.stats; return hr; }
    FrameGuard guard{s.duplication.Get()};
    ++s.stats.acquired;
    s.stats.accumulated += info.AccumulatedFrames;
    // Cursor-only notifications do not require a desktop texture copy.
    if (info.LastPresentTime.QuadPart != 0 || !s.texture) {
        ComPtr<ID3D11Texture2D> source;
        if (FAILED(hr = resource.As(&source))) { ++s.stats.errors; *stats = s.stats; return hr; }
        D3D11_TEXTURE2D_DESC desc{};
        source->GetDesc(&desc);
        if (!s.texture || s.stats.width != desc.Width || s.stats.height != desc.Height) {
            if (s.encoder) { ++s.stats.errors; *stats=s.stats; return DXGI_ERROR_ACCESS_LOST; }
            desc.Usage = D3D11_USAGE_DEFAULT;
            desc.BindFlags = 0;
            desc.CPUAccessFlags = 0;
            desc.MiscFlags = 0;
            ComPtr<ID3D11Texture2D> next;
            if (FAILED(hr = s.device->CreateTexture2D(&desc, nullptr, &next))) {
                ++s.stats.errors; *stats = s.stats; return hr;
            }
            s.texture = next;
            s.stats.width = desc.Width; s.stats.height = desc.Height;
        }
        s.context->CopyResource(s.texture.Get(), source.Get());
        ++s.stats.updated;
    }
    *stats = s.stats;
    return S_OK;
}
void esalt_destroy(void* handle) { delete static_cast<Session*>(handle); }

int32_t esalt_nvenc_start(void* handle, uint32_t fps, uint32_t qp) {
    if (!handle || fps < 1 || fps > 144 || qp > 51) return E_INVALIDARG;
    auto& s=*static_cast<Session*>(handle);
    if (!s.texture || s.encoder) return E_UNEXPECTED;
    auto encoder=std::unique_ptr<Nvenc>(new(std::nothrow) Nvenc);
    if (!encoder) return E_OUTOFMEMORY;
    auto hr=encoder->start(s.device.Get(),s.texture.Get(),s.stats.width,s.stats.height,fps,qp);
    if(hr<0) return hr;
    s.encoder=std::move(encoder);
    return S_OK;
}
int32_t esalt_nvenc_frame(void* handle, uint64_t frame, EsaltPacketCallback callback, void* user) {
    if (!handle || !callback) return E_INVALIDARG;
    auto& s=*static_cast<Session*>(handle);
    if (!s.encoder) return E_UNEXPECTED;
    return s.encoder->encode(frame,callback,user);
}
void esalt_nvenc_stop(void* handle) {
    if(handle) static_cast<Session*>(handle)->encoder.reset();
}
