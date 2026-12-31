#include "capture_api.h"

#include <d3d11.h>
#include <dxgi1_2.h>
#include <wrl/client.h>

#include <algorithm>
#include <chrono>
#include <cstring>
#include <vector>

using Microsoft::WRL::ComPtr;

namespace {

int64_t NowMicros() {
    using namespace std::chrono;
    return duration_cast<microseconds>(steady_clock::now().time_since_epoch()).count();
}

struct OutputRef {
    ComPtr<IDXGIAdapter1> adapter;
    ComPtr<IDXGIOutput>   output;
    PCTMonitorInfo        info{};
};

std::vector<OutputRef> CollectOutputs() {
    std::vector<OutputRef> results;
    ComPtr<IDXGIFactory1> factory;
    if (FAILED(CreateDXGIFactory1(IID_PPV_ARGS(&factory)))) {
        return results;
    }

    uint32_t globalIndex = 0;
    for (UINT a = 0;; ++a) {
        ComPtr<IDXGIAdapter1> adapter;
        if (factory->EnumAdapters1(a, &adapter) == DXGI_ERROR_NOT_FOUND) break;

        for (UINT o = 0;; ++o) {
            ComPtr<IDXGIOutput> output;
            if (adapter->EnumOutputs(o, &output) == DXGI_ERROR_NOT_FOUND) break;

            DXGI_OUTPUT_DESC desc{};
            if (FAILED(output->GetDesc(&desc)) || !desc.AttachedToDesktop) continue;

            OutputRef ref;
            ref.adapter = adapter;
            ref.output = output;
            ref.info.index = globalIndex++;
            ref.info.adapterIndex = a;
            ref.info.outputIndex = o;
            ref.info.left = desc.DesktopCoordinates.left;
            ref.info.top = desc.DesktopCoordinates.top;
            ref.info.width = desc.DesktopCoordinates.right - desc.DesktopCoordinates.left;
            ref.info.height = desc.DesktopCoordinates.bottom - desc.DesktopCoordinates.top;
            ref.info.isPrimary = (ref.info.left == 0 && ref.info.top == 0) ? 1 : 0;
            ref.info.refreshRate = 60;

            DEVMODEW dm{};
            dm.dmSize = sizeof(dm);
            if (EnumDisplaySettingsW(desc.DeviceName, ENUM_CURRENT_SETTINGS, &dm) && dm.dmDisplayFrequency > 0) {
                ref.info.refreshRate = static_cast<int32_t>(dm.dmDisplayFrequency);
            }

            wcsncpy_s(ref.info.deviceName, desc.DeviceName, _TRUNCATE);
            results.push_back(std::move(ref));
        }
    }
    return results;
}

struct CaptureContext {
    ComPtr<ID3D11Device>           device;
    ComPtr<ID3D11DeviceContext>    context;
    ComPtr<IDXGIOutputDuplication> duplication;
    ComPtr<ID3D11Texture2D>        gpuCopy;
    ComPtr<ID3D11Texture2D>        staging;
    std::vector<uint8_t>           cpuBuffer;
    std::vector<uint8_t>           metadataBuffer;
    uint32_t                       width = 0;
    uint32_t                       height = 0;
    int32_t                        copyToCpu = 1;
    bool                           hasFrame = false;

    bool EnsureTextures(uint32_t w, uint32_t h) {
        if (gpuCopy && width == w && height == h && (!copyToCpu || staging)) {
            return true;
        }
        width = w;
        height = h;
        gpuCopy.Reset();
        staging.Reset();

        D3D11_TEXTURE2D_DESC gpuDesc{};
        gpuDesc.Width = w;
        gpuDesc.Height = h;
        gpuDesc.MipLevels = 1;
        gpuDesc.ArraySize = 1;
        gpuDesc.Format = DXGI_FORMAT_B8G8R8A8_UNORM;
        gpuDesc.SampleDesc.Count = 1;
        gpuDesc.Usage = D3D11_USAGE_DEFAULT;
        gpuDesc.BindFlags = D3D11_BIND_SHADER_RESOURCE | D3D11_BIND_RENDER_TARGET;
        if (FAILED(device->CreateTexture2D(&gpuDesc, nullptr, &gpuCopy))) {
            return false;
        }

        if (copyToCpu) {
            D3D11_TEXTURE2D_DESC stageDesc = gpuDesc;
            stageDesc.Usage = D3D11_USAGE_STAGING;
            stageDesc.BindFlags = 0;
            stageDesc.CPUAccessFlags = D3D11_CPU_ACCESS_READ;
            if (FAILED(device->CreateTexture2D(&stageDesc, nullptr, &staging))) {
                return false;
            }
            cpuBuffer.resize(static_cast<size_t>(w) * static_cast<size_t>(h) * 4);
        }
        return true;
    }
};

} // namespace

