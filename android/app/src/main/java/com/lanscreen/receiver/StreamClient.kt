package com.lanscreen.receiver

import android.media.MediaCodec
import android.media.MediaFormat
import android.os.Build
import android.view.Surface
import org.json.JSONObject
import java.io.BufferedInputStream
import java.io.DataInputStream
import java.io.IOException
import java.net.InetSocketAddress
import java.net.Socket
import java.nio.ByteBuffer

/**
 * 负责「发现 → 连接 → 收流 → 硬解 → 显示」的完整循环，断线自动重连。
 */
class StreamClient(private val onStatus: (String) -> Unit) {

    @Volatile
    private var running = false

    @Volatile
    private var surface: Surface? = null

    @Volatile
    private var targetWidth = 1280

    @Volatile
    private var targetHeight = 720

    private var thread: Thread? = null

    @Volatile
    private var socket: Socket? = null

    fun start(newSurface: Surface, width: Int, height: Int) {
        surface = newSurface
        targetWidth = width
        targetHeight = height
        if (thread != null) return
        running = true
        thread = Thread({ runLoop() }, "lan-screen-stream").apply {
            isDaemon = true
            start()
        }
    }

    fun stop() {
        running = false
        surface = null
        // 关闭 socket 让阻塞中的读取立即返回
        try {
            socket?.close()
        } catch (_: Exception) {
        }
        socket = null
        thread?.interrupt()
        thread = null
    }

    private fun runLoop() {
        while (running) {
            val target = surface ?: return
            val width = targetWidth
            val height = targetHeight

            onStatus("正在搜索局域网中的电脑…")
            val host = Discovery.findHost(3000)
            if (host == null) {
                onStatus("未找到电脑，请确认电脑端程序已启动并放行防火墙")
                sleep(1000)
                continue
            }

            onStatus("发现 ${host.name} (${host.ip})，正在连接…")
            try {
                streamFrom(host, target, width, height)
                if (running) onStatus("电脑端结束了投屏，2 秒后自动重连")
            } catch (e: Exception) {
                if (running) onStatus("连接中断：${e.message ?: e.javaClass.simpleName}")
            }
            if (running) sleep(1500)
        }
    }

    private fun streamFrom(host: Discovery.Host, target: Surface, width: Int, height: Int) {
        val conn = Socket()
        socket = conn
        conn.use {
            conn.tcpNoDelay = true
            conn.connect(InetSocketAddress(host.ip, host.port), 3000)

            val input = BufferedInputStream(conn.getInputStream(), 512 * 1024)
            val output = conn.getOutputStream()

            val handshake = JSONObject().apply {
                put("w", width)
                put("h", height)
                put("fps", 30)
                put("bitrate", width * height * 30 / 10)
                put("device", Build.MODEL ?: "Android")
            }.toString() + "\n"
            output.write(handshake.toByteArray(Charsets.UTF_8))
            output.flush()

            input.mark(1)
            val first = input.read()
            if (first == '{'.code) {
                input.reset()
                throw IOException("电脑端正被其他设备投屏占用")
            }
            if (first < 0) throw IOException("电脑端已关闭连接")
            input.reset()

            val stream = DataInputStream(input)
            val decoder = H264Decoder(target, width, height)
            var payload = ByteArray(64 * 1024)
            try {
                onStatus("已连接 ${host.name}")
                while (running) {
                    val length = stream.readInt()
                    if (length <= 1 || length > 8 * 1024 * 1024) {
                        throw IOException("数据包异常")
                    }
                    val type = stream.readUnsignedByte()
                    val size = length - 1
                    if (payload.size < size) payload = ByteArray(size)
                    stream.readFully(payload, 0, size)
                    when (type) {
                        2 -> decoder.setConfig(payload, size)
                        1 -> decoder.feed(payload, size)
                    }
                }
            } finally {
                decoder.release()
            }
        }
    }

    private fun sleep(ms: Long) {
        try {
            Thread.sleep(ms)
        } catch (_: InterruptedException) {
        }
    }
}

/**
 * H.264 硬解码器：把 Annex-B 访问单元直接喂给 MediaCodec，解出的画面渲染到 Surface。
 */
