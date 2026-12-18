package main

import (
	"bytes"
	"context"
	"encoding/json"
	"flag"
	"fmt"
	"log"
	"net"
	"os"
	"os/exec"
	"os/signal"
	"path/filepath"
	"strings"
	"syscall"
	"time"
)

const (
	appName       = "LanScreen"
	appVersion    = "1.0.0"
	discoveryPort = 47810
)

var (
	ffmpegPath      string
	activeEncoder   Encoder
	activeCapture   captureMode
	verboseProbe    bool
	bitrateOverride int
)

func main() {
	var (
		codecFlag   = flag.String("codec", "auto", "编码器: auto / qsv / nvenc / amf / x264")
		captureFlag = flag.String("capture", "auto", "抓屏方式: auto / ddagrab / gdigrab")
		tcpPort     = flag.Int("port", 47811, "视频传输端口")
		fpsFlag     = flag.Int("fps", 30, "帧率 (10-60)")
		mouseFlag   = flag.Bool("mouse", true, "是否采集鼠标指针")
		ffmpegFlag  = flag.String("ffmpeg", "", "ffmpeg.exe 路径（默认自动查找）")
		debugFlag   = flag.Bool("debug", false, "输出探测细节")
		regionFlag  = flag.String("region", "", "只采集屏幕某块区域 x,y,w,h（扩展屏时抓虚拟显示器）")
		bitrateFlag = flag.Int("bitrate", 0, "强制码率（bps），0 表示由手机端决定")
	)
	flag.Parse()

	log.SetFlags(log.Ltime)
	verboseProbe = *debugFlag
	if *bitrateFlag > 0 {
		bitrateOverride = *bitrateFlag
	}

	fmt.Println()
	fmt.Printf("  %s 主机端 v%s\n", appName, appVersion)
	fmt.Println("  ------------------------------------------")

	if *fpsFlag < 10 || *fpsFlag > 60 {
		*fpsFlag = 30
	}

	ffmpegPath = locateFFmpeg(*ffmpegFlag)
	if ffmpegPath == "" {
		fatal("未找到 ffmpeg.exe。\n" +
			"  请安装 ffmpeg 并加入 PATH，或把它放到本程序同目录，\n" +
			"  也可以用 -ffmpeg \"D:\\ffmpeg\\bin\\ffmpeg.exe\" 指定路径。")
	}
	fmt.Printf("  ffmpeg : %s\n", ffmpegPath)

	activeEncoder = selectEncoder(*codecFlag)
	fmt.Printf("  编码器 : %s\n", activeEncoder.Name)

	var region *rect
	if *regionFlag != "" {
		r, ok := parseRect(*regionFlag)
		if !ok {
			fatal("区域参数格式错误: %s（应为 x,y,w,h）", *regionFlag)
		}
		region = &r
	}

	activeCapture = selectCapture(*captureFlag, *mouseFlag, *fpsFlag, region)
	fmt.Printf("  抓屏   : %s\n", activeCapture.Name)

	ln, err := net.Listen("tcp4", fmt.Sprintf("0.0.0.0:%d", *tcpPort))
	if err != nil {
		fatal("无法监听 TCP 端口 %d: %v\n（端口可能被占用，可用 -port 换一个）", *tcpPort, err)
	}
	defer ln.Close()

	disco, err := startDiscovery(*tcpPort)
	if err != nil {
		fatal("无法监听 UDP 发现端口 %d: %v", discoveryPort, err)
	}
	defer disco.Close()

	printNetworkInfo(*tcpPort)
	warnFirewall()

	fmt.Println("  等待手机连接… (手机与本机需连同一个 WiFi/路由器)")
	fmt.Println("  按 Ctrl+C 退出")
	fmt.Println()

	srv := &streamServer{status: setStatus}
	go srv.Serve(ln)

	stop := make(chan os.Signal, 1)
	signal.Notify(stop, os.Interrupt, syscall.SIGTERM)
	<-stop
	fmt.Println("\n  已退出")
}

var lastStatus string

func setStatus(s string) {
	if s == lastStatus {
		return
	}
	lastStatus = s
	fmt.Printf("  ▶ %s\n", s)
}

func printNetworkInfo(port int) {
	fmt.Printf("  发现   : UDP %d\n", discoveryPort)
	fmt.Printf("  视频   : TCP %d\n", port)
	ips := localIPv4()
	if len(ips) == 0 {
		fmt.Println("  本机 IP: (未检测到局域网地址，请检查网络)")
		return
	}
	for i, ip := range ips {
		if i == 0 {
			fmt.Printf("  本机 IP: %s\n", ip)
		} else {
			fmt.Printf("           %s\n", ip)
		}
	}
}

func warnFirewall() {
	out, err := exec.Command("netsh", "advfirewall", "firewall", "show", "rule", "name=LanScreen Discovery").CombinedOutput()
	if err == nil && strings.Contains(string(out), "47810") {
		return
	}
	fmt.Println()
	fmt.Println("  [提示] 尚未放行防火墙，手机可能搜不到本机。请以管理员身份执行一次：")
	fmt.Println("         powershell -ExecutionPolicy Bypass -File firewall.ps1")
}