extern "C" {

CAPTURE_API int32_t pct_capture_enum_monitors(PCTMonitorInfo* outList, int32_t maxCount) {
    auto outputs = CollectOutputs();
    if (!outList || maxCount <= 0) {
        return static_cast<int32_t>(outputs.size());
    }
    const int32_t count = std::min(maxCount, static_cast<int32_t>(outputs.size()));
    for (int32_t i = 0; i < count; ++i) {
        outList[i] = outputs[i].info;
    }
    return count;
}

CAPTURE_API PCTCaptureHandle pct_capture_create(uint32_t monitorIndex, int32_t copyToCpu) {
    auto outputs = CollectOutputs();
    if (monitorIndex >= outputs.size()) {
        return nullptr;
    }
    auto& ref = outputs[monitorIndex];

    auto ctx = new CaptureContext();
    ctx->copyToCpu = copyToCpu;

    D3D_FEATURE_LEVEL featureLevels[] = { D3D_FEATURE_LEVEL_11_1, D3D_FEATURE_LEVEL_11_0 };
    D3D_FEATURE_LEVEL chosen = D3D_FEATURE_LEVEL_11_0;
    UINT flags = D3D11_CREATE_DEVICE_BGRA_SUPPORT;

    // Must create D3D11 device on the exact adapter owning the target output.
    HRESULT hr = D3D11CreateDevice(
        ref.adapter.Get(),
        D3D_DRIVER_TYPE_UNKNOWN,
        nullptr,
        flags,
        featureLevels,
        static_cast<UINT>(sizeof(featureLevels) / sizeof(featureLevels[0])),
        D3D11_SDK_VERSION,
        &ctx->device,
        &chosen,
        &ctx->context
    );
    if (FAILED(hr)) {
        delete ctx;
        return nullptr;
    }

    ComPtr<IDXGIOutput1> output1;
    if (FAILED(ref.output.As(&output1))) {
        delete ctx;
        return nullptr;
    }

    hr = output1->DuplicateOutput(ctx->device.Get(), &ctx->duplication);
    if (FAILED(hr)) {
        delete ctx;
        return nullptr;
    }

    ctx->EnsureTextures(static_cast<uint32_t>(ref.info.width), static_cast<uint32_t>(ref.info.height));
    return ctx;
}

CAPTURE_API int32_t pct_capture_acquire(PCTCaptureHandle handle, uint32_t timeoutMs, PCTCapturedFrame* outFrame) {
    if (!handle || !outFrame) return -1;
    auto* ctx = static_cast<CaptureContext*>(handle);
    std::memset(outFrame, 0, sizeof(*outFrame));

    DXGI_OUTDUPL_FRAME_INFO frameInfo{};
    ComPtr<IDXGIResource> desktopResource;
    HRESULT hr = ctx->duplication->AcquireNextFrame(timeoutMs, &frameInfo, &desktopResource);
    if (hr == DXGI_ERROR_WAIT_TIMEOUT) {
        return 1;
    }
    if (hr == DXGI_ERROR_ACCESS_LOST || hr == DXGI_ERROR_INVALID_CALL) {
        return 2;
    }
    if (FAILED(hr)) {
        return static_cast<int32_t>(hr);
    }

    int32_t result = 0;
    ComPtr<ID3D11Texture2D> acquiredTex;
    hr = desktopResource.As(&acquiredTex);
    if (SUCCEEDED(hr)) {
        D3D11_TEXTURE2D_DESC desc{};
        acquiredTex->GetDesc(&desc);

        if (!ctx->EnsureTextures(desc.Width, desc.Height)) {
            result = -2;
        } else {
            // Check dirty rects for true idle skipping
            UINT metaSize = frameInfo.TotalMetadataBufferSize;
            int32_t dirtyRectCount = 0;
            if (metaSize > 0) {
                if (ctx->metadataBuffer.size() < metaSize) {
                    ctx->metadataBuffer.resize(metaSize);
                }
                UINT dirtyBytes = 0;
                if (SUCCEEDED(ctx->duplication->GetFrameDirtyRects(
                        metaSize,
                        reinterpret_cast<RECT*>(ctx->metadataBuffer.data()),
                        &dirtyBytes))) {
                    dirtyRectCount = static_cast<int32_t>(dirtyBytes / sizeof(RECT));
                }
            }

            const bool isNew = (!ctx->hasFrame) || (dirtyRectCount > 0) || (frameInfo.LastPresentTime.QuadPart != 0);
            if (isNew) {
                ctx->context->CopyResource(ctx->gpuCopy.Get(), acquiredTex.Get());
                ctx->hasFrame = true;

                if (ctx->copyToCpu && ctx->staging) {
                    ctx->context->CopyResource(ctx->staging.Get(), ctx->gpuCopy.Get());
                    D3D11_MAPPED_SUBRESOURCE mapped{};
                    if (SUCCEEDED(ctx->context->Map(ctx->staging.Get(), 0, D3D11_MAP_READ, 0, &mapped))) {
                        const uint32_t rowBytes = desc.Width * 4;
                        uint8_t* dst = ctx->cpuBuffer.data();
                        const uint8_t* src = static_cast<const uint8_t*>(mapped.pData);
                        for (uint32_t y = 0; y < desc.Height; ++y) {
                            std::memcpy(dst + y * rowBytes, src + y * mapped.RowPitch, rowBytes);
                        }
                        ctx->context->Unmap(ctx->staging.Get(), 0);
                        outFrame->bgraData = ctx->cpuBuffer.data();
                        outFrame->strideBytes = rowBytes;
                    }
                }
            }

            outFrame->width = desc.Width;
            outFrame->height = desc.Height;
            outFrame->timestampUs = NowMicros();
            outFrame->dirtyRectCount = dirtyRectCount;
            outFrame->isNewFrame = isNew ? 1 : 0;
            outFrame->d3dTexture = ctx->gpuCopy.Get();
        }
    } else {
        result = static_cast<int32_t>(hr);
    }

    ctx->duplication->ReleaseFrame();
    return result;
}

CAPTURE_API void* pct_capture_get_d3d_device(PCTCaptureHandle handle) {
    if (!handle) return nullptr;
    return static_cast<CaptureContext*>(handle)->device.Get();
}

CAPTURE_API void pct_capture_destroy(PCTCaptureHandle handle) {
    if (!handle) return;
    delete static_cast<CaptureContext*>(handle);
}

} // extern "C"
