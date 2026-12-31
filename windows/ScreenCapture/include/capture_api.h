#pragma once
#include <stdint.h>

#ifdef CAPTURECORE_EXPORTS
#define CAPTURE_API __declspec(dllexport)
#else
#define CAPTURE_API __declspec(dllimport)
#endif

#ifdef __cplusplus
extern "C" {
#endif

typedef struct PCTMonitorInfo {
    uint32_t index;
    uint32_t adapterIndex;
    uint32_t outputIndex;
    int32_t  left;
    int32_t  top;
    int32_t  width;
    int32_t  height;
    int32_t  isPrimary;
    int32_t  refreshRate;
    wchar_t  deviceName[32];
} PCTMonitorInfo;

typedef struct PCTCapturedFrame {
    const uint8_t* bgraData;     // Non-null when CPU staging copy requested (always filled for safe interop v1)
    uint32_t       strideBytes;
    uint32_t       width;
    uint32_t       height;
    int64_t        timestampUs;
    int32_t        dirtyRectCount;
    int32_t        isNewFrame;
    void*          d3dTexture;   // ID3D11Texture2D* (BGRA8 GPU texture, valid until next acquire/destroy)
} PCTCapturedFrame;

typedef void* PCTCaptureHandle;

// Enumerate all active DXGI outputs across all GPU adapters (physical & virtual IddCx monitors).
CAPTURE_API int32_t pct_capture_enum_monitors(PCTMonitorInfo* outList, int32_t maxCount);

// Create capture session targeting the monitor at `monitorIndex` (from pct_capture_enum_monitors).
// Returns opaque handle or nullptr on failure.
CAPTURE_API PCTCaptureHandle pct_capture_create(uint32_t monitorIndex, int32_t copyToCpu);

// Acquire next frame. Returns:
//   0 = success (check outFrame->isNewFrame)
//   1 = timeout (no screen change)
//   2 = access lost (monitor topology/mode changed; caller should recreate or let internal retry handle it)
//  <0 = fatal error HRESULT-like code
CAPTURE_API int32_t pct_capture_acquire(PCTCaptureHandle handle, uint32_t timeoutMs, PCTCapturedFrame* outFrame);

// Get the underlying ID3D11Device* owned by this capture session (for sharing with D3D11/MF encoder).
CAPTURE_API void* pct_capture_get_d3d_device(PCTCaptureHandle handle);

// Release capture resources.
CAPTURE_API void pct_capture_destroy(PCTCaptureHandle handle);

#ifdef __cplusplus
}
#endif
