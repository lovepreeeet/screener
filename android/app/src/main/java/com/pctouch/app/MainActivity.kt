package com.pctouch.app

import android.os.Bundle
import android.view.KeyEvent
import android.view.WindowManager
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.activity.viewModels
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.darkColorScheme
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.core.view.WindowCompat
import androidx.core.view.WindowInsetsCompat
import androidx.core.view.WindowInsetsControllerCompat
import com.journeyapps.barcodescanner.ScanContract
import com.journeyapps.barcodescanner.ScanOptions
import com.pctouch.app.ui.HomeScreen
import com.pctouch.app.ui.MirrorScreen

class MainActivity : ComponentActivity() {
    private val vm: PcTouchViewModel by viewModels()

    private val qrLauncher = registerForActivityResult(ScanContract()) { result ->
        result.contents?.let { vm.pairWithQrJson(it) }
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        WindowCompat.setDecorFitsSystemWindows(window, false)
        window.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)

        setContent {
            MaterialTheme(colorScheme = darkColorScheme()) {
                val state by vm.state.collectAsState()
                setImmersiveMode(state.isStreaming)
                if (state.isStreaming) {
                    MirrorScreen(
                        state = state,
                        eglContext = vm.eglContext,
                        gestureController = vm.gestureController,
                        onAttachRenderer = { vm.attachRenderer(it) },
                        onToggleMode = { vm.toggleInteractionMode() },
                        onResetZoom = { vm.gestureController.resetZoom() },
                        onSendText = { vm.sendUnicodeText(it) },
                        onSendSpecialKey = { sc, ext -> vm.sendSpecialScancode(sc, ext) },
                        onDisconnect = { vm.disconnect() }
                    )
                } else {
                    HomeScreen(
                        state = state,
                        onScanQr = {
                            val opts = ScanOptions()
                                .setDesiredBarcodeFormats(ScanOptions.QR_CODE)
                                .setPrompt("Scan the QR code in PC-Touch on Windows")
                                .setBeepEnabled(false)
                            qrLauncher.launch(opts)
                        },
                        onPasteQr = { vm.pairWithQrJson(it) },
                        onDiscover = { vm.discoverLan() },
                        onConnect = { vm.connect(it) },
                        onRemove = { vm.removePairedPc(it) },
                        onProfileChange = { res, fps -> vm.setStreamProfile(res, fps) }
                    )
                }
            }
        }
    }

    private fun setImmersiveMode(enabled: Boolean) {
        val controller = WindowInsetsControllerCompat(window, window.decorView)
        if (enabled) {
            controller.hide(WindowInsetsCompat.Type.systemBars())
            controller.systemBarsBehavior = WindowInsetsControllerCompat.BEHAVIOR_SHOW_TRANSIENT_BARS_BY_SWIPE
        } else {
            controller.show(WindowInsetsCompat.Type.systemBars())
        }
    }

    override fun dispatchKeyEvent(event: KeyEvent): Boolean {
        if (vm.handleHardwareKey(event)) return true
        return super.dispatchKeyEvent(event)
    }

    override fun onPause() {
        super.onPause()
        vm.onAppBackground()
    }

    override fun onResume() {
        super.onResume()
        vm.onAppForeground()
    }
}
