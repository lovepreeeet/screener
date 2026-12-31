import SwiftUI
import WebRTC

struct MetalVideoView: UIViewRepresentable {
    let webrtc: WebRtcSessionClient

    func makeUIView(context: Context) -> RTCMTLVideoView {
        let view = RTCMTLVideoView(frame: .zero)
        view.videoContentMode = .scaleAspectFit
        webrtc.attachRenderer(view)
        return view
    }

    func updateUIView(_ uiView: RTCMTLVideoView, context: Context) {}
}
