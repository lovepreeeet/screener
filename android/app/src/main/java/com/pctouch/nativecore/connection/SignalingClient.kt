package com.pctouch.nativecore.connection

import android.os.Build
import android.util.Base64
import com.pctouch.nativecore.security.DeviceIdentityStore
import com.pctouch.nativecore.security.PairedPc
import okhttp3.OkHttpClient
import okhttp3.Request
import okhttp3.Response
import okhttp3.WebSocket
import okhttp3.WebSocketListener
import org.json.JSONArray
import org.json.JSONObject
import java.security.SecureRandom
import java.util.UUID
import java.util.concurrent.TimeUnit

sealed class SignalingEvent {
    data class PairResult(val accepted: Boolean, val pc: PairedPc?, val sas: String?, val reason: String?) : SignalingEvent()
    data class Authenticated(val sessionId: String, val iceServerUrls: List<String>) : SignalingEvent()
    data class OfferReceived(val sessionId: String, val sdp: String) : SignalingEvent()
    data class IceCandidateReceived(val sessionId: String, val candidate: String, val sdpMid: String?, val sdpMLineIndex: Int) : SignalingEvent()
    data class Terminated(val reason: String) : SignalingEvent()
    data class Error(val code: String, val message: String) : SignalingEvent()
}

class SignalingClient(
    private val identity: DeviceIdentityStore,
    private val onEvent: (SignalingEvent) -> Unit
) {
    private var ws: WebSocket? = null
    private var currentSessionId: String? = null
    private var lastNonceC: String = ""
    private var activePc: PairedPc? = null
    private var pendingQrUrls: List<String> = emptyList()
    private var pendingQrCertFp: String = ""

    fun pairWithQr(qrJson: String) {
        val qr = JSONObject(qrJson)
        val pcId = qr.getString("pcId")
        val certFp = qr.getString("certFp")
        val token = qr.getString("token")
        val urlsArr = qr.getJSONArray("lanUrls")
        val urls = (0 until urlsArr.length()).map { urlsArr.getString(it) }
        val url = urls.firstOrNull() ?: run {
            onEvent(SignalingEvent.Error("NO_URL", "QR contains no LAN URLs"))
            return
        }
        pendingQrUrls = urls
        pendingQrCertFp = certFp

        connectPinned(url, certFp) {
            sendEnvelope("hello", JSONObject().apply {
                put("role", "mobile")
                put("clientName", Build.MODEL ?: "Android")
                put("platform", "android")
                put("appVersion", "0.3.0")
                put("capabilities", JSONArray(listOf("mode_a", "h264")))
            })
            val nonce = randomNonce()
            sendEnvelope("pair_request", JSONObject().apply {
                put("pcId", pcId)
                put("token", token)
                put("deviceName", Build.MODEL ?: "Android")
                put("platform", "android")
                put("mobilePubKey", identity.getPublicKeySpkiBase64())
                put("keyAlg", "ECDSA_P256")
                put("nonceC", nonce)
            })
        }
    }

    fun connectAndAuthenticate(pc: PairedPc) {
        activePc = pc
        val url = pc.lanUrls.firstOrNull() ?: return
        connectPinned(url, pc.certFingerprint) {
            lastNonceC = randomNonce()
            sendEnvelope("auth_hello", JSONObject().apply {
                put("pairedDeviceId", pc.pairedDeviceId)
                put("pcId", pc.pcId)
                put("nonceC", lastNonceC)
                put("requestedMode", "mirror")
            })
        }
    }

    fun sendAnswer(sdp: String) {
        val sid = currentSessionId ?: return
        sendEnvelope("answer", JSONObject().apply {
            put("sessionId", sid)
            put("sdp", sdp)
        })
    }

    fun sendIceCandidate(candidate: String, sdpMid: String?, sdpMLineIndex: Int) {
        val sid = currentSessionId ?: return
        sendEnvelope("ice_candidate", JSONObject().apply {
            put("sessionId", sid)
            put("candidate", candidate)
            put("sdpMid", sdpMid ?: JSONObject.NULL)
            put("sdpMLineIndex", sdpMLineIndex)
        })
    }

    fun disconnect(reason: String = "user_disconnect") {
        currentSessionId?.let { sid ->
            sendEnvelope("session_terminate", JSONObject().apply {
                put("sessionId", sid)
                put("reason", reason)
            })
        }
        ws?.close(1000, reason)
        ws = null
        currentSessionId = null
    }

    private fun connectPinned(url: String, certFp: String, onOpen: () -> Unit) {
        ws?.close(1000, "reconnect")
        val (sslFactory, tm) = DeviceIdentityStore.buildPinnedSslSocketFactory(certFp)
        val client = OkHttpClient.Builder()
            .sslSocketFactory(sslFactory, tm)
            .hostnameVerifier { _, _ -> true } // Trust is strictly enforced via SHA-256 certificate pin above
            .pingInterval(15, TimeUnit.SECONDS)
            .build()

        val req = Request.Builder().url(url).build()
        ws = client.newWebSocket(req, object : WebSocketListener() {
            override fun onOpen(webSocket: WebSocket, response: Response) { onOpen() }

            override fun onMessage(webSocket: WebSocket, text: String) {
                try {
                    val env = JSONObject(text)
                    handleMessage(env.getString("type"), env.getJSONObject("payload"))
                } catch (e: Exception) {
                    onEvent(SignalingEvent.Error("PARSE_ERROR", e.message ?: "Bad signaling message"))
                }
            }

            override fun onFailure(webSocket: WebSocket, t: Throwable, response: Response?) {
                onEvent(SignalingEvent.Error("CONN_FAILED", t.message ?: "Connection failed"))
            }

            override fun onClosed(webSocket: WebSocket, code: Int, reason: String) {
                onEvent(SignalingEvent.Terminated(reason))
            }
        })
    }

    private fun handleMessage(type: String, p: JSONObject) {
        when (type) {
            "pair_confirm" -> {
                val accepted = p.getBoolean("accepted")
                if (accepted) {
                    val pc = PairedPc(
                        pcId = p.getString("pcId"),
                        pcName = p.optString("pcName", "Windows PC"),
                        pairedDeviceId = p.getString("pairedDeviceId"),
                        pcPubKeySpkiBase64 = p.getString("pcPubKey"),
                        certFingerprint = pendingQrCertFp,
                        lanUrls = pendingQrUrls,
                        remoteUrl = null
                    )
                    identity.savePairedPc(pc)
                    val sasVal = if (p.isNull("sas")) null else p.optString("sas").ifBlank { null }
                    onEvent(SignalingEvent.PairResult(true, pc, sasVal, null))
                } else {
                    val sasVal = if (p.isNull("sas")) null else p.optString("sas").ifBlank { null }
                    onEvent(SignalingEvent.PairResult(false, null, sasVal, p.optString("reason", "rejected")))
                }
            }

            "auth_challenge" -> {
                val pc = activePc ?: return
                val sid = p.getString("sessionId")
                val nonceS = p.getString("nonceS")
                val sigPc = p.getString("sigPC")
                val canonicalPc = "pctouch-auth-pc-v1|$sid|${pc.pcId}|${pc.pairedDeviceId}|$lastNonceC|$nonceS".toByteArray(Charsets.UTF_8)
                if (!identity.verifyPcSignatureP1363(pc.pcPubKeySpkiBase64, canonicalPc, sigPc)) {
                    onEvent(SignalingEvent.Error("AUTH_FAILED", "PC signature verification failed"))
                    disconnect("auth_failed")
                    return
                }

                currentSessionId = sid
                val canonicalMobile = "pctouch-auth-mobile-v1|$sid|${pc.pcId}|${pc.pairedDeviceId}|$nonceS|$lastNonceC".toByteArray(Charsets.UTF_8)
                val sigMobile = identity.signP1363(canonicalMobile)
                sendEnvelope("auth_response", JSONObject().apply {
                    put("sessionId", sid)
                    put("sigMobile", sigMobile)
                })
                onEvent(SignalingEvent.Authenticated(sid, emptyList()))
            }

            "offer" -> onEvent(SignalingEvent.OfferReceived(p.getString("sessionId"), p.getString("sdp")))

            "ice_candidate" -> onEvent(SignalingEvent.IceCandidateReceived(
                p.getString("sessionId"),
                p.getString("candidate"),
                if (p.isNull("sdpMid")) null else p.optString("sdpMid"),
                p.optInt("sdpMLineIndex", 0)
            ))

            "session_terminate" -> onEvent(SignalingEvent.Terminated(p.optString("reason", "terminated")))
            "error" -> onEvent(SignalingEvent.Error(p.optString("code", "ERR"), p.optString("message", "")))
        }
    }

    private fun sendEnvelope(type: String, payload: JSONObject) {
        val env = JSONObject().apply {
            put("v", 1)
            put("type", type)
            put("id", UUID.randomUUID().toString().take(12))
            put("ts", System.currentTimeMillis())
            put("payload", payload)
        }
        ws?.send(env.toString())
    }

    private fun randomNonce(): String {
        val bytes = ByteArray(32)
        SecureRandom().nextBytes(bytes)
        return Base64.encodeToString(bytes, Base64.URL_SAFE or Base64.NO_WRAP or Base64.NO_PADDING)
    }
}
