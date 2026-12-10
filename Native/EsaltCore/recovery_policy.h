#pragma once
#include <windows.h>
#include <dxgi.h>
inline bool recoverableCapture(HRESULT hr) noexcept {
    switch(hr) {
    case DXGI_ERROR_ACCESS_LOST:
    case DXGI_ERROR_DEVICE_REMOVED:
    case DXGI_ERROR_DEVICE_RESET:
    case DXGI_ERROR_SESSION_DISCONNECTED:
    case DXGI_ERROR_NOT_CURRENTLY_AVAILABLE:
    case DXGI_ERROR_UNSUPPORTED:
    case DXGI_ERROR_ACCESS_DENIED:
    case E_ACCESSDENIED:
        return true;
    default: return false;
    }
}
