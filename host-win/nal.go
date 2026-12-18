package main

import (
	"io"
)

// nalSplitter 从 Annex-B 裸流中切出一个个 NAL 单元（不含起始码）。
type nalSplitter struct {
	r   io.Reader
	buf []byte
	eof bool
}

func newNALSplitter(r io.Reader) *nalSplitter {
	return &nalSplitter{r: r, buf: make([]byte, 0, 1<<20)}
}

// fill 追加一块数据。缓冲会在被消费后前移，不会无限增长。
func (s *nalSplitter) fill() error {
	if s.eof {
		return io.EOF
	}
	chunk := make([]byte, 256*1024)
	n, err := s.r.Read(chunk)
	if n > 0 {
		s.buf = append(s.buf, chunk[:n]...)
	}
	if err != nil {
		s.eof = true
		if len(s.buf) == 0 {
			return io.EOF
		}
	}
	return nil
}

// findStartCode 从 from 开始查找 00 00 01 / 00 00 00 01，返回起始码位置与长度。
func findStartCode(b []byte, from int) (int, int) {
	for i := from; i+3 <= len(b); i++ {
		if b[i] == 0 && b[i+1] == 0 {
			if b[i+2] == 1 {
				return i, 3
			}
			if i+4 <= len(b) && b[i+2] == 0 && b[i+3] == 1 {
				return i, 4
			}
		}
	}
	return -1, 0
}

// Next 返回下一个 NAL 单元。返回的切片在下一次调用前有效。
func (s *nalSplitter) Next() ([]byte, error) {
	for {
		start, scLen := findStartCode(s.buf, 0)
		if start < 0 {
			// 还没看到起始码，最多保留尾部 3 字节作为跨界候选
			if len(s.buf) > 3 {
				s.buf = append(s.buf[:0], s.buf[len(s.buf)-3:]...)
			}
			if s.eof {
				return nil, io.EOF
			}
			if err := s.fill(); err != nil {
				return nil, err
			}
			continue
		}
		if start > 0 {
			s.buf = s.buf[start:]
			start = 0
		}
		next, _ := findStartCode(s.buf, scLen)
		if next < 0 {
			if s.eof {
				nal := s.buf[scLen:]
				s.buf = s.buf[:0]
				if len(nal) == 0 {
					return nil, io.EOF
				}
				return nal, nil
			}
			if err := s.fill(); err != nil {
				if len(s.buf) > scLen {
					nal := s.buf[scLen:]
					s.buf = s.buf[:0]
					return nal, nil
				}
				return nil, err
			}
			continue
		}
		nal := s.buf[scLen:next]
		s.buf = s.buf[next:]
		if len(nal) == 0 {
			continue
		}
		return nal, nil
	}
}

// stripEPB 去掉防竞争字节 00 00 03。
func stripEPB(b []byte) []byte {
	out := make([]byte, 0, len(b))
	for i := 0; i < len(b); i++ {
		if i+2 < len(b) && b[i] == 0 && b[i+1] == 0 && b[i+2] == 3 {
			out = append(out, 0, 0)
			i += 2
			continue
		}
		out = append(out, b[i])
	}
	return out
}

// readUE 读取无符号 Exp-Golomb 编码（ue(v)）。
func readUE(b []byte, bitPos int) (int, bool, int) {
	zeros := 0
	for {
		if bitPos >= len(b)*8 {
			return 0, false, bitPos
		}
		bit := (b[bitPos/8] >> (7 - uint(bitPos%8))) & 1
		if bit == 1 {
			break
		}
		zeros++
		bitPos++
		if zeros > 31 {
			return 0, false, bitPos
		}
	}
	bitPos++ // 跳过 '1'
	val := 1
	for i := 0; i < zeros; i++ {
		if bitPos >= len(b)*8 {
			return 0, false, bitPos
		}
		bit := (b[bitPos/8] >> (7 - uint(bitPos%8))) & 1
		val = (val << 1) | int(bit)
		bitPos++
	}
	return val - 1, true, bitPos
}

func nalType(nal []byte) byte {
	if len(nal) == 0 {
		return 0
	}
	return nal[0] & 0x1f
}

// isFirstSlice 判断 VCL NAL 是否是新画面的第一个 slice（first_mb_in_slice == 0）。
func isFirstSlice(nal []byte) bool {
	t := nalType(nal)
	if t < 1 || t > 5 || len(nal) < 2 {
		return false
	}
	payload := stripEPB(nal[1:])
	v, ok, _ := readUE(payload, 0)
	return ok && v == 0
}

// auAssembler 把 NAL 组装成可直接送解码器的访问单元（Annex-B 格式）。
// 每收到一个 VCL（图像数据）NAL 就立即输出，保证最低延迟；
// 遇到 IDR 帧时自动前置 SPS/PPS，保证解码器能随时同步。
type auAssembler struct {
	cur        []byte
	hasVCL     bool
	hasIDR     bool
	lastIDR    bool
	hasSPS     bool
	hasPPS     bool
	sps        []byte
	pps        []byte
	configSent bool
}

// Push 送入一个 NAL，返回可以发送的访问单元（可能为 nil）。
func (a *auAssembler) Push(nal []byte) []byte {
	t := nalType(nal)

	switch t {
	case 7:
		if !bytesEqual(nal, a.sps) {
			a.sps = append([]byte(nil), nal...)
			a.configSent = false
		}
		a.hasSPS = true
		return nil
	case 8:
		if !bytesEqual(nal, a.pps) {
			a.pps = append([]byte(nil), nal...)
			a.configSent = false
		}
		a.hasPPS = true
		return nil
	}

	a.cur = appendStartCode(a.cur)
	a.cur = append(a.cur, nal...)

	if t >= 1 && t <= 5 {
		a.hasVCL = true
		if t == 5 {
			a.hasIDR = true
		}
		return a.flush()
	}
	return nil
}

// Flush 强制取出剩余数据。
func (a *auAssembler) Flush() []byte {
	return a.flush()
}

func (a *auAssembler) flush() []byte {
	if len(a.cur) == 0 {
		return nil
	}
	out := make([]byte, 0, len(a.cur)+len(a.sps)+len(a.pps)+16)
	if a.hasIDR && a.hasSPS {
		out = appendStartCode(out)
		out = append(out, a.sps...)
	}
	if a.hasIDR && a.hasPPS {
		out = appendStartCode(out)
		out = append(out, a.pps...)
	}
	out = append(out, a.cur...)

	a.cur = a.cur[:0]
	a.lastIDR = a.hasIDR
	a.hasVCL = false
	a.hasIDR = false
	return out
}

// TakeConfig 返回尚未发送的 SPS+PPS 配置数据（Annex-B 格式）。
func (a *auAssembler) TakeConfig() []byte {
	if a.configSent || !a.hasSPS || !a.hasPPS {
		return nil
	}
	a.configSent = true
	out := make([]byte, 0, len(a.sps)+len(a.pps)+8)
	out = appendStartCode(out)
	out = append(out, a.sps...)
	out = appendStartCode(out)
	out = append(out, a.pps...)
	return out
}

// LastIDR 最近一次输出的访问单元是否为关键帧。
func (a *auAssembler) LastIDR() bool {
	return a.lastIDR
}

func (a *auAssembler) SPS() []byte {
	return a.sps
}

func (a *auAssembler) PPS() []byte {
	return a.pps
}

func bytesEqual(a, b []byte) bool {
	if len(a) != len(b) {
		return false
	}
	for i := range a {
		if a[i] != b[i] {
			return false
		}
	}
	return true
}

func appendStartCode(b []byte) []byte {
	return append(b, 0, 0, 0, 1)
}
