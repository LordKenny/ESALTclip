#include "recovery_policy.h"
int main(){
    if(!recoverableCapture(DXGI_ERROR_ACCESS_LOST)||!recoverableCapture(DXGI_ERROR_DEVICE_REMOVED)||
       !recoverableCapture(DXGI_ERROR_DEVICE_RESET)||!recoverableCapture(E_ACCESSDENIED)||
       !recoverableCapture(DXGI_ERROR_SESSION_DISCONNECTED)||!recoverableCapture(DXGI_ERROR_NOT_CURRENTLY_AVAILABLE))return 1;
    if(recoverableCapture(E_INVALIDARG)||recoverableCapture(E_OUTOFMEMORY)||recoverableCapture(S_OK))return 2;
    return 0;
}
