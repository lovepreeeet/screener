package com.pctouch.app.ui

import android.annotation.SuppressLint
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.compose.ui.viewinterop.AndroidView
import com.pctouch.app.UiState
import com.pctouch.nativecore.input.InteractionMode
import com.pctouch.nativecore.input.TouchGestureController
import org.webrtc.EglBase
import org.webrtc.RendererCommon
import org.webrtc.SurfaceViewRenderer

@SuppressLint("ClickableViewAccessibility")
@Composable
fun MirrorScreen(
    state: UiState,
    eglContext: EglBase.Context,
    gestureController: TouchGestureController,
    onAttachRenderer: (SurfaceViewRenderer) -> Unit,
    onToggleMode: () -> Unit,
    onResetZoom: () -> Unit,
    onSendText: (String) -> Unit,
    onSendSpecialKey: (Int, Boolean) -> Unit,
    onDisconnect: () -> Unit
) {
    var toolbarExpanded by remember { mutableStateOf(true) }
    var showKeyboardDialog by remember { mutableStateOf(false) }
    var typedText by remember { mutableStateOf("") }

    Box(modifier = Modifier.fillMaxSize().background(Color.Black)) {
        AndroidView(
            modifier = Modifier
                .fillMaxSize()
                .graphicsLayer {
                    scaleX = state.zoom
                    scaleY = state.zoom
                    translationX = state.panX
                    translationY = state.panY
                },
            factory = { ctx ->
                SurfaceViewRenderer(ctx).apply {
                    init(eglContext, null)
                    setScalingType(RendererCommon.ScalingType.SCALE_ASPECT_FIT)
                    setEnableHardwareScaler(true)
                    setOnTouchListener { v, ev ->
                        gestureController.viewWidth = v.width.toDouble()
                        gestureController.viewHeight = v.height.toDouble()
                        gestureController.onTouchEvent(ev)
                    }
                    onAttachRenderer(this)
                }
            },
            onRelease = { renderer -> renderer.release() }
        )

        // Floating toolbar
        Row(
            modifier = Modifier
                .align(Alignment.TopCenter)
                .systemBarsPadding()
                .padding(top = 8.dp),
            verticalAlignment = Alignment.CenterVertically
        ) {
            Surface(
                color = Color(0xCC11141A),
                shape = RoundedCornerShape(24.dp)
            ) {
                Row(
                    modifier = Modifier.padding(horizontal = 8.dp, vertical = 4.dp),
                    horizontalArrangement = Arrangement.spacedBy(4.dp),
                    verticalAlignment = Alignment.CenterVertically
                ) {
                    TextButton(onClick = { toolbarExpanded = !toolbarExpanded }) {
                        Text(if (toolbarExpanded) "Hide" else "Tools", color = Color(0xFF38BDF8), fontSize = 12.sp)
                    }
                    if (toolbarExpanded) {
                        TextButton(onClick = onToggleMode) {
                            Text(
                                if (state.interactionMode == InteractionMode.DIRECT_TOUCH) "Touch" else "Mouse",
                                color = Color.White,
                                fontSize = 12.sp
                            )
                        }
                        TextButton(onClick = { showKeyboardDialog = true }) {
                            Text("Keys", color = Color.White, fontSize = 12.sp)
                        }
                        TextButton(onClick = { onSendSpecialKey(0x01, false) }) {
                            Text("Esc", color = Color.White, fontSize = 12.sp)
                        }
                        TextButton(onClick = { onSendSpecialKey(0x5B, true) }) {
                            Text("Win", color = Color.White, fontSize = 12.sp)
                        }
                        if (state.zoom > 1.05f) {
                            TextButton(onClick = onResetZoom) {
                                Text("1x", color = Color(0xFFFACC15), fontSize = 12.sp)
                            }
                        }
                        TextButton(onClick = onDisconnect) {
                            Text("Disconnect", color = Color(0xFFF87171), fontSize = 12.sp)
                        }
                    }
                }
            }
        }

        // Status pill
        Surface(
            color = Color(0x99000000),
            shape = RoundedCornerShape(8.dp),
            modifier = Modifier.align(Alignment.BottomStart).padding(12.dp)
        ) {
            Text(
                "${state.activePcName} · ${state.connectionStatus}",
                color = Color(0xFFCBD5E1),
                fontSize = 11.sp,
                modifier = Modifier.padding(horizontal = 8.dp, vertical = 4.dp)
            )
        }
    }

    if (showKeyboardDialog) {
        AlertDialog(
            onDismissRequest = { showKeyboardDialog = false },
            title = { Text("Send Text / Keyboard") },
            text = {
                OutlinedTextField(
                    value = typedText,
                    onValueChange = { typedText = it },
                    placeholder = { Text("Type text to send to Windows...") },
                    singleLine = false,
                    modifier = Modifier.fillMaxWidth()
                )
            },
            confirmButton = {
                Button(onClick = {
                    onSendText(typedText)
                    typedText = ""
                    showKeyboardDialog = false
                }) { Text("Send") }
            },
            dismissButton = {
                Row {
                    TextButton(onClick = { onSendSpecialKey(0x0E, false) }) { Text("Bksp") }
                    TextButton(onClick = { onSendSpecialKey(0x1C, false) }) { Text("Enter") }
                }
            }
        )
    }
}
