package com.lanscreen.receiver

import org.json.JSONObject
import java.net.DatagramPacket
import java.net.DatagramSocket
import java.net.InetAddress
import java.net.NetworkInterface
import java.net.SocketTimeoutException

/**
 * 通过 UDP 广播自动发现同一局域网内的 Windows 主机。
 * 主机端监听 47810 端口，收到 LANSCREEN_DISCOVER 后回包告知视频端口。
 */
object Discovery {

    private const val DISCOVERY_PORT = 47810
    private const val PROBE = "LANSCREEN_DISCOVER"

    data class Host(val ip: String, val port: Int, val name: String)

    fun findHost(timeoutMs: Long): Host? {
        val socket = try {
            DatagramSocket()
        } catch (e: Exception) {
            return null
        }
        try {
            socket.broadcast = true
            socket.soTimeout = 500
            val targets = broadcastTargets()
            if (targets.isEmpty()) return null

            val payload = PROBE.toByteArray(Charsets.UTF_8)
            val deadline = System.currentTimeMillis() + timeoutMs
            var lastSend = 0L
            val buf = ByteArray(2048)

            while (System.currentTimeMillis() < deadline) {
                val now = System.currentTimeMillis()
                if (now - lastSend >= 500) {
                    for (target in targets) {
                        try {
                            socket.send(DatagramPacket(payload, payload.size, target, DISCOVERY_PORT))
                        } catch (_: Exception) {
                        }
                    }
                    lastSend = now
                }

                val packet = DatagramPacket(buf, buf.size)
                try {
                    socket.receive(packet)
                } catch (_: SocketTimeoutException) {
                    continue
                } catch (_: Exception) {
                    break
                }

                val text = String(packet.data, 0, packet.length, Charsets.UTF_8).trim()
                val host = parse(text, packet.address?.hostAddress ?: "")
                if (host != null) return host
            }
        } finally {
            socket.close()
        }
        return null
    }

    private fun broadcastTargets(): List<InetAddress> {
        val list = ArrayList<InetAddress>()
        try {
            list.add(InetAddress.getByName("255.255.255.255"))
        } catch (_: Exception) {
        }
        try {
            for (nif in NetworkInterface.getNetworkInterfaces()) {
                if (!nif.isUp || nif.isLoopback) continue
                for (ia in nif.interfaceAddresses) {
                    val broadcast = ia.broadcast ?: continue
                    if (!list.contains(broadcast)) list.add(broadcast)
                }
            }
        } catch (_: Exception) {
        }
        return list
    }

    private fun parse(text: String, ip: String): Host? {
        return try {
            val obj = JSONObject(text)
            if (obj.optString("app") != "lanscreen") return null
            Host(
                ip = ip,
                port = obj.optInt("port", 47811),
                name = obj.optString("name", "Windows PC")
            )
        } catch (_: Exception) {
            null
        }
    }
}
