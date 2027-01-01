import Foundation
import SwiftUI

final class PcTouchViewModel: ObservableObject {
    let identity = DeviceIdentityStore()
    let webrtc = WebRtcSessionClient()
    private(set) lazy var signaling: SignalingClient = SignalingClient(identity: identity) { [weak self] ev in
        DispatchQueue.main.async { self?.handle(ev) }
    }

    @Published var pairedPcs: [PairedPc] = []
    @Published var discoveredPcs: [DiscoveredPc] = []
    @Published var isDiscovering = false
    @Published var isStreaming = false
    @Published var activePcName = ""
    @Published var statusText = "Ready"
    @Published var bannerText: String?
    @Published var isMouseMode = false
    @Published var zoom: CGFloat = 1.0
    @Published var pan: CGSize = .zero
    @Published var streamWidth: Double = 1920
    @Published var streamHeight: Double = 1080

    init() {
        pairedPcs = identity.loadPairedPcs()
        webrtc.onLocalAnswer = { [weak self] sdp in self?.signaling.sendAnswer(sdp: sdp) }
        webrtc.onLocalIceCandidate = { [weak self] c, mid, idx in self?.signaling.sendIceCandidate(candidate: c, sdpMid: mid, sdpMLineIndex: idx) }
        webrtc.onConnectionState = { [weak self] st in
            DispatchQueue.main.async { self?.statusText = "ICE: \(st)" }
        }
    }

    func discoverLan() {
        isDiscovering = true
        LanDiscoveryClient.discover { [weak self] pcs in
            self?.discoveredPcs = pcs
            self?.isDiscovering = false
        }
    }

    func pairWithPin(pc: DiscoveredPc, pin: String) {
        bannerText = "Pairing with \(pc.pcName) — approve on Windows PC"
        signaling.pairWithPin(pc: pc, pin: pin)
    }

    func pairWithQrJson(_ json: String) {
        bannerText = "Sending pairing request — approve on Windows PC"
        signaling.pairWithQr(json: json.trimmingCharacters(in: .whitespacesAndNewlines))
    }

    func connect(_ pc: PairedPc) {
        activePcName = pc.pcName
        statusText = "Connecting to \(pc.pcName)..."
        bannerText = nil
        signaling.connectAndAuthenticate(pc: pc)
    }

    func disconnect() {
        webrtc.sendInput(BinaryInputCodec.releaseAll())
        webrtc.closePeer()
        signaling.disconnect(reason: "user_disconnect")
        isStreaming = false
        zoom = 1.0
        pan = .zero
        statusText = "Ready"
    }

    func removePc(_ pcId: String) {
        identity.removePairedPc(pcId: pcId)
        pairedPcs = identity.loadPairedPcs()
    }

    func sendText(_ text: String) {
        if let data = BinaryInputCodec.keyUnicode(text) {
            webrtc.sendInput(data)
        }
    }

    func sendSpecialKey(_ scanCode: UInt16, extended: Bool = false) {
        webrtc.sendInput(BinaryInputCodec.keyScancode(scanCode: scanCode, isExtended: extended, isDown: true))
        webrtc.sendInput(BinaryInputCodec.keyScancode(scanCode: scanCode, isExtended: extended, isDown: false))
    }

    func onAppBackground() {
        if isStreaming {
            webrtc.sendInput(BinaryInputCodec.releaseAll())
            webrtc.setPaused(true)
        }
    }

    func onAppForeground() {
        if isStreaming {
            webrtc.setPaused(false)
            webrtc.requestKeyframe()
        }
    }

    private func handle(_ ev: SignalingEvent) {
        switch ev {
        case .pairResult(let accepted, let pc, let sas, let reason):
            if accepted, let pc {
                pairedPcs = identity.loadPairedPcs()
                bannerText = "Paired with \(pc.pcName) (SAS \(sas ?? "OK"))"
            } else {
                bannerText = "Pairing declined: \(reason ?? "unknown")"
            }
        case .authenticated:
            statusText = "Authenticated — negotiating video..."
        case .offerReceived(_, let sdp):
            webrtc.handleOffer(sdp)
            isStreaming = true
            statusText = "Streaming"
        case .iceCandidateReceived(_, let cand, let mid, let idx):
            webrtc.addRemoteIceCandidate(cand, sdpMid: mid, sdpMLineIndex: idx)
        case .terminated(let reason):
            webrtc.closePeer()
            isStreaming = false
            statusText = "Disconnected"
            bannerText = "Session ended: \(reason)"
        case .error(let code, let message):
            bannerText = "\(code): \(message)"
        }
    }
}
