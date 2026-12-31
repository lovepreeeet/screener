#pragma once
#include <stdint.h>

#ifdef ENCODERCORE_EXPORTS
#define ENCODER_API __declspec(dllexport)
#else
#define ENCODER_API __declspec(dllimport)
#endif

#ifdef __cplusplus
extern "C" {
#endif

typedef enum PCTEncoderBackend {
    PCT_ENC_UNKNOWN  = 0,
    PCT_ENC_NVENC    = 1,
    PCT_ENC_QSV      = 2,
    PCT_ENC_AMF      = 3,
    PCT_ENC_MF_HW    = 4,
    PCT_ENC_MF_SW    = 5
} PCTEncoderBackend;

typedef struct PCTEncoderConfig {
    uint32_t width;
    uint32_t height;
    uint32_t fps;
    uint32_t bitrateKbps;
    uint32_t gopFrames;      // Keyframe interval (0 = auto e.g. fps * 2)
    int32_t  preferHardware; // 1 = hardware first (NVENC/QSV/AMF), fallback to software MFT
} PCTEncoderConfig;

typedef struct PCTEncodedPacket {
    const uint8_t* data;     // Annex-B H.264 bitstream (valid until next encode/destroy)
    uint32_t       size;
    int64_t        timestampUs;
    int32_t        isKeyframe;
} PCTEncodedPacket;

typedef void* PCTEncoderHandle;

// Create H.264 encoder using Windows Media Foundation MFT (prefers hardware NVENC/QSV/AMF).
ENCODER_API PCTEncoderHandle pct_encoder_create(const PCTEncoderConfig* config);

// Query which backend was selected (PCTEncoderBackend enum).
ENCODER_API int32_t pct_encoder_get_backend(PCTEncoderHandle handle);

// Encode one BGRA8 frame (converts to NV12 internally, outputs Annex-B H.264).
// Returns:
//   0 = packet ready in outPacket
//   1 = encoder buffering (no output yet)
//  <0 = error
ENCODER_API int32_t pct_encoder_encode_bgra(
    PCTEncoderHandle handle,
    const uint8_t*   bgraData,
    uint32_t         strideBytes,
    uint32_t         srcWidth,
    uint32_t         srcHeight,
    int64_t          timestampUs,
    PCTEncodedPacket* outPacket
);

// Dynamically update bitrate (for ABR loop).
ENCODER_API int32_t pct_encoder_set_bitrate(PCTEncoderHandle handle, uint32_t bitrateKbps);

// Request immediate IDR keyframe on next encoded frame (e.g., RTCP PLI / new client).
ENCODER_API void pct_encoder_request_keyframe(PCTEncoderHandle handle);

// Release encoder resources.
ENCODER_API void pct_encoder_destroy(PCTEncoderHandle handle);

#ifdef __cplusplus
}
#endif
