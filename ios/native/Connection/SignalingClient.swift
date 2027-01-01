import Foundation
import Security
import UIKit

public enum SignalingEvent {
    case pairResult(accepted: Bool, pc: PairedPc?, sas: String?, reason: String?)
    case authenticated(sessionId: String, iceServers: [String])
    case offerReceived(sessionId: String, sdp: String)
    case iceCandidateReceived(sessionId: String, candidate: String, sdpMid: String?, sdpMLineIndex: Int32)
    case terminated(reason: String)
    case error(code: String, message: String)
}

/// Pinned-TLS WebSocket client implementing Signaling Protocol v1 (shared with Windows & Android).
public final class SignalingClient: NSObject, URLSessionDelegate, URLSessionWebSocketDelegate {
    private let identity: DeviceIdentityStore
    private let onEvent: (SignalingEvent) -> Void

    private var session: URLSession?
    private var wsTask: URLSessionWebSocketTask?
    private var pinnedFingerprint: String = ""
    private var pendingQrUrls: [String] = []
    private var pendingOnOpen: (() -> Void)?
    private var activePc: PairedPc?
    private var currentSessionId: String?
    private var lastNonceC: String = ""

    public init(identity: DeviceIdentityStore, onEvent: @escaping (SignalingEvent) -> Void) {
        self.identity = identity
        self.onEvent = onEvent
        super.init()
    }

    public func pairWithQr(json: String) {
        guard let data = json.data(using: .utf8),
              let qr = try? JSONSerialization.jsonObject(with: data) as? [String: Any],
              let pcId = qr["pcId"] as? String,
              let certFp = qr["certFp"] as? String,
              let token = qr["token"] as? String,
              let lanUrls = qr["lanUrls"] as? [String],
              let firstUrl = lanUrls.first else {
            onEvent(.error(code: "INVALID_QR", message: "Invalid QR pairing payload"))
            return
        }

        pendingQrUrls = lanUrls
        pinnedFingerprint = certFp
        connectPinned(urlString: firstUrl) { [weak self] in
            guard let self else { return }
            self.sendEnvelope(type: "hello", payload: [
                "role": "mobile",
                "clientName": UIDevice.current.name,
                "platform": "ios",
                "appVersion": "0.7.0",
                "capabilities": ["mode_a", "mode_b", "h264"]
            ])
            self.sendEnvelope(type: "pair_request", payload: [
                "pcId": pcId,
                "token": token,
                "deviceName": UIDevice.current.name,
                "platform": "ios",
                "mobilePubKey": self.identity.publicKeySpkiBase64,
                "keyAlg": "ECDSA_P256",
                "nonceC": Self.randomNonce()
            ])
        }
    }

    public func pairWithPin(pc: DiscoveredPc, pin: String) {
        guard let firstUrl = pc.lanUrls.first else {
            onEvent(.error(code: "NO_URL", message: "Discovered PC has no LAN URL"))
            return
        }
        pendingQrUrls = pc.lanUrls
        pinnedFingerprint = pc.certFp
        connectPinned(urlString: firstUrl) { [weak self] in
            guard let self else { return }
            self.sendEnvelope(type: "hello", payload: [
                "role": "mobile",
                "clientName": UIDevice.current.name,
                "platform": "ios",
                "appVersion": "0.7.0",
                "capabilities": ["mode_a", "mode_b", "h264"]
            ])
            self.sendEnvelope(type: "pair_request", payload: [
                "pcId": pc.pcId,
                "token": pin.trimmingCharacters(in: .whitespacesAndNewlines),
                "deviceName": UIDevice.current.name,
                "platform": "ios",
                "mobilePubKey": self.identity.publicKeySpkiBase64,
                "keyAlg": "ECDSA_P256",
                "nonceC": Self.randomNonce()
            ])
        }
    }

