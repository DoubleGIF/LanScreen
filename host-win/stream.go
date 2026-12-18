package main

import (
	"bufio"
	"encoding/binary"
	"encoding/json"
	"fmt"
	"io"
	"log"
	"net"
	"os/exec"
	"sync"
	"time"
)

const (
	frameVideo  byte = 0x01
	frameConfig byte = 0x02

	// 无人连接时，采集管线保持运行的时间（之后释放显卡/CPU）
	idleTimeout = 20 * time.Second
)

type handshake struct {
	W      int    `json:"w"`
	H      int    `json:"h"`
	FPS    int    `json:"fps"`
	Rate   int    `json:"bitrate"`
	Device string `json:"device"`
}

type pipelineKey struct {
	w, h, fps, bitrate int
}

type videoPacket struct {
	config []byte
	au     []byte
}

type clientSession struct {
	conn        net.Conn
	ready       bool // 已收到首个关键帧，可以开始送画面
	connectedAt time.Time

	// 发送与采集分离：队列只留一帧，网络拥塞时丢到下一个关键帧，不积累延迟。
	out       chan videoPacket
	done      chan struct{}
	closeOnce sync.Once
	needIDR   bool
	dropped   int
}

func (c *clientSession) close() {
	c.closeOnce.Do(func() {
		close(c.done)
		c.conn.Close()
	})
}

type streamServer struct {
	status func(string)

	mu        sync.Mutex
	cmd       *exec.Cmd
	stdout    io.ReadCloser
	key       pipelineKey
	running   bool
	sps, pps  []byte

	client    *clientSession
	stopTimer *time.Timer
}

func (s *streamServer) Serve(l net.Listener) {
	for {
		conn, err := l.Accept()
		if err != nil {
			return
		}
		go s.handle(conn)
	}
}

func (s *streamServer) handle(conn net.Conn) {
	defer conn.Close()
	remote := conn.RemoteAddr().String()

	// 关闭 Nagle：每帧都是实时画面，等待凑包只会平白增加几十毫秒
	if tc, ok := conn.(*net.TCPConn); ok {
		tc.SetNoDelay(true)
	}

	reader := bufio.NewReader(conn)
	conn.SetReadDeadline(time.Now().Add(6 * time.Second))
	line, err := reader.ReadString('\n')
	conn.SetReadDeadline(time.Time{})
	if err != nil {
		log.Printf("[连接] %s 握手失败: %v", remote, err)
		return
	}

	var hs handshake
	if err := json.Unmarshal([]byte(line), &hs); err != nil {
		log.Printf("[连接] %s 握手数据无效: %v", remote, err)
		return
	}

	w, h, fps, bitrate := normalize(hs)
	if bitrateOverride > 0 {
		bitrate = bitrateOverride
	}
	name := hs.Device
	if name == "" {
		name = remote
	}

	s.mu.Lock()
	if s.client != nil {
		s.mu.Unlock()
		conn.SetWriteDeadline(time.Now().Add(2 * time.Second))
		conn.Write([]byte("{\"error\":\"busy\"}\n"))
		log.Printf("[连接] %s 被拒绝：已有设备在投屏", remote)
		return
	}
	session := &clientSession{
		conn:        conn,
		connectedAt: time.Now(),
		out:         make(chan videoPacket, 1),
		done:        make(chan struct{}),
	}
	s.client = session
	if s.stopTimer != nil {
		s.stopTimer.Stop()
		s.stopTimer = nil
	}
	s.mu.Unlock()

	log.Printf("[连接] %s（%s）请求 %dx%d@%d, %.1f Mbps", remote, name, w, h, fps, float64(bitrate)/1e6)
	s.status(fmt.Sprintf("正在向 %s 投屏  %dx%d@%d", name, w, h, fps))

	if err := s.ensurePipeline(pipelineKey{w, h, fps, bitrate}); err != nil {
		log.Printf("[错误] 启动采集失败: %v", err)
		s.detach(session)
		return
	}
	go s.writeLoop(session)

	// 客户端不会主动发数据，这里阻塞读取以感知断开
	io.Copy(io.Discard, reader)
	s.detach(session)
}

func (s *streamServer) detach(session *clientSession) {
	s.mu.Lock()
	if s.client == session {
		s.client = nil
		s.status("等待手机连接… (请确保手机与本机连同一个 WiFi)")
		s.scheduleStopLocked()
	}
	s.mu.Unlock()
	session.close()
	log.Printf("[连接] %s 已断开", session.conn.RemoteAddr())
}

