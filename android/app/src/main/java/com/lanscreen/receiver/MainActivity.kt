package com.lanscreen.receiver

import android.app.Activity
import android.graphics.Color
import android.os.Bundle
import android.os.Handler
import android.os.Looper
import android.view.Gravity
import android.view.SurfaceHolder
import android.view.SurfaceView
import android.view.View
import android.view.WindowManager
import android.widget.FrameLayout
import android.widget.TextView

class MainActivity : Activity(), SurfaceHolder.Callback {

    private lateinit var surfaceView: SurfaceView
    private lateinit var statusView: TextView
    private lateinit var client: StreamClient
    private var currentStatus = ""

    private val handler = Handler(Looper.getMainLooper())
    private val hideStatus = Runnable { statusView.visibility = View.GONE }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        window.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
        enterFullscreen()

        surfaceView = SurfaceView(this)
        surfaceView.holder.addCallback(this)

        statusView = TextView(this).apply {
            setTextColor(Color.WHITE)
            textSize = 15f
            setPadding(48, 40, 48, 40)
            setBackgroundColor(Color.parseColor("#99000000"))
            setShadowLayer(4f, 0f, 2f, Color.BLACK)
        }

        val root = FrameLayout(this).apply {
            setBackgroundColor(Color.BLACK)
        }
        root.addView(
            surfaceView,
            FrameLayout.LayoutParams(
                FrameLayout.LayoutParams.MATCH_PARENT,
                FrameLayout.LayoutParams.MATCH_PARENT
            )
        )
        root.addView(
            statusView,
            FrameLayout.LayoutParams(
                FrameLayout.LayoutParams.WRAP_CONTENT,
                FrameLayout.LayoutParams.WRAP_CONTENT,
                Gravity.TOP or Gravity.START
            )
        )
        root.setOnClickListener {
            if (currentStatus.isNotEmpty()) {
                showStatus(currentStatus, autoHideMs = 3000)
            }
        }
        setContentView(root)

        client = StreamClient { text -> runOnUiThread { showStatus(text) } }
    }

    override fun onWindowFocusChanged(hasFocus: Boolean) {
        super.onWindowFocusChanged(hasFocus)
        if (hasFocus) enterFullscreen()
    }

    override fun onDestroy() {
        client.stop()
        handler.removeCallbacks(hideStatus)
        super.onDestroy()
    }

    // ---- Surface 生命周期 ----

    override fun surfaceCreated(holder: SurfaceHolder) {}

    override fun surfaceChanged(holder: SurfaceHolder, format: Int, width: Int, height: Int) {
        if (width <= 0 || height <= 0) return
        client.start(holder.surface, width, height)
    }

    override fun surfaceDestroyed(holder: SurfaceHolder) {
        client.stop()
    }

    // ---- UI ----

    private fun showStatus(text: String, autoHideMs: Long = 0) {
        currentStatus = text
        statusView.text = text
        statusView.visibility = View.VISIBLE
        handler.removeCallbacks(hideStatus)
        val delay = if (autoHideMs > 0) autoHideMs else if (text.startsWith("已连接")) 4000L else 0L
        if (delay > 0) handler.postDelayed(hideStatus, delay)
    }

    @Suppress("DEPRECATION")
    private fun enterFullscreen() {
        window.decorView.systemUiVisibility = (
            View.SYSTEM_UI_FLAG_LAYOUT_STABLE
                or View.SYSTEM_UI_FLAG_LAYOUT_HIDE_NAVIGATION
                or View.SYSTEM_UI_FLAG_LAYOUT_FULLSCREEN
                or View.SYSTEM_UI_FLAG_HIDE_NAVIGATION
                or View.SYSTEM_UI_FLAG_FULLSCREEN
                or View.SYSTEM_UI_FLAG_IMMERSIVE_STICKY
            )
    }
}
