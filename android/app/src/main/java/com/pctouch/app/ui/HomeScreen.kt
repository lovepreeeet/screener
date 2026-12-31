package com.pctouch.app.ui

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.pctouch.app.UiState
import com.pctouch.nativecore.security.PairedPc

private val BgDark = Color(0xFF11141A)
private val CardDark = Color(0xFF191F2A)
private val Accent = Color(0xFF38BDF8)

@Composable
fun HomeScreen(
    state: UiState,
    onScanQr: () -> Unit,
    onPasteQr: (String) -> Unit,
    onDiscover: () -> Unit,
    onConnect: (PairedPc) -> Unit,
    onRemove: (String) -> Unit,
    onProfileChange: (String, Int) -> Unit
) {
    var showPasteDialog by remember { mutableStateOf(false) }
    var pasteText by remember { mutableStateOf("") }

    Column(
        modifier = Modifier
            .fillMaxSize()
            .background(BgDark)
            .systemBarsPadding()
            .padding(20.dp)
    ) {
        Text("PC-Touch", fontSize = 28.sp, fontWeight = FontWeight.Bold, color = Color.White)
        Text("Wireless Touchscreen · Mode A (Local Wi-Fi)", fontSize = 13.sp, color = Color(0xFF94A3B8))

        Spacer(Modifier.height(16.dp))

        state.statusBanner?.let { banner ->
            Surface(
                color = Color(0xFF1E293B),
                shape = RoundedCornerShape(10.dp),
                modifier = Modifier.fillMaxWidth().padding(bottom = 12.dp)
            ) {
                Text(banner, color = Accent, modifier = Modifier.padding(12.dp), fontSize = 13.sp)
            }
        }

        Row(horizontalArrangement = Arrangement.spacedBy(10.dp), modifier = Modifier.fillMaxWidth()) {
            Button(onClick = onScanQr, modifier = Modifier.weight(1f)) {
                Text("Scan PC QR")
            }
            OutlinedButton(onClick = { showPasteDialog = true }, modifier = Modifier.weight(1f)) {
                Text("Paste QR JSON", color = Color.White)
            }
        }

        Spacer(Modifier.height(16.dp))

        // Stream settings card
        Surface(color = CardDark, shape = RoundedCornerShape(12.dp), modifier = Modifier.fillMaxWidth()) {
            Column(Modifier.padding(14.dp)) {
                Text("Stream Profile", fontWeight = FontWeight.SemiBold, color = Color.White)
                Spacer(Modifier.height(8.dp))
                Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    listOf("720p", "1080p", "1440p").forEach { res ->
                        FilterChip(
                            selected = state.resolutionPreset == res,
                            onClick = { onProfileChange(res, state.fpsPreset) },
                            label = { Text(res) }
                        )
                    }
                }
                Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    listOf(15, 30, 60).forEach { fps ->
                        FilterChip(
                            selected = state.fpsPreset == fps,
                            onClick = { onProfileChange(state.resolutionPreset, fps) },
                            label = { Text("${fps} FPS") }
                        )
                    }
                }
            }
        }

        Spacer(Modifier.height(16.dp))

        Row(
            modifier = Modifier.fillMaxWidth(),
            horizontalArrangement = Arrangement.SpaceBetween,
            verticalAlignment = Alignment.CenterVertically
        ) {
            Text("Paired PCs", fontSize = 16.sp, fontWeight = FontWeight.SemiBold, color = Color.White)
            TextButton(onClick = onDiscover) {
                Text(if (state.isDiscovering) "Scanning..." else "Scan Wi-Fi")
            }
        }

        LazyColumn(verticalArrangement = Arrangement.spacedBy(10.dp), modifier = Modifier.weight(1f)) {
            if (state.pairedPcs.isEmpty()) {
                item {
                    Surface(color = CardDark, shape = RoundedCornerShape(12.dp), modifier = Modifier.fillMaxWidth()) {
                        Text(
                            "No paired PCs yet.\nOpen PC-Touch on Windows and tap Scan PC QR.",
                            color = Color(0xFF94A3B8),
                            modifier = Modifier.padding(16.dp),
                            fontSize = 14.sp
                        )
                    }
                }
            } else {
                items(state.pairedPcs, key = { it.pcId }) { pc ->
                    Surface(color = CardDark, shape = RoundedCornerShape(12.dp), modifier = Modifier.fillMaxWidth()) {
                        Row(
                            modifier = Modifier.padding(14.dp),
                            verticalAlignment = Alignment.CenterVertically,
                            horizontalArrangement = Arrangement.SpaceBetween
                        ) {
                            Column(Modifier.weight(1f)) {
                                Text(pc.pcName, color = Color.White, fontWeight = FontWeight.SemiBold)
                                Text(pc.lanUrls.firstOrNull() ?: "No LAN URL", color = Color(0xFF94A3B8), fontSize = 12.sp)
                            }
                            Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                                TextButton(onClick = { onRemove(pc.pcId) }) { Text("Unpair", color = Color(0xFFF87171)) }
                                Button(onClick = { onConnect(pc) }) { Text("Connect") }
                            }
                        }
                    }
                }
            }

            if (state.discoveredPcs.isNotEmpty()) {
                item {
                    Spacer(Modifier.height(8.dp))
                    Text("Discovered on LAN", fontSize = 14.sp, color = Color(0xFF94A3B8))
                }
                items(state.discoveredPcs, key = { it.pcId }) { d ->
                    Surface(color = CardDark, shape = RoundedCornerShape(10.dp), modifier = Modifier.fillMaxWidth()) {
                        Column(Modifier.padding(12.dp)) {
                            Text(d.pcName, color = Color.White, fontWeight = FontWeight.Medium)
                            Text(d.lanUrls.firstOrNull() ?: "", color = Color(0xFF94A3B8), fontSize = 11.sp)
                        }
                    }
                }
            }
        }
    }

    if (showPasteDialog) {
        AlertDialog(
            onDismissRequest = { showPasteDialog = false },
            title = { Text("Paste Pairing QR JSON") },
            text = {
                OutlinedTextField(
                    value = pasteText,
                    onValueChange = { pasteText = it },
                    placeholder = { Text("{\"v\":1,\"pcId\":...}") },
                    modifier = Modifier.fillMaxWidth().height(120.dp)
                )
            },
            confirmButton = {
                Button(onClick = {
                    onPasteQr(pasteText.trim())
                    pasteText = ""
                    showPasteDialog = false
                }) { Text("Pair") }
            },
            dismissButton = {
                TextButton(onClick = { showPasteDialog = false }) { Text("Cancel") }
            }
        )
    }
}
