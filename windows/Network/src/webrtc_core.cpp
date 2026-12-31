#include "webrtc_api.h"

#include <rtc/rtc.hpp>

#include <atomic>
#include <chrono>
#include <cstring>
#include <memory>
#include <mutex>
#include <sstream>
#include <string>
#include <vector>

namespace {

int32_t MapState(rtc::PeerConnection::State s) {
    switch (s) {
        case rtc::PeerConnection::State::New:          return 0;
        case rtc::PeerConnection::State::Connecting:   return 1;
        case rtc::PeerConnection::State::Connected:    return 2;
        case rtc::PeerConnection::State::Disconnected: return 3;
        case rtc::PeerConnection::State::Failed:       return 4;
        case rtc::PeerConnection::State::Closed:       return 5;
        default:                                       return 0;
    }
}

std::vector<std::string> SplitCsv(const char* csv) {
    std::vector<std::string> items;
    if (!csv || !*csv) return items;
    std::stringstream ss(csv);
    std::string token;
    while (std::getline(ss, token, ',')) {
        auto start = token.find_first_not_of(" \t\r\n");
        auto end = token.find_last_not_of(" \t\r\n");
        if (start != std::string::npos && end != std::string::npos) {
            items.push_back(token.substr(start, end - start + 1));
        }
    }
    return items;
}

struct WebRtcContext {
    PCTWebRtcCallbacks                      cb{};
    std::shared_ptr<rtc::PeerConnection>    pc;
    std::shared_ptr<rtc::Track>             videoTrack;
    std::shared_ptr<rtc::DataChannel>       inputDc;
    std::shared_ptr<rtc::DataChannel>       controlDc;
    std::shared_ptr<rtc::RtpPacketizationConfig> rtpConfig;
    std::mutex                              sendMutex;
    std::atomic<int32_t>                    state{0};
    std::atomic<uint64_t>                   bytesSent{0};
    std::atomic<uint64_t>                   bytesReceived{0};
};

} // namespace

