#pragma once
#include <stdint.h>

#ifdef WEBRTCCORE_EXPORTS
#define WEBRTC_API __declspec(dllexport)
#else
#define WEBRTC_API __declspec(dllimport)
#endif

#ifdef __cplusplus
extern "C" {
#endif

typedef void* PCTWebRtcHandle;

typedef void (*PCTOnSdpCallback)(const char* type, const char* sdp, void* userData);
typedef void (*PCTOnIceCandidateCallback)(const char* candidate, const char* mid, void* userData);
typedef void (*PCTOnStateCallback)(int32_t state, void* userData); // 0=new,1=connecting,2=connected,3=disconnected,4=failed,5=closed
typedef void (*PCTOnDataCallback)(const uint8_t* data, uint32_t size, int32_t isBinary, void* userData);
typedef void (*PCTOnKeyframeRequestCallback)(void* userData);

typedef struct PCTWebRtcCallbacks {
    PCTOnSdpCallback             onLocalDescription;
    PCTOnIceCandidateCallback    onLocalCandidate;
    PCTOnStateCallback           onStateChange;
    PCTOnDataCallback            onInputMessage;
    PCTOnDataCallback            onControlMessage;
    PCTOnKeyframeRequestCallback onKeyframeRequest;
    void*                        userData;
} PCTWebRtcCallbacks;

typedef struct PCTWebRtcStats {
    uint64_t bytesSent;
    uint64_t bytesReceived;
    int32_t  rttMs;
    int32_t  state;
} PCTWebRtcStats;

// Create PeerConnection with optional ICE server URLs (comma-separated, e.g. "stun:stun.l.google.com:19302").
WEBRTC_API PCTWebRtcHandle pct_webrtc_create(const char* iceServersCsv, const PCTWebRtcCallbacks* callbacks);

// Add H.264 SendOnly video track + `input` & `control` DataChannels and trigger SDP offer creation.
WEBRTC_API int32_t pct_webrtc_start_offer(PCTWebRtcHandle handle);

// Apply remote SDP answer (from mobile client).
WEBRTC_API int32_t pct_webrtc_set_remote_answer(PCTWebRtcHandle handle, const char* sdp);

// Add remote trickle ICE candidate.
WEBRTC_API int32_t pct_webrtc_add_remote_candidate(PCTWebRtcHandle handle, const char* candidate, const char* mid);

// Push one Annex-B H.264 access unit (NALUs separated by 00 00 00 01 or 00 00 01).
WEBRTC_API int32_t pct_webrtc_send_h264(PCTWebRtcHandle handle, const uint8_t* data, uint32_t size, int64_t timestampUs);

// Send UTF-8 JSON message over `control` DataChannel.
WEBRTC_API int32_t pct_webrtc_send_control(PCTWebRtcHandle handle, const char* jsonUtf8);

// Read basic session stats for ABR / HUD.
WEBRTC_API int32_t pct_webrtc_get_stats(PCTWebRtcHandle handle, PCTWebRtcStats* outStats);

// Close and destroy PeerConnection.
WEBRTC_API void pct_webrtc_destroy(PCTWebRtcHandle handle);

#ifdef __cplusplus
}
#endif
