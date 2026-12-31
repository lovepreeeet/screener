package com.pctouch.nativecore.input

import java.nio.ByteBuffer
import java.nio.ByteOrder

/**
 * Little-endian binary encoder matching shared/protocol/datachannel-v1.md (opcodes 0x01..0x07).
 */
object BinaryInputCodec {
    private const val VERSION: Byte = 1

    const val FLAG_MOVE: Int = 1 shl 0
    const val FLAG_DOWN: Int = 1 shl 1
    const val FLAG_UP: Int = 1 shl 2
    const val FLAG_CANCEL: Int = 1 shl 3

    const val BTN_NONE: Byte = 0
    const val BTN_LEFT: Byte = 1
    const val BTN_RIGHT: Byte = 2
    const val BTN_MIDDLE: Byte = 3

    const val ACTION_UP: Byte = 0
    const val ACTION_DOWN: Byte = 1
    const val ACTION_CLICK: Byte = 2
    const val ACTION_DOUBLE_CLICK: Byte = 3

    fun pointerAbs(flags: Int, button: Byte, nx: Float, ny: Float): ByteArray {
        val buf = ByteBuffer.allocate(16).order(ByteOrder.LITTLE_ENDIAN)
        buf.put(VERSION)
        buf.put(0x01.toByte())
        buf.putShort(flags.toShort())
        buf.put(button)
        buf.put(0); buf.put(0); buf.put(0)
        buf.putFloat(nx.coerceIn(0f, 1f))
        buf.putFloat(ny.coerceIn(0f, 1f))
        return buf.array()
    }

    fun pointerRel(dx: Float, dy: Float): ByteArray {
        val buf = ByteBuffer.allocate(12).order(ByteOrder.LITTLE_ENDIAN)
        buf.put(VERSION)
        buf.put(0x02.toByte())
        buf.putShort(0)
        buf.putFloat(dx.coerceIn(-2000f, 2000f))
        buf.putFloat(dy.coerceIn(-2000f, 2000f))
        return buf.array()
    }

    fun mouseButton(button: Byte, action: Byte): ByteArray {
        val buf = ByteBuffer.allocate(8).order(ByteOrder.LITTLE_ENDIAN)
        buf.put(VERSION)
        buf.put(0x03.toByte())
        buf.putShort(0)
        buf.put(button)
        buf.put(action)
        buf.putShort(0)
        return buf.array()
    }

    fun wheelScroll(deltaX: Float, deltaY: Float): ByteArray {
        val buf = ByteBuffer.allocate(12).order(ByteOrder.LITTLE_ENDIAN)
        buf.put(VERSION)
        buf.put(0x04.toByte())
        buf.putShort(0)
        buf.putFloat(deltaX.coerceIn(-1200f, 1200f))
        buf.putFloat(deltaY.coerceIn(-1200f, 1200f))
        return buf.array()
    }

    fun keyScancode(scanCode: Int, isExtended: Boolean, isDown: Boolean, modifiers: Int = 0): ByteArray {
        val buf = ByteBuffer.allocate(8).order(ByteOrder.LITTLE_ENDIAN)
        buf.put(VERSION)
        buf.put(0x05.toByte())
        buf.putShort(if (isExtended) 1 else 0)
        buf.putShort(scanCode.toShort())
        buf.put(if (isDown) 1 else 0)
        buf.put(modifiers.toByte())
        return buf.array()
    }

    fun keyUnicode(text: String): ByteArray {
        val utf8 = text.toByteArray(Charsets.UTF_8)
        require(utf8.isNotEmpty() && utf8.size <= 256) { "UTF-8 length must be 1..256" }
        val buf = ByteBuffer.allocate(6 + utf8.size).order(ByteOrder.LITTLE_ENDIAN)
        buf.put(VERSION)
        buf.put(0x06.toByte())
        buf.putShort(0)
        buf.putShort(utf8.size.toShort())
        buf.put(utf8)
        return buf.array()
    }

    fun releaseAll(): ByteArray = byteArrayOf(VERSION, 0x07, 0, 0)
}
