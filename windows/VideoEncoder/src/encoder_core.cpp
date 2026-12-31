#include "encoder_api.h"

#include <mfapi.h>
#include <mferror.h>
#include <mfidl.h>
#include <mftransform.h>
#include <icodecapi.h>
#include <codecapi.h>
#include <wrl/client.h>

#include <algorithm>
#include <cstring>
#include <string>
#include <vector>

using Microsoft::WRL::ComPtr;

namespace {

int32_t ClassifyBackend(const std::wstring& friendlyName, bool isHw) {
    if (!isHw) return PCT_ENC_MF_SW;
    std::wstring lower = friendlyName;
    for (auto& c : lower) c = static_cast<wchar_t>(towlower(c));
    if (lower.find(L"nvidia") != std::wstring::npos || lower.find(L"nvenc") != std::wstring::npos) return PCT_ENC_NVENC;
    if (lower.find(L"intel") != std::wstring::npos || lower.find(L"quick sync") != std::wstring::npos) return PCT_ENC_QSV;
    if (lower.find(L"amd") != std::wstring::npos || lower.find(L"amf") != std::wstring::npos) return PCT_ENC_AMF;
    return PCT_ENC_MF_HW;
}

// Fast BT.601 BGRA -> NV12 conversion with simple bilinear/nearest scaling when src != dst.
void ConvertBgraToNv12(
    const uint8_t* bgra, uint32_t srcStride, uint32_t srcW, uint32_t srcH,
    uint8_t* nv12, uint32_t dstW, uint32_t dstH
) {
    uint8_t* yPlane = nv12;
    uint8_t* uvPlane = nv12 + static_cast<size_t>(dstW) * dstH;

    for (uint32_t y = 0; y < dstH; ++y) {
        const uint32_t sy = (y * srcH) / dstH;
        const uint8_t* srcRow = bgra + static_cast<size_t>(sy) * srcStride;
        uint8_t* yRow = yPlane + static_cast<size_t>(y) * dstW;
        for (uint32_t x = 0; x < dstW; ++x) {
            const uint32_t sx = (x * srcW) / dstW;
            const uint8_t* px = srcRow + static_cast<size_t>(sx) * 4;
            const int B = px[0], G = px[1], R = px[2];
            int Y = ((66 * R + 129 * G + 25 * B + 128) >> 8) + 16;
            yRow[x] = static_cast<uint8_t>(std::clamp(Y, 16, 235));
        }
    }

    for (uint32_t y = 0; y < dstH; y += 2) {
        const uint32_t sy = (y * srcH) / dstH;
        const uint8_t* srcRow = bgra + static_cast<size_t>(sy) * srcStride;
        uint8_t* uvRow = uvPlane + static_cast<size_t>(y / 2) * dstW;
        for (uint32_t x = 0; x < dstW; x += 2) {
            const uint32_t sx = (x * srcW) / dstW;
            const uint8_t* px = srcRow + static_cast<size_t>(sx) * 4;
            const int B = px[0], G = px[1], R = px[2];
            int U = ((-38 * R - 74 * G + 112 * B + 128) >> 8) + 128;
            int V = ((112 * R - 94 * G - 18 * B + 128) >> 8) + 128;
            uvRow[x]     = static_cast<uint8_t>(std::clamp(U, 16, 240));
            uvRow[x + 1] = static_cast<uint8_t>(std::clamp(V, 16, 240));
        }
    }
}

bool ContainsIdrNal(const uint8_t* data, size_t len) {
    for (size_t i = 0; i + 4 < len; ++i) {
        if (data[i] == 0 && data[i + 1] == 0) {
            size_t headerIdx = 0;
            if (data[i + 2] == 1) headerIdx = i + 3;
            else if (data[i + 2] == 0 && data[i + 3] == 1) headerIdx = i + 4;
            if (headerIdx > 0 && headerIdx < len) {
                uint8_t nalType = data[headerIdx] & 0x1F;
                if (nalType == 5) return true; // IDR slice
            }
        }
    }
    return false;
}

struct EncoderContext {
    PCTEncoderConfig       config{};
    int32_t                backend = PCT_ENC_UNKNOWN;
    ComPtr<IMFTransform>   mft;
    ComPtr<ICodecAPI>      codecApi;
    DWORD                  inputStreamId = 0;
    DWORD                  outputStreamId = 0;
    bool                   mftProvidesSamples = false;
    bool                   mfStarted = false;
    bool                   comInit = false;
    bool                   forceKeyframe = true;
    int64_t                frameIndex = 0;
    std::vector<uint8_t>   nv12Buffer;
    std::vector<uint8_t>   outputBuffer;