    public func connectAndAuthenticate(pc: PairedPc) {
        guard let firstUrl = pc.lanUrls.first else { return }
        activePc = pc
        pinnedFingerprint = pc.certFingerprint
        connectPinned(urlString: firstUrl) { [weak self] in
            guard let self else { return }
            self.lastNonceC = Self.randomNonce()
            self.sendEnvelope(type: "auth_hello", payload: [
                "pairedDeviceId": pc.pairedDeviceId,
                "pcId": pc.pcId,
                "nonceC": self.lastNonceC,
                "requestedMode": "mirror"
            ])
        }
    }

    public func sendAnswer(sdp: String) {
        guard let sid = currentSessionId else { return }
        sendEnvelope(type: "answer", payload: ["sessionId": sid, "sdp": sdp])
    }

    public func sendIceCandidate(candidate: String, sdpMid: String?, sdpMLineIndex: Int32) {
        guard let sid = currentSessionId else { return }
        var p: [String: Any] = ["sessionId": sid, "candidate": candidate, "sdpMLineIndex": Int(sdpMLineIndex)]
        p["sdpMid"] = sdpMid ?? NSNull()
        sendEnvelope(type: "ice_candidate", payload: p)
    }

    public func disconnect(reason: String = "user_disconnect") {
        if let sid = currentSessionId {
            sendEnvelope(type: "session_terminate", payload: ["sessionId": sid, "reason": reason])
        }
        wsTask?.cancel(with: .normalClosure, reason: nil)
        wsTask = nil
        currentSessionId = nil
    }

    private func connectPinned(urlString: String, onOpen: @escaping () -> Void) {
        disconnect()
        guard let url = URL(string: urlString) else { return }
        pendingOnOpen = onOpen
        let s = URLSession(configuration: .ephemeral, delegate: self, delegateQueue: nil)
        session = s
        let task = s.webSocketTask(with: url)
        wsTask = task
        task.resume()
        receiveNext()
    }

    public func urlSession(
        _ session: URLSession,
        didReceive challenge: URLAuthenticationChallenge,
        completionHandler: @escaping (URLSession.AuthChallengeDisposition, URLCredential?) -> Void
    ) {
        guard challenge.protectionSpace.authenticationMethod == NSURLAuthenticationMethodServerTrust,
              let trust = challenge.protectionSpace.serverTrust,
              let chain = SecTrustCopyCertificateChain(trust) as? [SecCertificate],
              let leaf = chain.first else {
            completionHandler(.cancelAuthenticationChallenge, nil)
            return
        }
        let certData = SecCertificateCopyData(leaf) as Data
        let actualHex = DeviceIdentityStore.sha256Hex(certData)
        let expectedHex = pinnedFingerprint
            .replacingOccurrences(of: "SHA256:", with: "")
            .replacingOccurrences(of: ":", with: "")
            .uppercased()
        if actualHex == expectedHex {
            completionHandler(.useCredential, URLCredential(trust: trust))
        } else {
            onEvent(.error(code: "TLS_PIN_MISMATCH", message: "PC certificate fingerprint mismatch"))
            completionHandler(.cancelAuthenticationChallenge, nil)
        }
    }

    public func urlSession(
        _ session: URLSession,
        webSocketTask: URLSessionWebSocketTask,
        didOpenWithProtocol protocol: String?
    ) {
        pendingOnOpen?()
        pendingOnOpen = nil
    }

    private func receiveNext() {
        wsTask?.receive { [weak self] result in
            guard let self else { return }
            switch result {
            case .success(.string(let text)):
                self.handleRaw(text)
                self.receiveNext()
            case .success:
                self.receiveNext()
            case .failure(let err):
                self.onEvent(.terminated(reason: err.localizedDescription))
            }
        }
    }

