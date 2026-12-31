package com.pctouch.nativecore.input

import android.os.Handler
import android.os.Looper
import android.view.KeyEvent
import android.view.MotionEvent
import kotlin.math.hypot

enum class InteractionMode {
    DIRECT_TOUCH,
    MOUSE
}

/**
 * Recognizes all required PC-Touch gestures:
 * - Single tap -> Left click
 * - Double tap -> Double click
 * - Long press -> Right click
 * - Single-finger drag -> Click & drag (Direct) or cursor move (Mouse)
 * - Two-finger swipe -> Scroll (vertical/horizontal)
 * - Pinch -> Local viewport zoom/pan
 */
class TouchGestureController(
    private val sendInput: (ByteArray) -> Unit,
    private val onZoomPanChanged: (zoom: Float, panX: Float, panY: Float) -> Unit
) {
    var mode: InteractionMode = InteractionMode.DIRECT_TOUCH
    var viewWidth: Double = 1.0
    var viewHeight: Double = 1.0
    var streamWidth: Double = 1920.0
    var streamHeight: Double = 1080.0

    var zoom: Float = 1f
        private set
    var panX: Float = 0f
        private set
    var panY: Float = 0f
        private set

    private val handler = Handler(Looper.getMainLooper())
    private var downTime = 0L
    private var downX = 0f
    private var downY = 0f
    private var lastX = 0f
    private var lastY = 0f
    private var lastTapTime = 0L
    private var lastTapX = 0f
    private var lastTapY = 0f
    private var isDragging = false
    private var longPressFired = false
    private var multiTouchActive = false
    private var lastPinchDist = 0f
    private var lastMidX = 0f
    private var lastMidY = 0f

    private val longPressRunnable = Runnable {
        if (!isDragging && !multiTouchActive) {
            longPressFired = true
            if (mode == InteractionMode.DIRECT_TOUCH) {
                val p = mapPoint(downX, downY)
                if (p.inside) {
                    sendInput(BinaryInputCodec.pointerAbs(BinaryInputCodec.FLAG_MOVE, BinaryInputCodec.BTN_NONE, p.nx.toFloat(), p.ny.toFloat()))
                    sendInput(BinaryInputCodec.mouseButton(BinaryInputCodec.BTN_RIGHT, BinaryInputCodec.ACTION_CLICK))
                }
            } else {
                sendInput(BinaryInputCodec.mouseButton(BinaryInputCodec.BTN_RIGHT, BinaryInputCodec.ACTION_CLICK))
            }
        }
    }

    fun resetZoom() {
        zoom = 1f; panX = 0f; panY = 0f
        onZoomPanChanged(zoom, panX, panY)
    }

    fun onTouchEvent(event: MotionEvent): Boolean {
        when (event.actionMasked) {
            MotionEvent.ACTION_DOWN -> {
                downTime = event.eventTime
                downX = event.x; downY = event.y
                lastX = event.x; lastY = event.y
                isDragging = false
                longPressFired = false
                multiTouchActive = false
                handler.removeCallbacks(longPressRunnable)
                handler.postDelayed(longPressRunnable, 450L)
                return true
            }

            MotionEvent.ACTION_POINTER_DOWN -> {
                handler.removeCallbacks(longPressRunnable)
                if (isDragging) {
                    sendInput(BinaryInputCodec.releaseAll())
                    isDragging = false
                }
                multiTouchActive = true
                if (event.pointerCount == 2) {
                    lastPinchDist = pointerDistance(event)
                    lastMidX = (event.getX(0) + event.getX(1)) / 2f
                    lastMidY = (event.getY(0) + event.getY(1)) / 2f
                }
                return true
            }

            MotionEvent.ACTION_MOVE -> {
                if (multiTouchActive && event.pointerCount >= 2) {
                    val dist = pointerDistance(event)
                    val midX = (event.getX(0) + event.getX(1)) / 2f
                    val midY = (event.getY(0) + event.getY(1)) / 2f
                    val dMidX = midX - lastMidX
                    val dMidY = midY - lastMidY
                    val distDelta = kotlin.math.abs(dist - lastPinchDist)

                    if (distDelta > 10f && lastPinchDist > 1f) {
                        // Pinch zoom
                        val factor = dist / lastPinchDist
                        zoom = (zoom * factor).coerceIn(1f, 4f)
                        if (zoom <= 1.02f) { panX = 0f; panY = 0f }
                        onZoomPanChanged(zoom, panX, panY)
                    } else if (zoom > 1.05f) {
                        // Pan while zoomed
                        panX += dMidX; panY += dMidY
                        onZoomPanChanged(zoom, panX, panY)
                    } else {
                        // Two-finger swipe -> Windows scroll wheel
                        sendInput(BinaryInputCodec.wheelScroll(-dMidX * 1.5f, dMidY * 2.5f))
                    }
                    lastPinchDist = dist
                    lastMidX = midX; lastMidY = midY
                    return true
                }

                if (longPressFired || multiTouchActive) return true

                val moveDist = hypot(event.x - downX, event.y - downY)
                if (!isDragging && moveDist > 14f) {
                    isDragging = true
                    handler.removeCallbacks(longPressRunnable)
                    if (mode == InteractionMode.DIRECT_TOUCH) {
                        val p = mapPoint(downX, downY)
                        if (p.inside) {
                            sendInput(BinaryInputCodec.pointerAbs(BinaryInputCodec.FLAG_DOWN, BinaryInputCodec.BTN_LEFT, p.nx.toFloat(), p.ny.toFloat()))
                        }
                    }
                }

                if (isDragging) {
                    if (mode == InteractionMode.DIRECT_TOUCH) {
                        val p = mapPoint(event.x, event.y)
                        if (p.inside) {
                            sendInput(BinaryInputCodec.pointerAbs(BinaryInputCodec.FLAG_MOVE, BinaryInputCodec.BTN_LEFT, p.nx.toFloat(), p.ny.toFloat()))
                        }
                    } else {
                        val dx = (event.x - lastX) * 1.35f
                        val dy = (event.y - lastY) * 1.35f
                        sendInput(BinaryInputCodec.pointerRel(dx, dy))
                    }
                }
                lastX = event.x; lastY = event.y
                return true
            }

            MotionEvent.ACTION_UP -> {
                handler.removeCallbacks(longPressRunnable)
                if (multiTouchActive || longPressFired) {
                    multiTouchActive = false
                    return true
                }
                if (isDragging) {
                    if (mode == InteractionMode.DIRECT_TOUCH) {
                        val p = mapPoint(event.x, event.y)
                        if (p.inside) {
                            sendInput(BinaryInputCodec.pointerAbs(BinaryInputCodec.FLAG_UP, BinaryInputCodec.BTN_LEFT, p.nx.toFloat(), p.ny.toFloat()))
                        } else {
                            sendInput(BinaryInputCodec.mouseButton(BinaryInputCodec.BTN_LEFT, BinaryInputCodec.ACTION_UP))
                        }
                    }
                    isDragging = false
                    return true
                }

                // Tap or Double Tap
                val isDouble = (event.eventTime - lastTapTime) < 300L && hypot(event.x - lastTapX, event.y - lastTapY) < 48f
                lastTapTime = event.eventTime
                lastTapX = event.x; lastTapY = event.y
                val action = if (isDouble) BinaryInputCodec.ACTION_DOUBLE_CLICK else BinaryInputCodec.ACTION_CLICK

                if (mode == InteractionMode.DIRECT_TOUCH) {
                    val p = mapPoint(event.x, event.y)
                    if (p.inside) {
                        sendInput(BinaryInputCodec.pointerAbs(BinaryInputCodec.FLAG_MOVE, BinaryInputCodec.BTN_NONE, p.nx.toFloat(), p.ny.toFloat()))
                        sendInput(BinaryInputCodec.mouseButton(BinaryInputCodec.BTN_LEFT, action))
                    }
                } else {
                    sendInput(BinaryInputCodec.mouseButton(BinaryInputCodec.BTN_LEFT, action))
                }
                return true
            }

            MotionEvent.ACTION_CANCEL -> {
                handler.removeCallbacks(longPressRunnable)
                isDragging = false
                multiTouchActive = false
                sendInput(BinaryInputCodec.releaseAll())
                return true
            }
        }
        return false
    }

    fun handleHardwareKey(event: KeyEvent): Boolean {
        val isDown = event.action == KeyEvent.ACTION_DOWN
        if (event.action != KeyEvent.ACTION_DOWN && event.action != KeyEvent.ACTION_UP) return false

        val mapped = mapAndroidKeyToWinScancode(event.keyCode)
        if (mapped != null) {
            sendInput(BinaryInputCodec.keyScancode(mapped.first, mapped.second, isDown))
            return true
        }
        if (isDown && event.unicodeChar != 0) {
            sendInput(BinaryInputCodec.keyUnicode(event.unicodeChar.toChar().toString()))
            return true
        }
        return false
    }

    private fun mapPoint(x: Float, y: Float) = ViewportCoordinateMapper.mobileToNormalized(
        viewWidth, viewHeight, streamWidth, streamHeight, zoom.toDouble(), panX.toDouble(), panY.toDouble(), x.toDouble(), y.toDouble()
    )

    private fun pointerDistance(event: MotionEvent): Float =
        hypot(event.getX(0) - event.getX(1), event.getY(0) - event.getY(1))

    companion object {
        fun mapAndroidKeyToWinScancode(keyCode: Int): Pair<Int, Boolean>? = when (keyCode) {
            KeyEvent.KEYCODE_ENTER -> 0x1C to false
            KeyEvent.KEYCODE_DEL -> 0x0E to false
            KeyEvent.KEYCODE_TAB -> 0x0F to false
            KeyEvent.KEYCODE_SPACE -> 0x39 to false
            KeyEvent.KEYCODE_ESCAPE -> 0x01 to false
            KeyEvent.KEYCODE_CTRL_LEFT -> 0x1D to false
            KeyEvent.KEYCODE_CTRL_RIGHT -> 0x1D to true
            KeyEvent.KEYCODE_SHIFT_LEFT -> 0x2A to false
            KeyEvent.KEYCODE_SHIFT_RIGHT -> 0x36 to false
            KeyEvent.KEYCODE_ALT_LEFT -> 0x38 to false
            KeyEvent.KEYCODE_ALT_RIGHT -> 0x38 to true
            KeyEvent.KEYCODE_META_LEFT -> 0x5B to true
            KeyEvent.KEYCODE_DPAD_UP -> 0x48 to true
            KeyEvent.KEYCODE_DPAD_DOWN -> 0x50 to true
            KeyEvent.KEYCODE_DPAD_LEFT -> 0x4B to true
            KeyEvent.KEYCODE_DPAD_RIGHT -> 0x4D to true
            KeyEvent.KEYCODE_FORWARD_DEL -> 0x53 to true
            else -> null
        }
    }
}
