package com.pctouch.nativecore.media

import android.content.Context
import org.json.JSONObject
import org.webrtc.DataChannel
import org.webrtc.EglBase
import org.webrtc.HardwareVideoDecoderFactory
import org.webrtc.HardwareVideoEncoderFactory
import org.webrtc.IceCandidate
import org.webrtc.MediaConstraints
import org.webrtc.MediaStream
import org.webrtc.PeerConnection
import org.webrtc.PeerConnectionFactory
import org.webrtc.RtpReceiver
import org.webrtc.SdpObserver
import org.webrtc.SessionDescription
import org.webrtc.SurfaceViewRenderer
import org.webrtc.VideoTrack
import java.nio.ByteBuffer
import java.util.UUID

/**
 * Hardware-accelerated WebRTC receiver backed by Android MediaCodec & EglBase surface rendering.
 */
class WebRtcSessionClient(
    context: Context,
    private val onLocalAnswer: (sdp: String) -> Unit,
    private val onLocalIceCandidate: (candidate: String, sdpMid: String?, sdpMLineIndex: Int) -> Unit,
    private val onConnectionState: (String) -> Unit,
    private val onVideoResolution: (width: Int, height: Int) -> Unit
) {
    val eglBase: EglBase = EglBase.create()
    private val factory: PeerConnectionFactory
    private var pc: PeerConnection? = null
    private var inputDc: DataChannel? = null
    private var controlDc: DataChannel? = null
    private var remoteTrack: VideoTrack? = null
    private var attachedRenderer: SurfaceViewRenderer? = null

    init {
        PeerConnectionFactory.initialize(
            PeerConnectionFactory.InitializationOptions.builder(context.applicationContext)
                .createInitializationOptions()
        )
        factory = PeerConnectionFactory.builder()
            .setVideoEncoderFactory(HardwareVideoEncoderFactory(eglBase.eglBaseContext, false, false))
            .setVideoDecoderFactory(HardwareVideoDecoderFactory(eglBase.eglBaseContext))
            .createPeerConnectionFactory()
    }

    fun attachRenderer(renderer: SurfaceViewRenderer) {
        attachedRenderer = renderer
        remoteTrack?.addSink(renderer)
    }

    fun handleOffer(offerSdp: String, iceServerUrls: List<String> = emptyList()) {
        closePeer()
        val servers = iceServerUrls.map { PeerConnection.IceServer.builder(it).createIceServer() }
        val rtcConfig = PeerConnection.RTCConfiguration(servers)

        pc = factory.createPeerConnection(rtcConfig, object : PeerConnection.Observer {
            override fun onSignalingChange(s: PeerConnection.SignalingState?) {}
            override fun onIceConnectionChange(s: PeerConnection.IceConnectionState?) {
                onConnectionState(s?.name ?: "UNKNOWN")
            }
            override fun onIceConnectionReceivingChange(b: Boolean) {}
            override fun onIceGatheringChange(s: PeerConnection.IceGatheringState?) {}
            override fun onIceCandidate(c: IceCandidate) {
                onLocalIceCandidate(c.sdp, c.sdpMid, c.sdpMLineIndex)
            }
            override fun onIceCandidatesRemoved(cs: Array<out IceCandidate>?) {}
            override fun onAddStream(stream: MediaStream?) {}
            override fun onRemoveStream(stream: MediaStream?) {}
            override fun onDataChannel(dc: DataChannel) {
                when (dc.label()) {
                    "input" -> inputDc = dc
                    "control" -> controlDc = dc
                }
            }
            override fun onRenegotiationNeeded() {}
            override fun onAddTrack(receiver: RtpReceiver?, streams: Array<out MediaStream>?) {
                val track = receiver?.track() as? VideoTrack ?: return
                remoteTrack = track
                attachedRenderer?.let { track.addSink(it) }
            }
        })

        val remote = SessionDescription(SessionDescription.Type.OFFER, offerSdp)
        pc?.setRemoteDescription(object : SdpObserverAdapter() {
            override fun onSetSuccess() {
                pc?.createAnswer(object : SdpObserverAdapter() {
                    override fun onCreateSuccess(desc: SessionDescription) {
                        pc?.setLocalDescription(object : SdpObserverAdapter() {
                            override fun onSetSuccess() {
                                onLocalAnswer(desc.description)
                            }
                        }, desc)
                    }
                }, MediaConstraints())
            }
        }, remote)
    }

    fun addRemoteIceCandidate(candidate: String, sdpMid: String?, sdpMLineIndex: Int) {
        pc?.addIceCandidate(IceCandidate(sdpMid ?: "", sdpMLineIndex, candidate))
    }

    fun sendInputBytes(bytes: ByteArray) {
        val dc = inputDc ?: return
        if (dc.state() != DataChannel.State.OPEN) return
        dc.send(DataChannel.Buffer(ByteBuffer.wrap(bytes), true))
    }

    fun sendControl(type: String, payload: JSONObject) {
        val dc = controlDc ?: return
        if (dc.state() != DataChannel.State.OPEN) return
        val env = JSONObject().apply {
            put("v", 1)
            put("type", type)
            put("id", UUID.randomUUID().toString().take(12))
            put("ts", System.currentTimeMillis())
            put("payload", payload)
        }
        val bytes = env.toString().toByteArray(Charsets.UTF_8)
        dc.send(DataChannel.Buffer(ByteBuffer.wrap(bytes), false))
    }

    fun setPaused(paused: Boolean) = sendControl("stream_pause", JSONObject().put("paused", paused))
    fun requestKeyframe() = sendControl("request_keyframe", JSONObject())

    fun closePeer() {
        attachedRenderer?.let { r -> remoteTrack?.removeSink(r) }
        remoteTrack = null
        inputDc?.close(); inputDc = null
        controlDc?.close(); controlDc = null
        pc?.close(); pc = null
    }

    fun dispose() {
        closePeer()
        factory.dispose()
        eglBase.release()
    }

    private open class SdpObserverAdapter : SdpObserver {
        override fun onCreateSuccess(p0: SessionDescription) {}
        override fun onSetSuccess() {}
        override fun onCreateFailure(p0: String?) {}
        override fun onSetFailure(p0: String?) {}
    }
}
