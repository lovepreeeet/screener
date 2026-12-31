import Foundation
import WebRTC

/// Hardware-accelerated WebRTC receiver backed by Apple VideoToolbox & Metal (RTCMTLVideoView).
public final class WebRtcSessionClient: NSObject, RTCPeerConnectionDelegate {
    private let factory: RTCPeerConnectionFactory
    private var pc: RTCPeerConnection?
    private var inputDc: RTCDataChannel?
    private var controlDc: RTCDataChannel?
    private var remoteTrack: RTCVideoTrack?
    private weak var attachedRenderer: RTCVideoRenderer?

    public var onLocalAnswer: ((String) -> Void)?
    public var onLocalIceCandidate: ((String, String?, Int32) -> Void)?
    public var onConnectionState: ((String) -> Void)?

    public override init() {
        RTCInitializeSSL()
        let enc = RTCDefaultVideoEncoderFactory()
        let dec = RTCDefaultVideoDecoderFactory() // Uses VideoToolbox HW H.264 automatically
        self.factory = RTCPeerConnectionFactory(encoderFactory: enc, decoderFactory: dec)
        super.init()
    }

    public func attachRenderer(_ renderer: RTCVideoRenderer) {
        attachedRenderer = renderer
        remoteTrack?.add(renderer)
    }

    public func handleOffer(_ sdp: String, iceServerUrls: [String] = []) {
        closePeer()
        let config = RTCConfiguration()
        config.iceServers = iceServerUrls.isEmpty ? [] : [RTCIceServer(urlStrings: iceServerUrls)]
        let constraints = RTCMediaConstraints(mandatoryConstraints: nil, optionalConstraints: nil)
        let peer = factory.peerConnection(with: config, constraints: constraints, delegate: self)
        pc = peer

        let remoteDesc = RTCSessionDescription(type: .offer, sdp: sdp)
        peer?.setRemoteDescription(remoteDesc) { [weak self] err in
            guard err == nil, let self else { return }
            peer?.answer(for: constraints) { answer, ansErr in
                guard ansErr == nil, let answer else { return }
                peer?.setLocalDescription(answer) { setErr in
                    if setErr == nil {
                        self.onLocalAnswer?(answer.sdp)
                    }
                }
            }
        }
    }

    public func addRemoteIceCandidate(_ candidate: String, sdpMid: String?, sdpMLineIndex: Int32) {
        pc?.add(RTCIceCandidate(sdp: candidate, sdpMLineIndex: sdpMLineIndex, sdpMid: sdpMid)) { _ in }
    }

    public func sendInput(_ data: Data) {
        guard let dc = inputDc, dc.readyState == .open else { return }
        dc.sendData(RTCDataBuffer(data: data, isBinary: true))
    }

    public func sendControl(type: String, payload: [String: Any]) {
        guard let dc = controlDc, dc.readyState == .open else { return }
        let env: [String: Any] = [
            "v": 1,
            "type": type,
            "id": String(UUID().uuidString.prefix(12)),
            "ts": Int64(Date().timeIntervalSince1970 * 1000),
            "payload": payload
        ]
        guard let data = try? JSONSerialization.data(withJSONObject: env) else { return }
        dc.sendData(RTCDataBuffer(data: data, isBinary: false))
    }

    public func setPaused(_ paused: Bool) {
        sendControl(type: "stream_pause", payload: ["paused": paused])
    }

    public func requestKeyframe() {
        sendControl(type: "request_keyframe", payload: [:])
    }

    public func closePeer() {
        if let r = attachedRenderer { remoteTrack?.remove(r) }
        remoteTrack = nil
        inputDc?.close(); inputDc = nil
        controlDc?.close(); controlDc = nil
        pc?.close(); pc = nil
    }

    // MARK: RTCPeerConnectionDelegate
    public func peerConnection(_ peerConnection: RTCPeerConnection, didChange stateChanged: RTCSignalingState) {}
    public func peerConnection(_ peerConnection: RTCPeerConnection, didAdd stream: RTCMediaStream) {}
    public func peerConnection(_ peerConnection: RTCPeerConnection, didRemove stream: RTCMediaStream) {}
    public func peerConnectionShouldNegotiate(_ peerConnection: RTCPeerConnection) {}
    public func peerConnection(_ peerConnection: RTCPeerConnection, didChange newState: RTCIceConnectionState) {
        onConnectionState?("\(newState.rawValue)")
    }
    public func peerConnection(_ peerConnection: RTCPeerConnection, didChange newState: RTCIceGatheringState) {}
    public func peerConnection(_ peerConnection: RTCPeerConnection, didGenerate candidate: RTCIceCandidate) {
        onLocalIceCandidate?(candidate.sdp, candidate.sdpMid, candidate.sdpMLineIndex)
    }
    public func peerConnection(_ peerConnection: RTCPeerConnection, didRemove candidates: [RTCIceCandidate]) {}
    public func peerConnection(_ peerConnection: RTCPeerConnection, didOpen dataChannel: RTCDataChannel) {
        if dataChannel.label == "input" { inputDc = dataChannel }
        else if dataChannel.label == "control" { controlDc = dataChannel }
    }
    public func peerConnection(_ peerConnection: RTCPeerConnection, didAdd rtpReceiver: RTCRtpReceiver, streams mediaStreams: [RTCMediaStream]) {
        if let track = rtpReceiver.track as? RTCVideoTrack {
            remoteTrack = track
            if let r = attachedRenderer { track.add(r) }
        }
    }
}
