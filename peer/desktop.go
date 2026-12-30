package main

import (
	"context"
	"encoding/binary"
	"io"
	"net"
	"strconv"
	"sync"
	"sync/atomic"
	"time"

	quic "github.com/quic-go/quic-go"
)

// Only GameStream. A peer can never choose an IP, arbitrary port, or the
// Sunshine administration interface. Port selectors are indices on the wire.
var tcp = [...]int{47984, 47989, 48010}
var udp = [...]int{47998, 47999, 48000, 48002, 48010}

var localhost = "127.0.0.1"

func target(port int) string { return net.JoinHostPort(localhost, strconv.Itoa(port)) }
func bridge(s *quic.Stream, t net.Conn) {
	defer s.CancelRead(0)
	defer s.Close()
	defer t.Close()
	done := make(chan struct{})
	go func() {
		io.Copy(s, t)
		s.Close()
		close(done)
	}()
	io.Copy(t, s)
	if sock, ok := t.(*net.TCPConn); ok {
		sock.CloseWrite()
	}
	select {
	case <-done:
	case <-time.After(4 * time.Second):
		s.CancelWrite(1)
	}
}
func hostTCP(ctx context.Context, c *quic.Conn) {
	for {
		s, err := c.AcceptStream(ctx)
		if err != nil {
			return
		}
		go func() {
			var selector [1]byte
			s.SetReadDeadline(time.Now().Add(5 * time.Second))
			if _, err := io.ReadFull(s, selector[:]); err != nil || int(selector[0]) >= len(tcp) {
				s.CancelRead(1)
				s.CancelWrite(1)
				return
			}
			s.SetReadDeadline(time.Time{})
			d := net.Dialer{Timeout: 3 * time.Second}
			t, err := d.DialContext(ctx, "tcp4", target(tcp[selector[0]]))
			if err != nil {
				s.CancelRead(1)
				s.CancelWrite(1)
				return
			}
			bridge(s, t)
		}()
	}
}
func viewerTCP(ctx context.Context, c *quic.Conn, l net.Listener, selector byte) {
	for {
		t, err := l.Accept()
		if err != nil {
			return
		}
		go func() {
			s, err := c.OpenStreamSync(ctx)
			if err != nil {
				t.Close()
				return
			}
			if _, err = s.Write([]byte{selector}); err != nil {
				s.CancelRead(1)
				s.CancelWrite(1)
				t.Close()
				return
			}
			bridge(s, t)
		}()
	}
}

// One lost UDP packet must not delay the next video packet. Split large
// datagrams for QUIC's conservative 1200-byte path MTU. Reassembly is bounded
// in memory and tolerates reordering without retransmission.
const chunk = 1100
const maxPacket = 8 * chunk
const header = 7

type fragment struct {
	id    uint32
	count int
	seen  byte
	size  int
	data  [maxPacket]byte
}
type fragments [128]fragment

func (f *fragments) add(b []byte) (byte, []byte) {
	if len(b) <= header || len(b) > chunk+header || int(b[0]) >= len(udp) {
		return 0, nil
	}
	id := binary.BigEndian.Uint32(b[1:5])
	i, n := int(b[5]), int(b[6])
	if i >= n || n > 8 || (i < n-1 && len(b) != header+chunk) {
		return 0, nil
	}
	if n == 1 {
		return b[0], b[header:]
	}
	part := &f[id%uint32(len(f))]
	if part.id != id || part.count != n {
		part.id = id
		part.count = n
		part.seen = 0
		part.size = 0
	}
	if part.seen&(1<<i) != 0 {
		return 0, nil
	}
	part.seen |= 1 << i
	part.size += copy(part.data[i*chunk:], b[header:])
	if int(part.seen) != (1<<n)-1 {
		return 0, nil
	}
	return b[0], part.data[:part.size]
}

type lane struct {
	sock *net.UDPConn
	peer *net.UDPAddr
	mu   sync.Mutex
}

func (l *lane) write(b []byte, host bool) {
	if host {
		l.sock.Write(b)
		return
	}
	l.mu.Lock()
	addr := l.peer
	l.mu.Unlock()
	if addr != nil {
		l.sock.WriteToUDP(b, addr)
	}
}
func sendPacket(c *quic.Conn, kind byte, id uint32, p []byte) error {
	count := (len(p) + chunk - 1) / chunk
	if count > 8 {
		return nil
	}
	var buf [chunk + header]byte
	buf[0] = kind
	binary.BigEndian.PutUint32(buf[1:5], id)
	buf[6] = byte(count)
	for i := 0; i < count; i++ {
		buf[5] = byte(i)
		n := copy(buf[header:], p[i*chunk:])
		if err := c.SendDatagram(buf[:header+n]); err != nil {
			return err
		}
	}
	return nil
}
func (l *lane) read(c *quic.Conn, host bool, kind byte, seq *atomic.Uint32) {
	b := make([]byte, maxPacket+1)
	for {
		n, from, err := l.sock.ReadFromUDP(b)
		if err != nil {
			if host && c.Context().Err() == nil && !isClosed(l.sock) {
				time.Sleep(5 * time.Millisecond)
				continue
			}
			return
		}
		if !host {
			if from == nil || !from.IP.IsLoopback() {
				continue
			}
			l.mu.Lock()
			l.peer = from
			l.mu.Unlock()
		}
		if err := sendPacket(c, kind, seq.Add(1), b[:n]); err != nil {
			return
		}
	}
}
func isClosed(s *net.UDPConn) bool { return s.SetReadDeadline(time.Time{}) != nil }
func desktop(ctx context.Context, c *quic.Conn, host bool, ready func()) error {
	ctx, cancel := context.WithCancel(ctx)
	defer cancel()
	if host {
		go hostTCP(ctx, c)
	} else {
		for i, port := range tcp {
			l, err := net.Listen("tcp4", target(port))
			if err != nil {
				return err
			}
			defer l.Close()
			go viewerTCP(ctx, c, l, byte(i))
		}
	}
	var seq atomic.Uint32
	var lanes [len(udp)]lane
	for i, port := range udp {
		addr := &net.UDPAddr{IP: net.ParseIP(localhost), Port: port}
		var sock *net.UDPConn
		var err error
		if host {
			sock, err = net.DialUDP("udp4", nil, addr)
		} else {
			sock, err = net.ListenUDP("udp4", addr)
		}
		if err != nil {
			return err
		}
		defer sock.Close()
		sock.SetReadBuffer(2 << 20)
		lanes[i].sock = sock
		go lanes[i].read(c, host, byte(i), &seq)
	}
	ready()
	var parts fragments
	for {
		msg, err := c.ReceiveDatagram(ctx)
		if err != nil {
			return err
		}
		kind, p := parts.add(msg)
		if p != nil {
			lanes[kind].write(p, host)
		}
	}
}