    ~EncoderContext() {
        if (mft) {
            mft->ProcessMessage(MFT_MESSAGE_NOTIFY_END_OF_STREAM, 0);
            mft->ProcessMessage(MFT_MESSAGE_COMMAND_FLUSH, 0);
            mft.Reset();
        }
        codecApi.Reset();
        if (mfStarted) MFShutdown();
        if (comInit) CoUninitialize();
    }

    bool InitMft(bool useHardware) {
        MFT_REGISTER_TYPE_INFO outType{};
        outType.guidMajorType = MFMediaType_Video;
        outType.guidSubtype = MFVideoFormat_H264;

        UINT32 flags = useHardware
            ? (MFT_ENUM_FLAG_HARDWARE | MFT_ENUM_FLAG_SORTANDFILTER)
            : (MFT_ENUM_FLAG_SYNCMFT | MFT_ENUM_FLAG_SORTANDFILTER);

        IMFActivate** activates = nullptr;
        UINT32 count = 0;
        HRESULT hr = MFTEnumEx(MFT_CATEGORY_VIDEO_ENCODER, flags, nullptr, &outType, &activates, &count);
        if (FAILED(hr) || count == 0) {
            if (activates) CoTaskMemFree(activates);
            return false;
        }

        bool ok = false;
        for (UINT32 i = 0; i < count && !ok; ++i) {
            LPWSTR nameBuf = nullptr;
            UINT32 nameLen = 0;
            std::wstring name;
            if (SUCCEEDED(activates[i]->GetAllocatedString(MFT_FRIENDLY_NAME_Attribute, &nameBuf, &nameLen))) {
                name = nameBuf;
                CoTaskMemFree(nameBuf);
            }

            ComPtr<IMFTransform> candidate;
            if (FAILED(activates[i]->ActivateObject(IID_PPV_ARGS(&candidate)))) {
                continue;
            }

            ComPtr<IMFAttributes> attrs;
            if (SUCCEEDED(candidate->GetAttributes(&attrs))) {
                attrs->SetUINT32(MF_TRANSFORM_ASYNC_UNLOCK, TRUE);
                attrs->SetUINT32(MF_LOW_LATENCY, TRUE);
            }

            DWORD inIds[1]{}, outIds[1]{};
            if (FAILED(candidate->GetStreamIDs(1, inIds, 1, outIds))) {
                inIds[0] = 0;
                outIds[0] = 0;
            }

            // Configure output H.264 media type FIRST (required by MF encoders)
            ComPtr<IMFMediaType> mfOut;
            MFCreateMediaType(&mfOut);
            mfOut->SetGUID(MF_MT_MAJOR_TYPE, MFMediaType_Video);
            mfOut->SetGUID(MF_MT_SUBTYPE, MFVideoFormat_H264);
            mfOut->SetUINT32(MF_MT_AVG_BITRATE, config.bitrateKbps * 1000);
            mfOut->SetUINT32(MF_MT_INTERLACE_MODE, MFVideoInterlace_Progressive);
            MFSetAttributeSize(mfOut.Get(), MF_MT_FRAME_SIZE, config.width, config.height);
            MFSetAttributeRatio(mfOut.Get(), MF_MT_FRAME_RATE, config.fps, 1);
            MFSetAttributeRatio(mfOut.Get(), MF_MT_PIXEL_ASPECT_RATIO, 1, 1);
            mfOut->SetUINT32(MF_MT_MPEG2_PROFILE, eAVEncH264VProfile_Base);

            if (FAILED(candidate->SetOutputType(outIds[0], mfOut.Get(), 0))) {
                continue;
            }

            // Configure input NV12 media type
            ComPtr<IMFMediaType> mfIn;
            MFCreateMediaType(&mfIn);
            mfIn->SetGUID(MF_MT_MAJOR_TYPE, MFMediaType_Video);
            mfIn->SetGUID(MF_MT_SUBTYPE, MFVideoFormat_NV12);
            mfIn->SetUINT32(MF_MT_INTERLACE_MODE, MFVideoInterlace_Progressive);
            MFSetAttributeSize(mfIn.Get(), MF_MT_FRAME_SIZE, config.width, config.height);
            MFSetAttributeRatio(mfIn.Get(), MF_MT_FRAME_RATE, config.fps, 1);
            MFSetAttributeRatio(mfIn.Get(), MF_MT_PIXEL_ASPECT_RATIO, 1, 1);

            if (FAILED(candidate->SetInputType(inIds[0], mfIn.Get(), 0))) {
                continue;
            }

            // Low-latency codec API knobs (best-effort; not every MFT implements all)
            ComPtr<ICodecAPI> capi;
            if (SUCCEEDED(candidate.As(&capi))) {
                VARIANT v{};
                v.vt = VT_BOOL; v.boolVal = VARIANT_TRUE;
                capi->SetValue(&CODECAPI_AVLowLatencyMode, &v);

                v.vt = VT_UI4; v.ulVal = 0; // No B-frames for minimum latency
                capi->SetValue(&CODECAPI_AVEncMPVDefaultBPictureCount, &v);

                v.vt = VT_UI4; v.ulVal = eAVEncCommonRateControlMode_CBR;
                capi->SetValue(&CODECAPI_AVEncCommonRateControlMode, &v);

                v.vt = VT_UI4; v.ulVal = config.bitrateKbps * 1000;
                capi->SetValue(&CODECAPI_AVEncCommonMeanBitRate, &v);

                v.vt = VT_UI4; v.ulVal = config.gopFrames > 0 ? config.gopFrames : config.fps * 2;
                capi->SetValue(&CODECAPI_AVEncMPVGOPSize, &v);
            }

            MFT_OUTPUT_STREAM_INFO osi{};
            candidate->GetOutputStreamInfo(outIds[0], &osi);
            mftProvidesSamples = (osi.dwFlags & MFT_OUTPUT_STREAM_PROVIDES_SAMPLES) != 0;

            candidate->ProcessMessage(MFT_MESSAGE_COMMAND_FLUSH, 0);
            candidate->ProcessMessage(MFT_MESSAGE_NOTIFY_BEGIN_STREAMING, 0);
            candidate->ProcessMessage(MFT_MESSAGE_NOTIFY_START_OF_STREAM, 0);

            mft = candidate;
            codecApi = capi;
            inputStreamId = inIds[0];
            outputStreamId = outIds[0];
            backend = ClassifyBackend(name, useHardware);
            ok = true;
        }

        for (UINT32 i = 0; i < count; ++i) activates[i]->Release();
        CoTaskMemFree(activates);
        return ok;
    }
};

} // namespace

