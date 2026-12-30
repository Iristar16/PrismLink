package main

import (
	"context"
	"encoding/json"
	"errors"
	"net"
	"strings"
	"sync/atomic"
	"testing"
	"time"

	"github.com/pion/ice/v4"
	"github.com/pion/stun/v4"
	quic "github.com/quic-go/quic-go"
)

func TestRoutes(t *testing.T) {
	for _, n := range []string{"utun3", "VMware Network Adapter VMnet8", "Meta Tunnel", "vEthernet (WSL)", "VirtualBox Host-Only Ethernet Adapter"} {
		if physicalCandidate(n) {
			t.Fatal(n)
		}
	}
	for _, n := range []string{"以太网", "en0", "Wi-Fi", "vEthernet (External)"} {
		if !physicalCandidate(n) {
			t.Fatal(n)
		}
	}
	for _, ip := range []string{"198.18.0.1", "198.19.255.254", "127.0.0.1", "fe80::1", "::", "224.0.0.1", "0.1.2.3"} {
		if usable(net.ParseIP(ip)) {
			t.Fatal(ip)
		}
	}
	for _, ip := range []string{"192.168.1.5", "10.0.0.2", "100.64.1.5", "2001:db8::1"} {
		if !usable(net.ParseIP(ip)) {
			t.Fatal(ip)
		}
	}
	var local []ice.Candidate
	for _, ip := range []string{"192.168.0.8", "198.18.0.1", "2001:db8::8"} {
		c, err := ice.UnmarshalCandidate("1 1 udp 2113937151 " + ip + " 40555 typ host")
		if err != nil {
			t.Fatal(err)
		}
		local = append(local, c)
	}
	lines := candidates(local)
	if len(lines) != 2 || !strings.Contains(lines[0], "2001:db8::8") {
		t.Fatal("IPv6 order or synthetic filter")
	}
	if len(servers) < 2 {
		t.Fatal("STUN fallback missing")
	}
	for _, s := range servers {
		u, e := stun.ParseURI(s)
		if e != nil || u.Scheme != stun.SchemeTypeSTUN {
			t.Fatal("non-STUN URL")
		}
	}
}
func TestMapping(t *testing.T) {
	a := &net.UDPAddr{IP: net.ParseIP("192.0.2.8"), Port: 4567}
	if compareMapping(a, a) != "stable" || compareMapping(a, &net.UDPAddr{IP: a.IP, Port: 4568}) != "variable" || compareMapping(a, &net.UDPAddr{IP: net.ParseIP("192.0.2.9"), Port: a.Port}) != "egress" {
		t.Fatal("mapping classification")
	}
	pub := offer{Candidates: []string{"1 1 udp 2113937151 192.0.2.2 40123 typ srflx raddr 0.0.0.0 rport 0"}}
	if failure(offer{}, pub) != "LOCAL" || failure(pub, offer{}) != "REMOTE" || failure(pub, pub) != "UDP" {
		t.Fatal("missing candidates")
	}
	for _, s := range []string{"stable", "variable", "egress"} {
		pub.Mapping = s
		if failure(pub, pub) != strings.ToUpper(s) {
			t.Fatal(s)
		}
	}
}
func TestBoundedPlan(t *testing.T) {
	o := offer{User: "abcdefgh", Cert: make([]byte, 440), Password: strings.Repeat("a", 32)}
	for range 12 {
		o.Candidates = append(o.Candidates, strings.Repeat("x", 170))
	}
	plan := pack(o, &endpoint{local: o})
	b, err := json.Marshal(plan)
	if err != nil || len(b) > 4000 || plan.Retry == nil || len(plan.Retry.Candidates) < 2 {
		t.Fatal("unbounded retry")
	}
	var old struct {
		User       string
		Candidates []string
		Cert       []byte
	}
	if json.Unmarshal(b, &old) != nil || len(old.Candidates) == 0 || old.User != o.User {
		t.Fatal("legacy compatibility")
	}
}
func TestRetryDirect(t *testing.T) {
	ctx, cancel := context.WithTimeout(context.Background(), 8*time.Second)
	defer cancel()
	makeEP := func() *endpoint {
		ep, err := gather(ctx, nil)
		if err != nil {
			t.Fatal(err)
		}
		t.Cleanup(func() { ep.agent.Close() })
		return ep
	}
	h, v, h2, v2 := makeEP(), makeEP(), makeEP(), makeEP()
	h.local = pack(h.local, h2)
	v.local = pack(v.local, v2)
	// Incorrect credentials only on the first socket pair simulate lost checks.
	a, b := h.local, v.local
	a.Password = strings.Repeat("x", 32)
	b.Password = strings.Repeat("y", 32)
	var retries atomic.Int32
	retry := func() { retries.Add(1) }
	ready := make(chan *quic.Conn, 1)
	go func() {
		c, err := establish(ctx, true, h, h2, b, 450*time.Millisecond, retry)
		if err != nil {
			t.Error(err)
		}
		ready <- c
	}()
	c, err := establish(ctx, false, v, v2, a, 450*time.Millisecond, retry)
	server := <-ready
	if err != nil || server == nil || retries.Load() != 2 {
		t.Fatal("fresh sockets failed", err, retries.Load())
	}
	defer c.CloseWithError(0, "")
	defer server.CloseWithError(0, "")
	if err = c.SendDatagram([]byte("test")); err != nil {
		t.Fatal(err)
	}
	d, e := server.ReceiveDatagram(ctx)
	if e != nil || string(d) != "test" {
		t.Fatal("retry datagram")
	}
}
func TestNoInvalidRetry(t *testing.T) {
	ctx, cancel := context.WithTimeout(context.Background(), 3*time.Second)
	defer cancel()
	ep, e := gather(ctx, nil)
	if e != nil {
		t.Fatal(e)
	}
	defer ep.agent.Close()
	alt, e := gather(ctx, nil)
	if e != nil {
		t.Fatal(e)
	}
	defer alt.agent.Close()
	ep.local = pack(ep.local, alt)
	_, err := establish(ctx, true, ep, alt, offer{Retry: &alt.local}, time.Second, func() { t.Fatal("invalid offer retried") })
	if !errors.Is(err, errInvalid) {
		t.Fatal(err)
	}
}

func TestProviderOutage(t *testing.T) {
	ctx, cancel := context.WithTimeout(context.Background(), 300*time.Millisecond)
	defer cancel()
	urls := resolveServers(ctx, func(ctx context.Context, family, host string) ([]net.IP, error) {
		if host == "stun.cloudflare.com" {
			<-ctx.Done()
			return nil, ctx.Err()
		}
		if family == "ip4" {
			return []net.IP{net.ParseIP("192.0.2.1")}, nil
		}
		return nil, errors.New("no IPv6")
	})
	if len(urls) != 1 || urls[0].Host != "192.0.2.1" || mapping(ctx, urls) != "" {
		t.Fatal("partial DNS outage")
	}
	if hasPublic(offer{Candidates: []string{"1 1 udp 2113937151 100.64.1.1 40123 typ host"}}) {
		t.Fatal("carrier address treated as public")
	}
}
