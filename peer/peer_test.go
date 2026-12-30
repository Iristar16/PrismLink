package main

import (
	"bytes"
	"context"
	"net"
	"os"
	"testing"
	"time"

	quic "github.com/quic-go/quic-go"
)

func TestMain(m *testing.M) {
	// Test binary only. Keep the two halves of an isolated, single-PC stream
	// on distinct loopback addresses with a separate set of ports.
	if len(os.Args) == 2 && (os.Args[1] == "host" || os.Args[1] == "viewer") {
		if os.Args[1] == "viewer" {
			localhost = "127.0.0.2"
		}
		for i := range tcp {
			tcp[i] -= 2000
		}
		for i := range udp {
			udp[i] -= 2000
		}
		if err := run(); err != nil {
			os.Exit(1)
		}
		return
	}
	os.Exit(m.Run())
}

func TestPair(t *testing.T) {
	ctx, stop := context.WithTimeout(context.Background(), 15*time.Second)
	defer stop()
	h, err := gather(ctx, false)
	if err != nil {
		t.Fatal(err)
	}
	defer h.agent.Close()
	v, err := gather(ctx, false)
	if err != nil {
		t.Fatal(err)
	}
	defer v.agent.Close()
	server := make(chan *quic.Conn, 1)
	go func() {
		c, err := h.connect(ctx, true, v.local)
		if err != nil {
			t.Error(err)
		}
		server <- c
	}()
	client, err := v.connect(ctx, false, h.local)
	if err != nil {
		t.Fatal(err)
	}
	defer client.CloseWithError(0, "")
	srv := <-server
	if srv == nil {
		t.Fatal("no peer")
	}
	defer srv.CloseWithError(0, "")
	data := bytes.Repeat([]byte("PrismLink!"), 153)
	if err = sendPacket(srv, 1, 42, data); err != nil {
		t.Fatal(err)
	}
	var parts fragments
	for i := 0; i < 2; i++ {
		packet, err := client.ReceiveDatagram(ctx)
		if err != nil {
			t.Fatal(err)
		}
		kind, body := parts.add(packet)
		if i == 1 && (kind != 1 || !bytes.Equal(body, data)) {
			t.Fatal("video datagram")
		}
	}
	stream, err := client.OpenStreamSync(ctx)
	if err != nil {
		t.Fatal(err)
	}
	if _, err = stream.Write([]byte("test")); err != nil {
		t.Fatal(err)
	}
	stream.Close()
	remote, err := srv.AcceptStream(ctx)
	if err != nil {
		t.Fatal(err)
	}
	b := make([]byte, 10)
	n, _ := remote.Read(b)
	if !bytes.Equal(b[:n], []byte("test")) {
		t.Fatal("control stream")
	}
}
func TestRestricted(t *testing.T) {
	if usable(net.ParseIP("127.0.0.1")) || usable(net.ParseIP("169.254.169.254")) {
		t.Fatal("invalid candidate filter")
	}
	for _, port := range tcp {
		if port == 47990 || port == 48012 {
			t.Fatal("administration port")
		}
	}
	var f fragments
	for _, b := range [][]byte{nil, {0, 0, 0, 0, 0, 0, 9, 1}, {9, 0, 0, 0, 0, 0, 1, 1}, {0, 0, 0, 0, 0, 0, 2, 1}} {
		if _, p := f.add(b); p != nil {
			t.Fatal("malformed datagram")
		}
	}
}