// ensurePipeline 确保采集管线按目标参数运行；参数相同则直接复用（重连秒开）。
func (s *streamServer) ensurePipeline(key pipelineKey) error {
	s.mu.Lock()
	if s.running && s.key == key {
		s.mu.Unlock()
		return nil
	}
	// 参数变化：先停掉旧管线
	s.stopLocked()
	s.mu.Unlock()

	cmd, stdout, err := buildPipeline(key)
	if err != nil {
		return err
	}

	s.mu.Lock()
	s.cmd = cmd
	s.stdout = stdout
	s.key = key
	s.running = true
	s.sps, s.pps = nil, nil
	s.mu.Unlock()

	log.Printf("[采集] 启动 %dx%d@%d (%s / %s)", key.w, key.h, key.fps, activeEncoder.ID, activeCapture.ID)
	go s.readLoop(cmd, stdout)
	return nil
}

func (s *streamServer) readLoop(cmd *exec.Cmd, stdout io.ReadCloser) {
	splitter := newNALSplitter(stdout)
	asm := &auAssembler{}
	start := time.Now()
	frames := 0
	lastReport := time.Now()

	for {
		nal, err := splitter.Next()
		if err != nil {
			break
		}

		au := asm.Push(nal)
		if cfg := asm.TakeConfig(); cfg != nil {
			s.mu.Lock()
			s.sps = asm.SPS()
			s.pps = asm.PPS()
			s.mu.Unlock()
		}
		if au == nil {
			continue
		}
		s.publish(au, asm.LastIDR())
		frames++

		if time.Since(lastReport) > 10*time.Second {
			elapsed := time.Since(start).Seconds()
			log.Printf("[状态] 采集 %d 帧, 平均 %.1f fps", frames, float64(frames)/elapsed)
			lastReport = time.Now()
		}
	}

	log.Printf("[采集] 管线结束")
	stopCmd(cmd, stdout)
	s.mu.Lock()
	if s.cmd == cmd {
		s.cmd = nil
		s.stdout = nil
		s.running = false
	}
	s.mu.Unlock()
}

// publish 把一帧放进客户端发送队列。队列满时不再阻塞采集，
// 而是丢弃尚未发送的 P 帧，等下一个 IDR 从最新画面恢复。
func (s *streamServer) publish(au []byte, idr bool) bool {
	s.mu.Lock()
	c := s.client
	var cfg []byte
	// 每个 IDR 都带配置：即使上一个排队中的配置包被丢掉，客户端也能恢复。
	if c != nil && idr && s.sps != nil && s.pps != nil {
		cfg = make([]byte, 0, len(s.sps)+len(s.pps)+8)
		cfg = appendStartCode(cfg)
		cfg = append(cfg, s.sps...)
		cfg = appendStartCode(cfg)
		cfg = append(cfg, s.pps...)
	}
	s.mu.Unlock()

	if c == nil {
		return false
	}
	if !c.ready {
		if !idr {
			return false // 等第一个关键帧，避免花屏
		}
		c.ready = true
	}
	if c.needIDR && !idr {
		c.dropped++
		return false
	}

	pkt := videoPacket{config: cfg, au: au}
	if c.offer(pkt, idr) {
		return true
	}

	// 发送协程还没取走上一帧，说明客户端已经跟不上。
	// 清掉排队旧帧；非关键帧不能直接接着发，否则解码会花屏。
	select {
	case <-c.out:
		c.dropped++
	default:
	}
	c.needIDR = true
	if !idr {
		c.dropped++
		return false
	}
	return c.offer(pkt, true)
}

// offer 非阻塞投递；从拥塞恢复到关键帧时记录一次丢帧情况。
func (c *clientSession) offer(pkt videoPacket, idr bool) bool {
	select {
	case <-c.done:
		return false
	case c.out <- pkt:
		if c.needIDR && idr && c.dropped > 0 {
			log.Printf("[低延迟] 客户端跟不上，跳过 %d 帧，已切换到最新关键帧", c.dropped)
		}
		c.needIDR = false
		c.dropped = 0
		return true
	default:
		return false
	}
}

// writeLoop 独立负责网络写入，采集线程永远不会被慢客户端卡住。
func (s *streamServer) writeLoop(c *clientSession) {
	for {
		select {
		case <-c.done:
			return
		case pkt := <-c.out:
			if pkt.config != nil && !writeFrame(c.conn, frameConfig, pkt.config) {
				s.dropClient(c)
				return
			}
			if !writeFrame(c.conn, frameVideo, pkt.au) {
				s.dropClient(c)
				return
			}
		}
	}
}

