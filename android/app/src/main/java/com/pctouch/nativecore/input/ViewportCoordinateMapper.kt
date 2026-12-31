package com.pctouch.nativecore.input

import kotlin.math.min

data class NormalizedPoint(val inside: Boolean, val nx: Double = 0.0, val ny: Double = 0.0)

/**
 * Pure Kotlin implementation matching shared/protocol/coordinate-mapping.md
 * and verified against shared/schemas/coordinate-vectors.json.
 */
object ViewportCoordinateMapper {
    fun mobileToNormalized(
        viewW: Double,
        viewH: Double,
        streamW: Double,
        streamH: Double,
        zoom: Double,
        panX: Double,
        panY: Double,
        touchX: Double,
        touchY: Double
    ): NormalizedPoint {
        if (viewW <= 0.0 || viewH <= 0.0 || streamW <= 0.0 || streamH <= 0.0 || zoom <= 0.0) {
            return NormalizedPoint(false)
        }
        val fitScale = min(viewW / streamW, viewH / streamH)
        val imgW = streamW * fitScale
        val imgH = streamH * fitScale
        val originX = (viewW - imgW) / 2.0
        val originY = (viewH - imgH) / 2.0

        val centerX = viewW / 2.0
        val centerY = viewH / 2.0

        val unzoomedX = (touchX - centerX - panX) / zoom + centerX
        val unzoomedY = (touchY - centerY - panY) / zoom + centerY

        val nx = (unzoomedX - originX) / imgW
        val ny = (unzoomedY - originY) / imgH

        val inside = nx in 0.0..1.0 && ny in 0.0..1.0
        return if (inside) NormalizedPoint(true, nx, ny) else NormalizedPoint(false)
    }
}
