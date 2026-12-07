#include "nvenc.h"
namespace {
int32_t result(NVENCSTATUS status) {
    return status==NV_ENC_SUCCESS ? S_OK : static_cast<int32_t>(0x8004E000u | static_cast<uint32_t>(status));
}
}
Nvenc::~Nvenc() {
    if(session_) {
        if(output_) api_.nvEncDestroyBitstreamBuffer(session_,output_);
        if(resource_) api_.nvEncUnregisterResource(session_,resource_);
        api_.nvEncDestroyEncoder(session_);
    }
    if(module_) FreeLibrary(module_);
}
int32_t Nvenc::start(ID3D11Device* device,ID3D11Texture2D* texture,uint32_t w,uint32_t h,uint32_t fps,uint32_t qp) {
    D3D11_TEXTURE2D_DESC desc{};
    texture->GetDesc(&desc);
    if(desc.Format!=DXGI_FORMAT_B8G8R8A8_UNORM || (w&1) || (h&1)) return E_INVALIDARG;
    module_=LoadLibraryExW(L"nvEncodeAPI64.dll",nullptr,LOAD_LIBRARY_SEARCH_SYSTEM32);
    if(!module_) return HRESULT_FROM_WIN32(GetLastError());
    using Create=NVENCSTATUS (NVENCAPI*)(NV_ENCODE_API_FUNCTION_LIST*);
    using MaxVersion=NVENCSTATUS (NVENCAPI*)(uint32_t*);
    auto create=reinterpret_cast<Create>(GetProcAddress(module_,"NvEncodeAPICreateInstance"));
    auto maxVersion=reinterpret_cast<MaxVersion>(GetProcAddress(module_,"NvEncodeAPIGetMaxSupportedVersion"));
    if(!create || !maxVersion) return E_NOINTERFACE;
    uint32_t max{};
    auto st=maxVersion(&max);
    if(st!=NV_ENC_SUCCESS) return result(st);
    if(max < ((NVENCAPI_MAJOR_VERSION<<4)|NVENCAPI_MINOR_VERSION)) return HRESULT_FROM_WIN32(ERROR_OLD_WIN_VERSION);
    api_.version=NV_ENCODE_API_FUNCTION_LIST_VER;
    if((st=create(&api_))!=NV_ENC_SUCCESS) return result(st);
    NV_ENC_OPEN_ENCODE_SESSION_EX_PARAMS open{};
    open.version=NV_ENC_OPEN_ENCODE_SESSION_EX_PARAMS_VER;
    open.device=device; open.deviceType=NV_ENC_DEVICE_TYPE_DIRECTX; open.apiVersion=NVENCAPI_VERSION;
    if((st=api_.nvEncOpenEncodeSessionEx(&open,&session_))!=NV_ENC_SUCCESS) { session_=nullptr; return result(st); }
    NV_ENC_PRESET_CONFIG preset{};
    preset.version=NV_ENC_PRESET_CONFIG_VER; preset.presetCfg.version=NV_ENC_CONFIG_VER;
    if((st=api_.nvEncGetEncodePresetConfigEx(session_,NV_ENC_CODEC_H264_GUID,NV_ENC_PRESET_P1_GUID,
        NV_ENC_TUNING_INFO_LOW_LATENCY,&preset))!=NV_ENC_SUCCESS) return result(st);
    auto& cfg=preset.presetCfg;
    cfg.gopLength=fps*2; cfg.frameIntervalP=1;
    cfg.rcParams.rateControlMode=NV_ENC_PARAMS_RC_CONSTQP;
    cfg.rcParams.constQP.qpInterP=qp; cfg.rcParams.constQP.qpInterB=qp; cfg.rcParams.constQP.qpIntra=qp;
    cfg.rcParams.enableLookahead=0; cfg.rcParams.zeroReorderDelay=1;
    cfg.rcParams.multiPass=NV_ENC_MULTI_PASS_DISABLED;
    cfg.encodeCodecConfig.h264Config.idrPeriod=fps*2;
    cfg.encodeCodecConfig.h264Config.repeatSPSPPS=1;
    NV_ENC_INITIALIZE_PARAMS init{};
    init.version=NV_ENC_INITIALIZE_PARAMS_VER; init.encodeGUID=NV_ENC_CODEC_H264_GUID; init.presetGUID=NV_ENC_PRESET_P1_GUID;
    init.encodeWidth=w; init.encodeHeight=h; init.darWidth=w; init.darHeight=h;
    init.frameRateNum=fps; init.frameRateDen=1; init.enablePTD=1; init.enableEncodeAsync=0;
    init.tuningInfo=NV_ENC_TUNING_INFO_LOW_LATENCY; init.encodeConfig=&cfg; init.bufferFormat=NV_ENC_BUFFER_FORMAT_ARGB;
    if((st=api_.nvEncInitializeEncoder(session_,&init))!=NV_ENC_SUCCESS) return result(st);
    NV_ENC_REGISTER_RESOURCE reg{};
    reg.version=NV_ENC_REGISTER_RESOURCE_VER; reg.resourceType=NV_ENC_INPUT_RESOURCE_TYPE_DIRECTX;
    reg.resourceToRegister=texture; reg.width=w; reg.height=h; reg.bufferFormat=NV_ENC_BUFFER_FORMAT_ARGB;
    reg.bufferUsage=NV_ENC_INPUT_IMAGE;
    if((st=api_.nvEncRegisterResource(session_,&reg))!=NV_ENC_SUCCESS) return result(st);
    resource_=reg.registeredResource;
    NV_ENC_CREATE_BITSTREAM_BUFFER out{}; out.version=NV_ENC_CREATE_BITSTREAM_BUFFER_VER;
    if((st=api_.nvEncCreateBitstreamBuffer(session_,&out))!=NV_ENC_SUCCESS) return result(st);
    output_=out.bitstreamBuffer; width_=w; height_=h; fps_=fps;
    return S_OK;
}
int32_t Nvenc::encode(uint64_t frame,EsaltPacketCallback callback,void* user) {
    if(failed_ || frame!=next_) return E_UNEXPECTED;
    NV_ENC_MAP_INPUT_RESOURCE map{}; map.version=NV_ENC_MAP_INPUT_RESOURCE_VER; map.registeredResource=resource_;
    auto st=api_.nvEncMapInputResource(session_,&map);
    if(st!=NV_ENC_SUCCESS) { failed_=true; return result(st); }
    NV_ENC_PIC_PARAMS pic{};
    pic.version=NV_ENC_PIC_PARAMS_VER; pic.inputWidth=width_; pic.inputHeight=height_;
    pic.inputBuffer=map.mappedResource; pic.outputBitstream=output_; pic.bufferFmt=map.mappedBufferFmt;
    pic.pictureStruct=NV_ENC_PIC_STRUCT_FRAME; pic.inputTimeStamp=frame; pic.inputDuration=1;
    if(frame%(fps_*2)==0) pic.encodePicFlags=NV_ENC_PIC_FLAG_FORCEIDR|NV_ENC_PIC_FLAG_OUTPUT_SPSPPS;
    st=api_.nvEncEncodePicture(session_,&pic);
    int32_t hr=result(st);
    if(st==NV_ENC_SUCCESS) {
        NV_ENC_LOCK_BITSTREAM lock{}; lock.version=NV_ENC_LOCK_BITSTREAM_VER; lock.outputBitstream=output_;
        st=api_.nvEncLockBitstream(session_,&lock);
        hr=result(st);
        if(st==NV_ENC_SUCCESS) {
            hr=callback(static_cast<const uint8_t*>(lock.bitstreamBufferPtr),lock.bitstreamSizeInBytes,
                lock.outputTimeStamp,lock.pictureType==NV_ENC_PIC_TYPE_IDR ? 1u : 0u,user)==0 ? S_OK : E_ABORT;
            auto unlock=api_.nvEncUnlockBitstream(session_,output_);
            if(unlock!=NV_ENC_SUCCESS && hr>=0) hr=result(unlock);
        }
    }
    auto unmap=api_.nvEncUnmapInputResource(session_,map.mappedResource);
    if(unmap!=NV_ENC_SUCCESS && hr>=0) hr=result(unmap);
    if(hr<0) failed_=true; else ++next_;
    return hr;
}
