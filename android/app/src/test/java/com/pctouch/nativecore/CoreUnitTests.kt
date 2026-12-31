package com.pctouch.nativecore

import com.pctouch.nativecore.input.BinaryInputCodec
import com.pctouch.nativecore.input.ViewportCoordinateMapper
import com.pctouch.nativecore.security.DeviceIdentityStore
import org.json.JSONObject
import org.junit.Assert.*
import org.junit.Test
import java.io.File
import java.nio.ByteBuffer
import java.nio.ByteOrder
import java.security.KeyPairGenerator
import java.security.Signature
import java.security.spec.ECGenParameterSpec

class CoreUnitTests {
    @Test
    fun coordinateMapper_matchesSharedGoldenVectors() {
        val file = File("../../shared/schemas/coordinate-vectors.json")
        assertTrue("Missing shared golden vectors: ${file.absolutePath}", file.exists())
        val root = JSONObject(file.readText())
        val arr = root.getJSONArray("mobileToNormalized")
        for (i in 0 until arr.length()) {
            val vec = arr.getJSONObject(i)
            val inp = vec.getJSONObject("input")
            val exp = vec.getJSONObject("expected")
            val got = ViewportCoordinateMapper.mobileToNormalized(
                inp.getDouble("viewW"), inp.getDouble("viewH"),
                inp.getDouble("streamW"), inp.getDouble("streamH"),
                inp.getDouble("zoom"), inp.getDouble("panX"), inp.getDouble("panY"),
                inp.getDouble("touchX"), inp.getDouble("touchY")
            )
            assertEquals(vec.getString("name"), exp.getBoolean("inside"), got.inside)
            if (got.inside) {
                assertEquals(vec.getString("name") + " nx", exp.getDouble("nx"), got.nx, 1e-6)
                assertEquals(vec.getString("name") + " ny", exp.getDouble("ny"), got.ny, 1e-6)
            }
        }
    }

    @Test
    fun binaryInputCodec_encodesLittleEndianFramesCorrectly() {
        val abs = BinaryInputCodec.pointerAbs(BinaryInputCodec.FLAG_DOWN, BinaryInputCodec.BTN_LEFT, 0.25f, 0.75f)
        assertEquals(16, abs.size)
        val bb = ByteBuffer.wrap(abs).order(ByteOrder.LITTLE_ENDIAN)
        assertEquals(1.toByte(), bb.get(0))
        assertEquals(0x01.toByte(), bb.get(1))
        assertEquals(BinaryInputCodec.FLAG_DOWN.toShort(), bb.getShort(2))
        assertEquals(0.25f, bb.getFloat(8), 0f)
        assertEquals(0.75f, bb.getFloat(12), 0f)

        val rel = BinaryInputCodec.pointerRel(5000f, -5000f)
        val rb = ByteBuffer.wrap(rel).order(ByteOrder.LITTLE_ENDIAN)
        assertEquals(2000f, rb.getFloat(4), 0f)
        assertEquals(-2000f, rb.getFloat(8), 0f)

        val uni = BinaryInputCodec.keyUnicode("hi")
        assertEquals(8, uni.size)
        assertEquals(0x06.toByte(), uni[1])

        val relAll = BinaryInputCodec.releaseAll()
        assertArrayEquals(byteArrayOf(1, 0x07, 0, 0), relAll)
    }

    @Test
    fun ecdsaDerToP1363RoundTrip_verifiesWithJca() {
        val kpg = KeyPairGenerator.getInstance("EC")
        kpg.initialize(ECGenParameterSpec("secp256r1"))
        val kp = kpg.generateKeyPair()
        val msg = "pctouch-auth-test-v1".toByteArray(Charsets.UTF_8)

        val signer = Signature.getInstance("SHA256withECDSA")
        signer.initSign(kp.private)
        signer.update(msg)
        val der = signer.sign()

        val p1363 = DeviceIdentityStore.derToP1363(der, 32)
        assertEquals(64, p1363.size)

        val backToDer = DeviceIdentityStore.p1363ToDer(p1363)
        val verifier = Signature.getInstance("SHA256withECDSA")
        verifier.initVerify(kp.public)
        verifier.update(msg)
        assertTrue(verifier.verify(backToDer))
    }
}
