package main

import (
	"fmt"
	"strconv"
	"strings"
)

// Encoder 描述一种 H.264 软件/硬件编码方式。
type Encoder struct {
	ID   string // qsv / nvenc / amf / x264
	Name string // 显示名
}

var encoderCandidates = []Encoder{
	{ID: "qsv", Name: "Intel Quick Sync (h264_qsv)"},
	{ID: "nvenc", Name: "NVIDIA NVENC (h264_nvenc)"},
	{ID: "amf", Name: "AMD AMF (h264_amf)"},
	{ID: "x264", Name: "CPU (libx264 ultrafast)"},
}

// encoderArgs 生成编码器参数。码率单位为 bps。
func encoderArgs(enc Encoder, w, h, fps, bitrate int) []string {
	// 关键帧间隔取 0.5 秒：新设备接入时最多等半秒就能出画面
	gop := fps / 2
	if gop < 10 {
		gop = 10
	}
	br := strconv.Itoa(bitrate)
	maxrate := strconv.Itoa(bitrate)
	// VBV 只保留约 200ms，避免大码率突发在网络/解码端形成长时间排队。
	bufsize := strconv.Itoa(bitrate / 5)
	common := []string{"-g", strconv.Itoa(gop), "-bf", "0"}

	switch enc.ID {
	case "qsv":
		return append([]string{
			"-c:v", "h264_qsv",
			"-preset", "veryfast",
			"-b:v", br, "-maxrate", maxrate, "-bufsize", bufsize,
			"-look_ahead", "0",
			"-low_delay_brc", "1",
			"-async_depth", "1",
		}, common...)
	case "nvenc":
		return append([]string{
			"-c:v", "h264_nvenc",
			"-preset", "p1",
			"-tune", "ll",
			"-rc", "cbr",
			"-zerolatency", "1",
			"-b:v", br, "-maxrate", maxrate, "-bufsize", bufsize,
		}, common...)
	case "amf":
		return append([]string{
			"-c:v", "h264_amf",
			"-usage", "ultralowlatency",
			"-quality", "speed",
			"-rc", "cbr",
			"-b:v", br, "-maxrate", maxrate,
		}, common...)
	default: // x264
		return append([]string{
			"-c:v", "libx264",
			"-preset", "ultrafast",
			"-tune", "zerolatency",
			"-b:v", br, "-maxrate", maxrate, "-bufsize", bufsize,
			"-x264-params", fmt.Sprintf("keyint=%d:min-keyint=%d:scenecut=0:repeat-headers=1", gop, gop),
		}, common...)
	}
}

// captureMode 抓屏方式。
type captureMode struct {
	ID          string // ddagrab / gdigrab
	Name        string
	InputArgs   []string
	NeedsHwDown bool
}

func ddagrabMode(fps int, drawMouse bool) captureMode {
	mouse := "0"
	if drawMouse {
		mouse = "1"
	}
	return captureMode{
		ID:   "ddagrab",
		Name: "DXGI Desktop Duplication",
		InputArgs: []string{
			"-f", "lavfi",
			"-i", fmt.Sprintf("ddagrab=framerate=%d:draw_mouse=%s:output_idx=0", fps, mouse),
		},
		NeedsHwDown: true,
	}
}

func gdigrabMode(fps int, drawMouse bool) captureMode {
	args := []string{"-f", "gdigrab", "-framerate", strconv.Itoa(fps)}
	if drawMouse {
		args = append(args, "-draw_mouse", "1")
	} else {
		args = append(args, "-draw_mouse", "0")
	}
	args = append(args, "-i", "desktop")
	return captureMode{ID: "gdigrab", Name: "GDI 抓屏", InputArgs: args}
}

// gdigrabRegionMode 只抓取屏幕上的一块矩形区域（扩展屏模式下抓虚拟显示器）。
func gdigrabRegionMode(fps int, drawMouse bool, r rect) captureMode {
	mouse := "0"
	if drawMouse {
		mouse = "1"
	}
	args := []string{
		"-f", "gdigrab",
		"-framerate", strconv.Itoa(fps),
		"-draw_mouse", mouse,
		"-offset_x", strconv.Itoa(r.X),
		"-offset_y", strconv.Itoa(r.Y),
		"-video_size", fmt.Sprintf("%dx%d", r.W, r.H),
		"-i", "desktop",
	}
	return captureMode{
		ID:        "gdigrab-region",
		Name:      fmt.Sprintf("GDI 区域抓屏 %d,%d %dx%d", r.X, r.Y, r.W, r.H),
		InputArgs: args,
	}
}

type rect struct {
	X, Y, W, H int
}

// parseRect 解析 "x,y,w,h"。
func parseRect(s string) (rect, bool) {
	parts := strings.Split(strings.TrimSpace(s), ",")
	if len(parts) != 4 {
		return rect{}, false
	}
	var v [4]int
	for i, p := range parts {
		n, err := strconv.Atoi(strings.TrimSpace(p))
		if err != nil {
			return rect{}, false
		}
		v[i] = n
	}
	if v[2] <= 0 || v[3] <= 0 {
		return rect{}, false
	}
	return rect{X: v[0], Y: v[1], W: v[2], H: v[3]}, true
}

// videoFilter 生成缩放 + 保持宽高比补黑边 + 转 nv12 的滤镜链。
func videoFilter(m captureMode, w, h int) string {
	base := fmt.Sprintf(
		"scale=%d:%d:force_original_aspect_ratio=decrease:flags=fast_bilinear,setsar=1,"+
			"pad=%d:%d:(ow-iw)/2:(oh-ih)/2:color=black,format=nv12",
		w, h, w, h)
	if m.NeedsHwDown {
		return "hwdownload,format=bgra," + base
	}
	return base
}