private class H264Decoder(
    private val surface: Surface,
    private val width: Int,
    private val height: Int
) {
    private var codec: MediaCodec? = null
    private var needIDR = false
    private var csd0: ByteArray? = null
    private var csd1: ByteArray? = null
    private var pts = 0L
    private val info = MediaCodec.BufferInfo()

    fun setConfig(buffer: ByteArray, size: Int) {
        val config = buffer.copyOf(size)
        val nals = splitAnnexB(config)
        nals.firstOrNull { it.isNotEmpty() && (it[0].toInt() and 0x1f) == 7 }?.let { csd0 = it }
        nals.firstOrNull { it.isNotEmpty() && (it[0].toInt() and 0x1f) == 8 }?.let { csd1 = it }
        ensureStarted()
    }

    fun feed(buffer: ByteArray, size: Int) {
        ensureStarted()
        val c = codec ?: return

        // 如果上次因为解码器太忙丢过帧，必须等到下一个 IDR 再恢复，
        // 否则后续 P 帧引用的是缺失画面，会出现花屏。
        if (needIDR) {
            if (!containsIDR(buffer, size)) {
                drain(render = false)
                return
            }
            needIDR = false
        }

        // 解码器输入缓冲很忙时最多等 ~6ms，等不到就跳到下一个关键帧：
        // 实时画面只关心最新一帧，堵在这里只会让延迟越积越大。
        var index = -1
        for (i in 0 until 3) {
            index = c.dequeueInputBuffer(2_000)
            if (index >= 0) break
        }
        if (index < 0) {
            needIDR = true
            drain(render = false)
            return
        }

        val input = c.getInputBuffer(index) ?: return
        input.clear()
        input.put(buffer, 0, size)
        c.queueInputBuffer(index, 0, size, pts, 0)
        pts += 33_333
        drain()
    }

    private fun ensureStarted() {
        if (codec != null) return
        val format = MediaFormat.createVideoFormat(MediaFormat.MIMETYPE_VIDEO_AVC, width, height)
        // 低延迟解码：减少解码器内部排队（Android 11+ 支持）
        if (Build.VERSION.SDK_INT >= 30) {
            format.setInteger(MediaFormat.KEY_LOW_LATENCY, 1)
        }
        csd0?.let { format.setByteBuffer("csd-0", ByteBuffer.wrap(it)) }
        csd1?.let { format.setByteBuffer("csd-1", ByteBuffer.wrap(it)) }
        val c = MediaCodec.createDecoderByType(MediaFormat.MIMETYPE_VIDEO_AVC)
        c.configure(format, surface, null, 0)
        c.start()
        codec = c
    }

    private fun drain(render: Boolean = true) {
        val c = codec ?: return
        while (true) {
            val out = c.dequeueOutputBuffer(info, 0)
            if (out >= 0) {
                c.releaseOutputBuffer(out, render)
            } else {
                break
            }
        }
    }

    fun release() {
        codec?.let {
            try {
                it.stop()
            } catch (_: Exception) {
            }
            try {
                it.release()
            } catch (_: Exception) {
            }
        }
        codec = null
    }
}

/** 判断 Annex-B 访问单元里是否包含 IDR（NAL type 5）。 */
private fun containsIDR(data: ByteArray, size: Int): Boolean {
    var i = 0
    while (i + 4 < size) {
        if (data[i].toInt() == 0 && data[i + 1].toInt() == 0) {
            val nal = when {
                data[i + 2].toInt() == 1 -> i + 3
                data[i + 2].toInt() == 0 && data[i + 3].toInt() == 1 -> i + 4
                else -> {
                    i++
                    continue
                }
            }
            if (nal < size && (data[nal].toInt() and 0x1f) == 5) return true
            i = nal
        } else {
            i++
        }
    }
    return false
}

/** 按 Annex-B 起始码切分 NAL 单元（去掉尾部填充的 0）。 */
private fun splitAnnexB(data: ByteArray): List<ByteArray> {
    val out = ArrayList<ByteArray>()
    var i = 0
    var start = -1
    while (i + 3 <= data.size) {
        if (data[i].toInt() == 0 && data[i + 1].toInt() == 0) {
            if (data[i + 2].toInt() == 1) {
                if (start >= 0) {
                    var end = i
                    while (end > start && data[end - 1].toInt() == 0) end--
                    if (end > start) out.add(data.copyOfRange(start, end))
                }
                start = i + 3
                i += 3
                continue
            }
            if (i + 4 <= data.size && data[i + 2].toInt() == 0 && data[i + 3].toInt() == 1) {
                if (start >= 0) {
                    var end = i
                    while (end > start && data[end - 1].toInt() == 0) end--
                    if (end > start) out.add(data.copyOfRange(start, end))
                }
                start = i + 4
                i += 4
                continue
            }
        }
        i++
    }
    if (start in 0 until data.size) {
        var end = data.size
        while (end > start && data[end - 1].toInt() == 0) end--
        if (end > start) out.add(data.copyOfRange(start, end))
    }
    return out
}