extern "C" {

WEBRTC_API PCTWebRtcHandle pct_webrtc_create(const char* iceServersCsv, const PCTWebRtcCallbacks* callbacks) {
    if (!callbacks) return nullptr;
    auto* ctx = new WebRtcContext();
    ctx->cb = *callbacks;

    rtc::Configuration config;
    for (const auto& url : SplitCsv(iceServersCsv)) {
        config.iceServers.emplace_back(url);
    }

    ctx->pc = std::make_shared<rtc::PeerConnection>(config);

    ctx->pc->onLocalDescription([ctx](rtc::Description desc) {
        if (ctx->cb.onLocalDescription) {
            std::string type = desc.typeString();
            std::string sdp = std::string(desc);
            ctx->cb.onLocalDescription(type.c_str(), sdp.c_str(), ctx->cb.userData);
        }
    });

    ctx->pc->onLocalCandidate([ctx](rtc::Candidate cand) {
        if (ctx->cb.onLocalCandidate) {
            std::string c = cand.candidate();
            std::string mid = cand.mid();
            ctx->cb.onLocalCandidate(c.c_str(), mid.c_str(), ctx->cb.userData);
        }
    });

    ctx->pc->onStateChange([ctx](rtc::PeerConnection::State s) {
        int32_t mapped = MapState(s);
        ctx->state.store(mapped);
        if (ctx->cb.onStateChange) {
            ctx->cb.onStateChange(mapped, ctx->cb.userData);
        }
    });

    return ctx;
}

WEBRTC_API int32_t pct_webrtc_start_offer(PCTWebRtcHandle handle) {
    if (!handle) return -1;
    auto* ctx = static_cast<WebRtcContext*>(handle);

    const uint8_t payloadType = 102;
    const uint32_t ssrc = 0x50435401u;
    const std::string mid = "video";

    rtc::Description::Video media(mid, rtc::Description::Direction::SendOnly);
    media.addH264Codec(payloadType);
    media.addSSRC(ssrc, "pctouch-video", "pctouch-stream", mid);
    ctx->videoTrack = ctx->pc->addTrack(media);

    ctx->rtpConfig = std::make_shared<rtc::RtpPacketizationConfig>(
        ssrc, "pctouch-video", payloadType, rtc::H264RtpPacketizer::defaultClockRate
    );
    auto packetizer = std::make_shared<rtc::H264RtpPacketizer>(
        rtc::NalUnit::Separator::LongStartSequence, ctx->rtpConfig
    );
    auto srReporter = std::make_shared<rtc::RtcpSrReporter>(ctx->rtpConfig);
    auto nackResponder = std::make_shared<rtc::RtcpNackResponder>();
    auto pliHandler = std::make_shared<rtc::PliHandler>([ctx]() {
        if (ctx->cb.onKeyframeRequest) {
            ctx->cb.onKeyframeRequest(ctx->cb.userData);
        }
    });

    packetizer->addToChain(srReporter);
    packetizer->addToChain(nackResponder);
    packetizer->addToChain(pliHandler);
    ctx->videoTrack->setMediaHandler(packetizer);

    // Input DataChannel (binary, ordered for reliable click/key delivery in v1)
    rtc::DataChannelInit inputInit{};
    ctx->inputDc = ctx->pc->createDataChannel("input", inputInit);
    ctx->inputDc->onMessage([ctx](auto msg) {
        if (std::holds_alternative<rtc::binary>(msg)) {
            const auto& bin = std::get<rtc::binary>(msg);
            ctx->bytesReceived.fetch_add(bin.size());
            if (ctx->cb.onInputMessage) {
                ctx->cb.onInputMessage(
                    reinterpret_cast<const uint8_t*>(bin.data()),
                    static_cast<uint32_t>(bin.size()),
                    1,
                    ctx->cb.userData
                );
            }
        }
    });

    // Control DataChannel (JSON text)
    rtc::DataChannelInit ctrlInit{};
    ctx->controlDc = ctx->pc->createDataChannel("control", ctrlInit);
    ctx->controlDc->onMessage([ctx](auto msg) {
        if (std::holds_alternative<std::string>(msg)) {
            const auto& s = std::get<std::string>(msg);
            ctx->bytesReceived.fetch_add(s.size());
            if (ctx->cb.onControlMessage) {
                ctx->cb.onControlMessage(
                    reinterpret_cast<const uint8_t*>(s.data()),
                    static_cast<uint32_t>(s.size()),
                    0,
                    ctx->cb.userData
                );
            }
        }
    });

    ctx->pc->setLocalDescription(rtc::Description::Type::Offer);
    return 0;
}

WEBRTC_API int32_t pct_webrtc_set_remote_answer(PCTWebRtcHandle handle, const char* sdp) {
    if (!handle || !sdp) return -1;
    auto* ctx = static_cast<WebRtcContext*>(handle);
    try {
        ctx->pc->setRemoteDescription(rtc::Description(sdp, rtc::Description::Type::Answer));
        return 0;
    } catch (...) {
        return -2;
    }
}

WEBRTC_API int32_t pct_webrtc_add_remote_candidate(PCTWebRtcHandle handle, const char* candidate, const char* mid) {
    if (!handle || !candidate) return -1;
    auto* ctx = static_cast<WebRtcContext*>(handle);
    try {
        ctx->pc->addRemoteCandidate(rtc::Candidate(candidate, mid ? mid : ""));
        return 0;
    } catch (...) {
        return -2;
    }
}

WEBRTC_API int32_t pct_webrtc_send_h264(PCTWebRtcHandle handle, const uint8_t* data, uint32_t size, int64_t timestampUs) {
    if (!handle || !data || size == 0) return -1;
    auto* ctx = static_cast<WebRtcContext*>(handle);
    if (!ctx->videoTrack || !ctx->videoTrack->isOpen()) return 1;

    std::lock_guard<std::mutex> lock(ctx->sendMutex);
    try {
        // Convert microseconds -> 90 kHz RTP clock
        const uint32_t rtpTs = static_cast<uint32_t>((static_cast<uint64_t>(timestampUs) * 90ULL) / 1000ULL);
        ctx->rtpConfig->timestamp = rtpTs;
        ctx->videoTrack->sendFrame(
            reinterpret_cast<const std::byte*>(data),
            static_cast<size_t>(size),
            std::chrono::duration<double, std::micro>(static_cast<double>(timestampUs))
        );
        ctx->bytesSent.fetch_add(size);
        return 0;
    } catch (...) {
        return -2;
    }
}

WEBRTC_API int32_t pct_webrtc_send_control(PCTWebRtcHandle handle, const char* jsonUtf8) {
    if (!handle || !jsonUtf8) return -1;
    auto* ctx = static_cast<WebRtcContext*>(handle);
    if (!ctx->controlDc || !ctx->controlDc->isOpen()) return 1;
    try {
        std::string s(jsonUtf8);
        ctx->controlDc->send(s);
        ctx->bytesSent.fetch_add(s.size());
        return 0;
    } catch (...) {
        return -2;
    }
}

WEBRTC_API int32_t pct_webrtc_get_stats(PCTWebRtcHandle handle, PCTWebRtcStats* outStats) {
    if (!handle || !outStats) return -1;
    auto* ctx = static_cast<WebRtcContext*>(handle);
    outStats->bytesSent = ctx->bytesSent.load();
    outStats->bytesReceived = ctx->bytesReceived.load();
    outStats->state = ctx->state.load();
    auto rtt = ctx->pc->rtt();
    outStats->rttMs = rtt.has_value() ? static_cast<int32_t>(rtt->count()) : -1;
    return 0;
}

WEBRTC_API void pct_webrtc_destroy(PCTWebRtcHandle handle) {
    if (!handle) return;
    auto* ctx = static_cast<WebRtcContext*>(handle);
    if (ctx->inputDc) ctx->inputDc->close();
    if (ctx->controlDc) ctx->controlDc->close();
    if (ctx->videoTrack) ctx->videoTrack->close();
    if (ctx->pc) ctx->pc->close();
    delete ctx;
}

} // extern "C"
