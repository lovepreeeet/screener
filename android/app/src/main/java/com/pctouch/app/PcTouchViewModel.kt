package com.pctouch.app

import android.app.Application
import android.view.KeyEvent
import androidx.lifecycle.AndroidViewModel
import androidx.lifecycle.viewModelScope
import com.pctouch.nativecore.connection.DiscoveredPc
import com.pctouch.nativecore.connection.LanDiscoveryClient
import com.pctouch.nativecore.connection.SignalingClient
import com.pctouch.nativecore.connection.SignalingEvent
import com.pctouch.nativecore.input.BinaryInputCodec
import com.pctouch.nativecore.input.InteractionMode
import com.pctouch.nativecore.input.TouchGestureController
import com.pctouch.nativecore.media.WebRtcSessionClient
import com.pctouch.nativecore.security.DeviceIdentityStore
import com.pctouch.nativecore.security.PairedPc
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.launch
import org.webrtc.EglBase
import org.webrtc.SurfaceViewRenderer

data class UiState(
    val pairedPcs: List<PairedPc> = emptyList(),
    val discoveredPcs: List<DiscoveredPc> = emptyList(),
    val isDiscovering: Boolean = false,
    val isStreaming: Boolean = false,
    val activePcName: String = "",
    val connectionStatus: String = "Ready",
    val interactionMode: InteractionMode = InteractionMode.DIRECT_TOUCH,
    val statusBanner: String? = null,
    val resolutionPreset: String = "1080p",
    val fpsPreset: Int = 30,
    val zoom: Float = 1f,
    val panX: Float = 0f,
    val panY: Float = 0f
)

class PcTouchViewModel(application: Application) : AndroidViewModel(application) {
    val identity = DeviceIdentityStore(application)
    private val _state = MutableStateFlow(UiState(pairedPcs = identity.getPairedPcs()))
    val state: StateFlow<UiState> = _state

    private var lastIceServers: List<String> = emptyList()

    private val signaling: SignalingClient = SignalingClient(identity) { ev ->
        when (ev) {
            is SignalingEvent.PairResult -> {
                if (ev.accepted && ev.pc != null) {
                    _state.value = _state.value.copy(
                        pairedPcs = identity.getPairedPcs(),
                        statusBanner = "Paired with ${ev.pc.pcName} (SAS ${ev.sas ?: "OK"})"
                    )
                } else {
                    _state.value = _state.value.copy(statusBanner = "Pairing declined: ${ev.reason}")
                }
            }
            is SignalingEvent.Authenticated -> {
                lastIceServers = ev.iceServerUrls
                _state.value = _state.value.copy(connectionStatus = "Authenticated, negotiating video...")
            }
            is SignalingEvent.OfferReceived -> {
                webrtc.handleOffer(ev.sdp, lastIceServers)
                _state.value = _state.value.copy(isStreaming = true, connectionStatus = "Streaming (Mode A)")
            }
            is SignalingEvent.IceCandidateReceived -> {
                webrtc.addRemoteIceCandidate(ev.candidate, ev.sdpMid, ev.sdpMLineIndex)
            }
            is SignalingEvent.Terminated -> {
                webrtc.closePeer()
                _state.value = _state.value.copy(
                    isStreaming = false,
                    connectionStatus = "Disconnected",
                    statusBanner = "Session ended: ${ev.reason}"
                )
            }
            is SignalingEvent.Error -> {
                _state.value = _state.value.copy(statusBanner = "${ev.code}: ${ev.message}")
            }
        }
    }

    private val webrtc: WebRtcSessionClient = WebRtcSessionClient(
        context = application,
        onLocalAnswer = { sdp -> signaling.sendAnswer(sdp) },
        onLocalIceCandidate = { cand, mid, idx -> signaling.sendIceCandidate(cand, mid, idx) },
        onConnectionState = { st -> _state.value = _state.value.copy(connectionStatus = st) },
        onVideoResolution = { w, h ->
            gestureController.streamWidth = w.toDouble()
            gestureController.streamHeight = h.toDouble()
        }
    )

    val gestureController = TouchGestureController(
        sendInput = { bytes -> webrtc.sendInputBytes(bytes) },
        onZoomPanChanged = { z, px, py ->
            _state.value = _state.value.copy(zoom = z, panX = px, panY = py)
        }
    )

    val eglContext: EglBase.Context get() = webrtc.eglBase.eglBaseContext

    fun attachRenderer(renderer: SurfaceViewRenderer) = webrtc.attachRenderer(renderer)

    fun discoverLan() {
        viewModelScope.launch {
            _state.value = _state.value.copy(isDiscovering = true)
            val pcs = LanDiscoveryClient.discover()
            _state.value = _state.value.copy(discoveredPcs = pcs, isDiscovering = false)
        }
    }

    fun pairWithQrJson(json: String) {
        try {
            signaling.pairWithQr(json)
            _state.value = _state.value.copy(statusBanner = "Pairing request sent — approve on Windows PC")
        } catch (e: Exception) {
            _state.value = _state.value.copy(statusBanner = "Invalid QR payload: ${e.message}")
        }
    }

    fun connect(pc: PairedPc) {
        _state.value = _state.value.copy(
            activePcName = pc.pcName,
            connectionStatus = "Connecting to ${pc.pcName}...",
            statusBanner = null
        )
        signaling.connectAndAuthenticate(pc)
    }

    fun disconnect() {
        webrtc.sendInputBytes(BinaryInputCodec.releaseAll())
        webrtc.closePeer()
        signaling.disconnect("user_disconnect")
        gestureController.resetZoom()
        _state.value = _state.value.copy(isStreaming = false, connectionStatus = "Ready")
    }

    fun removePairedPc(pcId: String) {
        identity.removePairedPc(pcId)
        _state.value = _state.value.copy(pairedPcs = identity.getPairedPcs())
    }

    fun toggleInteractionMode() {
        val next = if (_state.value.interactionMode == InteractionMode.DIRECT_TOUCH) {
            InteractionMode.MOUSE
        } else {
            InteractionMode.DIRECT_TOUCH
        }
        gestureController.mode = next
        _state.value = _state.value.copy(interactionMode = next)
    }

    fun setStreamProfile(res: String, fps: Int) {
        _state.value = _state.value.copy(resolutionPreset = res, fpsPreset = fps)
    }

    fun sendUnicodeText(text: String) {
        if (text.isNotEmpty()) webrtc.sendInputBytes(BinaryInputCodec.keyUnicode(text))
    }

    fun sendSpecialScancode(scanCode: Int, extended: Boolean = false) {
        webrtc.sendInputBytes(BinaryInputCodec.keyScancode(scanCode, extended, true))
        webrtc.sendInputBytes(BinaryInputCodec.keyScancode(scanCode, extended, false))
    }

    fun handleHardwareKey(event: KeyEvent): Boolean =
        if (_state.value.isStreaming) gestureController.handleHardwareKey(event) else false

    fun onAppBackground() {
        if (_state.value.isStreaming) {
            webrtc.sendInputBytes(BinaryInputCodec.releaseAll())
            webrtc.setPaused(true)
        }
    }

    fun onAppForeground() {
        if (_state.value.isStreaming) {
            webrtc.setPaused(false)
            webrtc.requestKeyframe()
        }
    }

    override fun onCleared() {
        super.onCleared()
        signaling.disconnect("shutdown")
        webrtc.dispose()
    }
}