extern "C" {

ENCODER_API PCTEncoderHandle pct_encoder_create(const PCTEncoderConfig* config) {
    if (!config || config->width < 64 || config->height < 64 || config->fps == 0) {
        return nullptr;
    }
    auto ctx = new EncoderContext();
    ctx->config = *config;
    ctx->config.width &= ~1u;  // NV12 requires even dimensions
    ctx->config.height &= ~1u;
    if (ctx->config.bitrateKbps < 200) ctx->config.bitrateKbps = 4000;

    HRESULT hrCo = CoInitializeEx(nullptr, COINIT_MULTITHREADED);
    ctx->comInit = SUCCEEDED(hrCo);

    if (FAILED(MFStartup(MF_VERSION))) {
        delete ctx;
        return nullptr;
    }
    ctx->mfStarted = true;

    bool ok = false;
    if (ctx->config.preferHardware) {
        ok = ctx->InitMft(true);
    }
    if (!ok) {
        ok = ctx->InitMft(false);
    }
    if (!ok) {
        delete ctx;
        return nullptr;
    }

    ctx->nv12Buffer.resize(static_cast<size_t>(ctx->config.width) * ctx->config.height * 3 / 2);
    return ctx;
}

ENCODER_API int32_t pct_encoder_get_backend(PCTEncoderHandle handle) {
    if (!handle) return PCT_ENC_UNKNOWN;
    return static_cast<EncoderContext*>(handle)->backend;
}

ENCODER_API int32_t pct_encoder_encode_bgra(
    PCTEncoderHandle handle,
    const uint8_t* bgraData,
    uint32_t strideBytes,
    uint32_t srcWidth,
    uint32_t srcHeight,
    int64_t timestampUs,
    PCTEncodedPacket* outPacket
) {
    if (!handle || !bgraData || !outPacket || srcWidth == 0 || srcHeight == 0) return -1;
    auto* ctx = static_cast<EncoderContext*>(handle);
    std::memset(outPacket, 0, sizeof(*outPacket));

    ConvertBgraToNv12(
        bgraData, strideBytes, srcWidth, srcHeight,
        ctx->nv12Buffer.data(), ctx->config.width, ctx->config.height
    );

    if (ctx->forceKeyframe && ctx->codecApi) {
        VARIANT v{};
        v.vt = VT_UI4;
        v.ulVal = 1;
        ctx->codecApi->SetValue(&CODECAPI_AVEncVideoForceKeyFrame, &v);
        ctx->forceKeyframe = false;
    }

    const DWORD nv12Size = static_cast<DWORD>(ctx->nv12Buffer.size());
    ComPtr<IMFMediaBuffer> inBuf;
    HRESULT hr = MFCreateMemoryBuffer(nv12Size, &inBuf);
    if (FAILED(hr)) return static_cast<int32_t>(hr);

    BYTE* dst = nullptr;
    if (FAILED(inBuf->Lock(&dst, nullptr, nullptr))) return -2;
    std::memcpy(dst, ctx->nv12Buffer.data(), nv12Size);
    inBuf->Unlock();
    inBuf->SetCurrentLength(nv12Size);

    ComPtr<IMFSample> inSample;
    MFCreateSample(&inSample);
    inSample->AddBuffer(inBuf.Get());

    const LONGLONG duration100ns = 10000000LL / static_cast<LONGLONG>(ctx->config.fps);
    inSample->SetSampleTime(ctx->frameIndex * duration100ns);
    inSample->SetSampleDuration(duration100ns);
    ctx->frameIndex++;

    hr = ctx->mft->ProcessInput(ctx->inputStreamId, inSample.Get(), 0);
    if (FAILED(hr) && hr != MF_E_NOTACCEPTING) {
        return static_cast<int32_t>(hr);
    }

    MFT_OUTPUT_DATA_BUFFER outData{};
    outData.dwStreamID = ctx->outputStreamId;
    ComPtr<IMFSample> callerSample;
    if (!ctx->mftProvidesSamples) {
        MFT_OUTPUT_STREAM_INFO osi{};
        ctx->mft->GetOutputStreamInfo(ctx->outputStreamId, &osi);
        DWORD allocSize = std::max<DWORD>(osi.cbSize, 1024 * 1024);
        ComPtr<IMFMediaBuffer> outBuf;
        MFCreateMemoryBuffer(allocSize, &outBuf);
        MFCreateSample(&callerSample);
        callerSample->AddBuffer(outBuf.Get());
        outData.pSample = callerSample.Get();
    }

    DWORD status = 0;
    hr = ctx->mft->ProcessOutput(0, 1, &outData, &status);
    if (hr == MF_E_TRANSFORM_NEED_MORE_INPUT) {
        if (outData.pEvents) outData.pEvents->Release();
        return 1;
    }
    if (FAILED(hr)) {
        if (outData.pEvents) outData.pEvents->Release();
        return static_cast<int32_t>(hr);
    }

    IMFSample* resultSample = outData.pSample;
    if (!resultSample) return 1;

    ComPtr<IMFMediaBuffer> contig;
    if (SUCCEEDED(resultSample->ConvertToContiguousBuffer(&contig))) {
        BYTE* ptr = nullptr;
        DWORD len = 0;
        if (SUCCEEDED(contig->Lock(&ptr, nullptr, &len)) && len > 0) {
            ctx->outputBuffer.assign(ptr, ptr + len);
            contig->Unlock();
            outPacket->data = ctx->outputBuffer.data();
            outPacket->size = static_cast<uint32_t>(ctx->outputBuffer.size());
            outPacket->timestampUs = timestampUs;
            outPacket->isKeyframe = ContainsIdrNal(ctx->outputBuffer.data(), ctx->outputBuffer.size()) ? 1 : 0;
        }
    }

    if (ctx->mftProvidesSamples && resultSample) {
        resultSample->Release();
    }
    if (outData.pEvents) outData.pEvents->Release();

    return outPacket->size > 0 ? 0 : 1;
}

ENCODER_API int32_t pct_encoder_set_bitrate(PCTEncoderHandle handle, uint32_t bitrateKbps) {
    if (!handle || bitrateKbps < 200) return -1;
    auto* ctx = static_cast<EncoderContext*>(handle);
    ctx->config.bitrateKbps = bitrateKbps;
    if (!ctx->codecApi) return 1;
    VARIANT v{};
    v.vt = VT_UI4;
    v.ulVal = bitrateKbps * 1000;
    return SUCCEEDED(ctx->codecApi->SetValue(&CODECAPI_AVEncCommonMeanBitRate, &v)) ? 0 : -2;
}

ENCODER_API void pct_encoder_request_keyframe(PCTEncoderHandle handle) {
    if (!handle) return;
    static_cast<EncoderContext*>(handle)->forceKeyframe = true;
}

ENCODER_API void pct_encoder_destroy(PCTEncoderHandle handle) {
    if (!handle) return;
    delete static_cast<EncoderContext*>(handle);
}

} // extern "C"