    private func handleRaw(_ text: String) {
        guard let data = text.data(using: .utf8),
              let env = try? JSONSerialization.jsonObject(with: data) as? [String: Any],
              let type = env["type"] as? String,
              let p = env["payload"] as? [String: Any] else { return }

        switch type {
        case "pair_confirm":
            let accepted = p["accepted"] as? Bool ?? false
            if accepted,
               let pcId = p["pcId"] as? String,
               let pairedId = p["pairedDeviceId"] as? String,
               let pcPub = p["pcPubKey"] as? String {
                let pc = PairedPc(
                    pcId: pcId,
                    pcName: p["pcName"] as? String ?? "Windows PC",
                    pairedDeviceId: pairedId,
                    pcPubKeySpkiBase64: pcPub,
                    certFingerprint: pinnedFingerprint,
                    lanUrls: pendingQrUrls,
                    remoteUrl: nil
                )
                identity.savePairedPc(pc)
                onEvent(.pairResult(accepted: true, pc: pc, sas: p["sas"] as? String, reason: nil))
            } else {
                onEvent(.pairResult(accepted: false, pc: nil, sas: p["sas"] as? String, reason: p["reason"] as? String))
            }

        case "auth_challenge":
            guard let pc = activePc,
                  let sid = p["sessionId"] as? String,
                  let nonceS = p["nonceS"] as? String,
                  let sigPc = p["sigPC"] as? String else { return }
            let canonicalPc = Data("pctouch-auth-pc-v1|\(sid)|\(pc.pcId)|\(pc.pairedDeviceId)|\(lastNonceC)|\(nonceS)".utf8)
            guard identity.verifyPcSignatureP1363(pcPubKeySpkiBase64: pc.pcPubKeySpkiBase64, data: canonicalPc, sigP1363Base64: sigPc) else {
                onEvent(.error(code: "AUTH_FAILED", message: "PC signature invalid"))
                disconnect(reason: "auth_failed")
                return
            }
            currentSessionId = sid
            let canonicalMob = Data("pctouch-auth-mobile-v1|\(sid)|\(pc.pcId)|\(pc.pairedDeviceId)|\(nonceS)|\(lastNonceC)".utf8)
            guard let sigMob = try? identity.signP1363(canonicalMob) else { return }
            sendEnvelope(type: "auth_response", payload: ["sessionId": sid, "sigMobile": sigMob])
            onEvent(.authenticated(sessionId: sid, iceServers: []))

        case "offer":
            if let sid = p["sessionId"] as? String, let sdp = p["sdp"] as? String {
                onEvent(.offerReceived(sessionId: sid, sdp: sdp))
            }

        case "ice_candidate":
            if let sid = p["sessionId"] as? String, let cand = p["candidate"] as? String {
                onEvent(.iceCandidateReceived(
                    sessionId: sid,
                    candidate: cand,
                    sdpMid: p["sdpMid"] as? String,
                    sdpMLineIndex: Int32(p["sdpMLineIndex"] as? Int ?? 0)
                ))
            }

        case "session_terminate":
            onEvent(.terminated(reason: p["reason"] as? String ?? "terminated"))

        case "error":
            onEvent(.error(code: p["code"] as? String ?? "ERR", message: p["message"] as? String ?? ""))

        default:
            break
        }
    }

    private func sendEnvelope(type: String, payload: [String: Any]) {
        let env: [String: Any] = [
            "v": 1,
            "type": type,
            "id": String(UUID().uuidString.prefix(12)),
            "ts": Int64(Date().timeIntervalSince1970 * 1000),
            "payload": payload
        ]
        guard let data = try? JSONSerialization.data(withJSONObject: env),
              let text = String(data: data, encoding: .utf8) else { return }
        wsTask?.send(.string(text)) { _ in }
    }

    private static func randomNonce() -> String {
        var bytes = [UInt8](repeating: 0, count: 32)
        _ = SecRandomCopyBytes(kSecRandomDefault, bytes.count, &bytes)
        return Data(bytes).base64EncodedString()
            .replacingOccurrences(of: "+", with: "-")
            .replacingOccurrences(of: "/", with: "_")
            .replacingOccurrences(of: "=", with: "")
    }
}
