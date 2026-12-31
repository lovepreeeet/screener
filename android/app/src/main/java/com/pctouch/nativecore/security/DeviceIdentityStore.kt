package com.pctouch.nativecore.security

import android.content.Context
import android.security.keystore.KeyGenParameterSpec
import android.security.keystore.KeyProperties
import android.util.Base64
import org.json.JSONArray
import org.json.JSONObject
import java.security.KeyFactory
import java.security.KeyPairGenerator
import java.security.KeyStore
import java.security.MessageDigest
import java.security.Signature
import java.security.cert.X509Certificate
import java.security.spec.ECGenParameterSpec
import java.security.spec.X509EncodedKeySpec
import javax.net.ssl.SSLContext
import javax.net.ssl.SSLSocketFactory
import javax.net.ssl.TrustManager
import javax.net.ssl.X509TrustManager

data class PairedPc(
    val pcId: String,
    val pcName: String,
    val pairedDeviceId: String,
    val pcPubKeySpkiBase64: String,
    val certFingerprint: String,
    val lanUrls: List<String>,
    val remoteUrl: String?
)

/**
 * Stores the mobile ECDSA P-256 identity key inside Android Keystore and paired PC records.
 * Converts ASN.1 DER signatures to IEEE P1363 raw (r || s) 64-byte format to match Windows CNG.
 */
class DeviceIdentityStore(context: Context) {
    private val prefs = context.getSharedPreferences("pctouch_trust", Context.MODE_PRIVATE)
    private val alias = "pctouch_device_ecdsa_p256"

    init {
        ensureKeyPair()
    }

    private fun ensureKeyPair() {
        val ks = KeyStore.getInstance("AndroidKeyStore").apply { load(null) }
        if (ks.containsAlias(alias)) return
        val kpg = KeyPairGenerator.getInstance(KeyProperties.KEY_ALGORITHM_EC, "AndroidKeyStore")
        val spec = KeyGenParameterSpec.Builder(alias, KeyProperties.PURPOSE_SIGN or KeyProperties.PURPOSE_VERIFY)
            .setAlgorithmParameterSpec(ECGenParameterSpec("secp256r1"))
            .setDigests(KeyProperties.DIGEST_SHA256)
            .build()
        kpg.initialize(spec)
        kpg.generateKeyPair()
    }

    fun getPublicKeySpkiBase64(): String {
        val ks = KeyStore.getInstance("AndroidKeyStore").apply { load(null) }
        val pub = ks.getCertificate(alias).publicKey
        return Base64.encodeToString(pub.encoded, Base64.NO_WRAP)
    }

    fun signP1363(data: ByteArray): String {
        val ks = KeyStore.getInstance("AndroidKeyStore").apply { load(null) }
        val priv = ks.getKey(alias, null) as java.security.PrivateKey
        val sig = Signature.getInstance("SHA256withECDSA")
        sig.initSign(priv)
        sig.update(data)
        val der = sig.sign()
        return Base64.encodeToString(derToP1363(der, 32), Base64.NO_WRAP)
    }

    fun verifyPcSignatureP1363(pcPubKeySpkiBase64: String, data: ByteArray, sigP1363Base64: String): Boolean = try {
        val spki = Base64.decode(pcPubKeySpkiBase64, Base64.DEFAULT)
        val pubKey = KeyFactory.getInstance("EC").generatePublic(X509EncodedKeySpec(spki))
        val raw = Base64.decode(sigP1363Base64, Base64.DEFAULT)
        val der = p1363ToDer(raw)
        val sig = Signature.getInstance("SHA256withECDSA")
        sig.initVerify(pubKey)
        sig.update(data)
        sig.verify(der)
    } catch (_: Exception) {
        false
    }

    fun getPairedPcs(): List<PairedPc> {
        val raw = prefs.getString("pcs", "[]") ?: "[]"
        val arr = JSONArray(raw)
        return (0 until arr.length()).map { i ->
            val o = arr.getJSONObject(i)
            val urls = o.getJSONArray("lanUrls")
            PairedPc(
                pcId = o.getString("pcId"),
                pcName = o.getString("pcName"),
                pairedDeviceId = o.getString("pairedDeviceId"),
                pcPubKeySpkiBase64 = o.getString("pcPubKey"),
                certFingerprint = o.getString("certFp"),
                lanUrls = (0 until urls.length()).map { urls.getString(it) },
                remoteUrl = o.optString("remoteUrl", "").ifBlank { null }
            )
        }
    }