func localIPv4() []string {
	var out []string
	ifaces, err := net.Interfaces()
	if err != nil {
		return out
	}
	for _, iface := range ifaces {
		if iface.Flags&net.FlagUp == 0 || iface.Flags&net.FlagLoopback != 0 {
			continue
		}
		addrs, err := iface.Addrs()
		if err != nil {
			continue
		}
		for _, a := range addrs {
			ipnet, ok := a.(*net.IPNet)
			if !ok || ipnet.IP.To4() == nil {
				continue
			}
			ip := ipnet.IP.To4()
			// 跳过虚拟网卡常见的 169.254 与 Docker/WSL 网段无关，这里只过滤链路本地地址
			if ip[0] == 169 && ip[1] == 254 {
				continue
			}
			out = append(out, ip.String())
		}
	}
	return out
}

func locateFFmpeg(fromFlag string) string {
	candidates := []string{}
	if fromFlag != "" {
		candidates = append(candidates, fromFlag)
	}
	if exe, err := os.Executable(); err == nil {
		dir := filepath.Dir(exe)
		candidates = append(candidates,
			filepath.Join(dir, "ffmpeg.exe"),
			filepath.Join(dir, "ffmpeg", "bin", "ffmpeg.exe"),
		)
	}
	if p, err := exec.LookPath("ffmpeg"); err == nil {
		candidates = append(candidates, p)
	}
	candidates = append(candidates,
		`C:\Program Files\ffmpeg\bin\ffmpeg.exe`,
		`C:\ffmpeg\bin\ffmpeg.exe`,
	)
	for _, c := range candidates {
		if st, err := os.Stat(c); err == nil && !st.IsDir() {
			return c
		}
	}
	return ""
}

func selectEncoder(want string) Encoder {
	if want != "" && want != "auto" {
		for _, e := range encoderCandidates {
			if e.ID == want {
				if probeEncoder(e) {
					return e
				}
				fatal("指定的编码器 %s 不可用（显卡不支持或驱动版本过低）", want)
			}
		}
		fatal("未知的编码器: %s", want)
	}
	for _, e := range encoderCandidates {
		if probeEncoder(e) {
			return e
		}
	}
	fatal("没有可用的 H.264 编码器，请检查 ffmpeg 安装或显卡驱动")
	return Encoder{}
}

func selectCapture(want string, mouse bool, fps int, region *rect) captureMode {
	if region != nil {
		m := gdigrabRegionMode(fps, mouse, *region)
		if probeCapture(m) {
			return m
		}
		fatal("无法抓取区域 %d,%d %dx%d，请确认该显示器已启用", region.X, region.Y, region.W, region.H)
	}
	modes := []captureMode{}
	switch want {
	case "ddagrab":
		modes = []captureMode{ddagrabMode(fps, mouse)}
	case "gdigrab":
		modes = []captureMode{gdigrabMode(fps, mouse)}
	default:
		modes = []captureMode{ddagrabMode(fps, mouse), gdigrabMode(fps, mouse)}
	}
	for _, m := range modes {
		if probeCapture(m) {
			return m
		}
	}
	fatal("屏幕采集初始化失败（可能是远程桌面会话或显卡驱动受限）")
	return captureMode{}
}

func probeEncoder(enc Encoder) bool {
	args := []string{
		"-hide_banner", "-loglevel", "error",
		"-f", "lavfi", "-i", "testsrc=size=640x360:rate=30",
		"-frames:v", "2",
	}
	args = append(args, encoderArgs(enc, 640, 360, 30, 4_000_000)...)
	args = append(args, "-f", "null", "-")
	return runQuiet(args, 15*time.Second)
}

func probeCapture(m captureMode) bool {
	args := []string{"-hide_banner", "-loglevel", "error", "-nostdin"}
	args = append(args, m.InputArgs...)
	args = append(args, "-vf", videoFilter(m, 1280, 720))
	args = append(args, encoderArgs(activeEncoder, 1280, 720, 30, 8_000_000)...)
	args = append(args, "-frames:v", "3", "-f", "null", "-")
	return runQuiet(args, 20*time.Second)
}

func runQuiet(args []string, timeout time.Duration) bool {
	ctx, cancel := context.WithTimeout(context.Background(), timeout)
	defer cancel()
	start := time.Now()
	cmd := exec.CommandContext(ctx, ffmpegPath, args...)
	var stderr bytes.Buffer
	cmd.Stderr = &stderr
	err := cmd.Run()
	if verboseProbe {
		log.Printf("[probe] %.2fs %v %s", time.Since(start).Seconds(), err, strings.TrimSpace(stderr.String()))
	}
	return err == nil
}

func fatal(format string, a ...any) {
	fmt.Fprintf(os.Stderr, "\n  [错误] "+format+"\n\n", a...)
	os.Exit(1)
}

// discovery 响应结构
type discoveryResponse struct {
	App     string `json:"app"`
	Version int    `json:"v"`
	Name    string `json:"name"`
	Port    int    `json:"port"`
}

func buildDiscoveryResponse(port int) []byte {
	host, err := os.Hostname()
	if err != nil || host == "" {
		host = "Windows PC"
	}
	b, _ := json.Marshal(discoveryResponse{
		App:     "lanscreen",
		Version: 1,
		Name:    host,
		Port:    port,
	})
	return b
}
