package main

import (
	"net"
	"strings"
)

// startDiscovery 监听 UDP 发现端口。手机端广播 LANSCREEN_DISCOVER，本机回包告知视频端口。
func startDiscovery(tcpPort int) (*net.UDPConn, error) {
	conn, err := net.ListenUDP("udp4", &net.UDPAddr{IP: net.IPv4zero, Port: discoveryPort})
	if err != nil {
		return nil, err
	}
	payload := buildDiscoveryResponse(tcpPort)

	go func() {
		buf := make([]byte, 2048)
		for {
			n, addr, err := conn.ReadFromUDP(buf)
			if err != nil {
				return
			}
			msg := strings.TrimSpace(string(buf[:n]))
			if !strings.HasPrefix(msg, "LANSCREEN_DISCOVER") && !strings.HasPrefix(msg, "LANSCREEN_PING") {
				continue
			}
			conn.WriteToUDP(payload, addr)
		}
	}()
	return conn, nil
}