    fun savePairedPc(pc: PairedPc) {
        val list = getPairedPcs().filterNot { it.pcId == pc.pcId } + pc
        val arr = JSONArray()
        list.forEach {
            arr.put(JSONObject().apply {
                put("pcId", it.pcId)
                put("pcName", it.pcName)
                put("pairedDeviceId", it.pairedDeviceId)
                put("pcPubKey", it.pcPubKeySpkiBase64)
                put("certFp", it.certFingerprint)
                put("lanUrls", JSONArray(it.lanUrls))
                put("remoteUrl", it.remoteUrl ?: JSONObject.NULL)
            })
        }
        prefs.edit().putString("pcs", arr.toString()).apply()
    }

    fun removePairedPc(pcId: String) {
        val list = getPairedPcs().filterNot { it.pcId == pcId }
        val arr = JSONArray()
        list.forEach {
            arr.put(JSONObject().apply {
                put("pcId", it.pcId)
                put("pcName", it.pcName)
                put("pairedDeviceId", it.pairedDeviceId)
                put("pcPubKey", it.pcPubKeySpkiBase64)
                put("certFp", it.certFingerprint)
                put("lanUrls", JSONArray(it.lanUrls))
                put("remoteUrl", it.remoteUrl ?: JSONObject.NULL)
            })
        }
        prefs.edit().putString("pcs", arr.toString()).apply()
    }

    companion object {
        fun buildPinnedSslSocketFactory(expectedCertFp: String): Pair<SSLSocketFactory, X509TrustManager> {
            val normalizedExpected = expectedCertFp.removePrefix("SHA256:").replace(":", "").uppercase()
            val trustManager = object : X509TrustManager {
                override fun checkClientTrusted(chain: Array<X509Certificate>, authType: String) {}
                override fun checkServerTrusted(chain: Array<X509Certificate>, authType: String) {
                    val cert = chain.firstOrNull() ?: throw SecurityException("Empty certificate chain")
                    val digest = MessageDigest.getInstance("SHA-256").digest(cert.encoded)
                    val actual = digest.joinToString("") { "%02X".format(it) }
                    if (!actual.equals(normalizedExpected, ignoreCase = true)) {
                        throw SecurityException("Pinned TLS fingerprint mismatch!")
                    }
                }
                override fun getAcceptedIssuers(): Array<X509Certificate> = emptyArray()
            }
            val ctx = SSLContext.getInstance("TLS")
            ctx.init(null, arrayOf<TrustManager>(trustManager), null)
            return ctx.socketFactory to trustManager
        }

        fun derToP1363(der: ByteArray, componentLen: Int = 32): ByteArray {
            require(der.size >= 8 && der[0] == 0x30.toByte()) { "Invalid DER sequence" }
            var idx = 2
            if ((der[1].toInt() and 0x80) != 0) idx = 2 + (der[1].toInt() and 0x7F)
            require(der[idx] == 0x02.toByte()) { "Missing R integer" }
            val rLen = der[idx + 1].toInt() and 0xFF
            val rStart = idx + 2
            idx = rStart + rLen
            require(der[idx] == 0x02.toByte()) { "Missing S integer" }
            val sLen = der[idx + 1].toInt() and 0xFF
            val sStart = idx + 2

            val out = ByteArray(componentLen * 2)
            copyIntFixed(der, rStart, rLen, out, 0, componentLen)
            copyIntFixed(der, sStart, sLen, out, componentLen, componentLen)
            return out
        }

        fun p1363ToDer(raw: ByteArray): ByteArray {
            require(raw.size == 64) { "Expected 64-byte P-256 signature" }
            val r = encodeDerInt(raw.copyOfRange(0, 32))
            val s = encodeDerInt(raw.copyOfRange(32, 64))
            val bodyLen = r.size + s.size
            val out = ByteArray(2 + bodyLen)
            out[0] = 0x30
            out[1] = bodyLen.toByte()
            System.arraycopy(r, 0, out, 2, r.size)
            System.arraycopy(s, 0, out, 2 + r.size, s.size)
            return out
        }

        private fun copyIntFixed(src: ByteArray, start: Int, len: Int, dst: ByteArray, dstOff: Int, width: Int) {
            var s = start
            var l = len
            while (l > 0 && src[s] == 0.toByte()) { s++; l-- }
            require(l <= width) { "Integer exceeds width" }
            System.arraycopy(src, s, dst, dstOff + (width - l), l)
        }

        private fun encodeDerInt(raw: ByteArray): ByteArray {
            var s = 0
            while (s < raw.size - 1 && raw[s] == 0.toByte()) s++
            val needsPad = (raw[s].toInt() and 0x80) != 0
            val len = (raw.size - s) + if (needsPad) 1 else 0
            val out = ByteArray(2 + len)
            out[0] = 0x02
            out[1] = len.toByte()
            System.arraycopy(raw, s, out, if (needsPad) 3 else 2, raw.size - s)
            return out
        }
    }
}
