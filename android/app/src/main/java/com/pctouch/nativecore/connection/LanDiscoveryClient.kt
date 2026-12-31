package com.pctouch.nativecore.connection

import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import org.json.JSONObject
import java.net.DatagramPacket
import java.net.DatagramSocket
import java.net.InetAddress

data class DiscoveredPc(
    val pcId: String,
    val pcName: String,
    val certFp: String,
    val lanUrls: List<String>
)

/**
 * Offline LAN discovery via UDP broadcast probe on port 41953 (matches Windows LanDiscoveryService).
 */
object LanDiscoveryClient {
    private const val DISCOVERY_PORT = 41953
    private const val PROBE = "PCTOUCH_DISCOVER_V1"

    suspend fun discover(timeoutMs: Int = 1500): List<DiscoveredPc> = withContext(Dispatchers.IO) {
        val found = LinkedHashMap<String, DiscoveredPc>()
        DatagramSocket().use { socket ->
            socket.broadcast = true
            socket.soTimeout = timeoutMs
            val probeBytes = PROBE.toByteArray(Charsets.UTF_8)
            val packet = DatagramPacket(probeBytes, probeBytes.size, InetAddress.getByName("255.255.255.255"), DISCOVERY_PORT)
            try {
                socket.send(packet)
            } catch (_: Exception) {
                return@withContext emptyList()
            }

            val buf = ByteArray(4096)
            val endAt = System.currentTimeMillis() + timeoutMs
            while (System.currentTimeMillis() < endAt) {
                try {
                    val reply = DatagramPacket(buf, buf.size)
                    socket.receive(reply)
                    val json = JSONObject(String(reply.data, 0, reply.length, Charsets.UTF_8))
                    val urls = json.getJSONArray("lanUrls")
                    val pc = DiscoveredPc(
                        pcId = json.getString("pcId"),
                        pcName = json.getString("pcName"),
                        certFp = json.getString("certFp"),
                        lanUrls = (0 until urls.length()).map { urls.getString(it) }
                    )
                    found[pc.pcId] = pc
                } catch (_: Exception) {
                    break
                }
            }
        }
        found.values.toList()
    }
}