func (s *streamServer) dropClient(c *clientSession) {
	s.mu.Lock()
	s.dropClientLocked(c)
	s.mu.Unlock()
}

func (s *streamServer) dropClientLocked(c *clientSession) {
	if s.client == c {
		s.client = nil
		s.status("等待手机连接… (请确保手机与本机连同一个 WiFi)")
		s.scheduleStopLocked()
	}
	c.close()
}

// scheduleStopLocked 若长时间无人连接则停止采集，省电省显卡。
func (s *streamServer) scheduleStopLocked() {
	if s.stopTimer != nil {
		s.stopTimer.Stop()
	}
	s.stopTimer = time.AfterFunc(idleTimeout, func() {
		s.mu.Lock()
		if s.client == nil {
			s.stopLocked()
			s.status("采集已暂停，等待手机连接…")
		}
		s.mu.Unlock()
	})
}

func (s *streamServer) stopLocked() {
	if s.cmd != nil && s.cmd.Process != nil {
		s.cmd.Process.Kill()
	}
	if s.stdout != nil {
		s.stdout.Close()
	}
	s.cmd = nil
	s.stdout = nil
	s.running = false
}

// writeFrame 把「长度 + 类型 + 数据」一次性写出，避免两次 write 被拆包。
func writeFrame(conn net.Conn, typ byte, data []byte) bool {
	buf := make([]byte, 5+len(data))
	binary.BigEndian.PutUint32(buf[0:4], uint32(len(data)+1))
	buf[4] = typ
	copy(buf[5:], data)
	conn.SetWriteDeadline(time.Now().Add(5 * time.Second))
	if _, err := conn.Write(buf); err != nil {
		return false
	}
	return true
}

// normalize 兜底并限制分辨率，保持手机屏幕的宽高比（降低编码压力）。
func normalize(hs handshake) (int, int, int, int) {
	w, h := hs.W, hs.H
	if w < 320 || h < 320 || w > 3840 || h > 2400 {
		w, h = 1280, 720
	}

	// 长边最多 2560（支持 2560×1440 的平板），短边等比缩放，且都取偶数
	const maxSide = 2560
	if w > maxSide || h > maxSide {
		if w >= h {
			h = h * maxSide / w
			w = maxSide
		} else {
			w = w * maxSide / h
			h = maxSide
		}
	}
	w = w / 2 * 2
	h = h / 2 * 2

	fps := hs.FPS
	if fps < 10 || fps > 60 {
		fps = 30
	}

	rate := hs.Rate
	if rate <= 0 {
		rate = w * h * fps / 10
	}
	if rate < 2_000_000 {
		rate = 2_000_000
	}
	if rate > 25_000_000 {
		rate = 25_000_000
	}
	return w, h, fps, rate
}

func buildPipeline(key pipelineKey) (*exec.Cmd, io.ReadCloser, error) {
	args := []string{
		"-hide_banner", "-loglevel", "error", "-nostdin",
	}
	args = append(args, activeCapture.InputArgs...)
	args = append(args, "-vf", videoFilter(activeCapture, key.w, key.h))
	args = append(args, encoderArgs(activeEncoder, key.w, key.h, key.fps, key.bitrate)...)
	args = append(args,
		"-bsf:v", "h264_metadata=aud=insert",
		"-f", "h264",
		"-flush_packets", "1",
		"pipe:1",
	)

	cmd := exec.Command(ffmpegPath, args...)
	stdout, err := cmd.StdoutPipe()
	if err != nil {
		return nil, nil, err
	}
	stderr, err := cmd.StderrPipe()
	if err != nil {
		return nil, nil, err
	}
	if err := cmd.Start(); err != nil {
		return nil, nil, err
	}

	go func() {
		buf := make([]byte, 4096)
		for {
			n, err := stderr.Read(buf)
			if n > 0 {
				log.Printf("[ffmpeg] %s", string(buf[:n]))
			}
			if err != nil {
				return
			}
		}
	}()

	return cmd, stdout, nil
}

func stopCmd(cmd *exec.Cmd, stdout io.ReadCloser) {
	if stdout != nil {
		stdout.Close()
	}
	if cmd != nil && cmd.Process != nil {
		cmd.Process.Kill()
		cmd.Wait()
	}
}
