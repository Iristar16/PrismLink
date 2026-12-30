package main

import (
	"context"
	"encoding/json"
	"errors"
	"fmt"
	"net"
	"sort"
	"strings"
	"time"

	"github.com/pion/ice/v4"
	"github.com/pion/stun/v4"
	quic "github.com/quic-go/quic-go"
)

// These interfaces have host-only or tunnel addresses. Do not change OS
// routing or disable a VPN. Ordinary Ethernet, Wi-Fi and routed VPNs remain.
func physicalCandidate(name string) bool {
	n := strings.ToLower(name)
	for _, prefix := range []string{"utun", "vmnet", "vmware network adapter vmnet", "virtualbox host-only", "vethernet (default switch)", "vethernet (wsl", "docker", "clash", "mihomo", "meta tunnel"} {
		if strings.HasPrefix(n, prefix) {
			return false
		}
	}
	return true
}
func usable(ip net.IP) bool {
	if !ip.IsGlobalUnicast() {
		return false
	}
	if v := ip.To4(); v != nil {
		return !(v[0] == 198 && (v[1] == 18 || v[1] == 19)) && v[0] != 0 && v[0] < 240
	}
	return true
}
func rank(c ice.Candidate) int {
	ip := net.ParseIP(c.Address())
	if ip.To4() == nil && !ip.IsPrivate() {
		return 0
	}
	if c.Type() == ice.CandidateTypeServerReflexive {
		return 1
	}
	if !ip.IsPrivate() {
		return 2
	}
	return 3
}
func candidates(local []ice.Candidate) []string {
	sort.SliceStable(local, func(i, j int) bool { return rank(local[i]) < rank(local[j]) })
	var out []string
	for _, c := range local {
		if len(out) < 12 && usable(net.ParseIP(c.Address())) && c.Port() >= 1024 && c.Port() <= 65535 {
			out = append(out, c.Marshal())
		}
	}
	return out
}

var servers = []string{"stun:stun.cloudflare.com:3478", "stun:stun.l.google.com:19302"}

// Resolve once for both ICE attempts. A slow DNS response from one
// provider cannot exhaust the discovery budget for the other.
func resolveServers(parent context.Context, lookup func(context.Context, string, string) ([]net.IP, error)) []*stun.URI {
	ctx, cancel := context.WithTimeout(parent, 1800*time.Millisecond)
	defer cancel()
	result := make(chan *stun.URI, 2*len(servers))
	for _, name := range servers {
		for _, network := range []string{"ip4", "ip6"} {
			go func() {
				u, err := stun.ParseURI(name)
				if err == nil {
					ips, e := lookup(ctx, network, u.Host)
					if e == nil && len(ips) > 0 && ips[0].IsGlobalUnicast() {
						u.Host = ips[0].String()
						result <- u
						return
					}
				}
				result <- nil
			}()
		}
	}
	var urls []*stun.URI
	for range cap(result) {
		select {
		case u := <-result:
			if u != nil {
				urls = append(urls, u)
			}
		case <-ctx.Done():
			return urls
		}
	}
	return urls
}

// Compare STUN mappings from the same IPv4 socket. This is a routing hint,
// not an inference about inbound filtering or the peer's firewall.
func mapping(ctx context.Context, urls []*stun.URI) string {
	var targets []*net.UDPAddr
	for _, u := range urls {
		if ip := net.ParseIP(u.Host).To4(); ip != nil {
			targets = append(targets, &net.UDPAddr{IP: ip, Port: u.Port})
		}
	}
	if len(targets) != 2 || targets[0].IP.Equal(targets[1].IP) {
		return ""
	}
	ctx, cancel := context.WithTimeout(ctx, 2300*time.Millisecond)
	defer cancel()
	conn, err := net.ListenUDP("udp4", &net.UDPAddr{IP: net.IPv4zero})
	if err != nil {
		return ""
	}
	defer conn.Close()
	deadline, _ := ctx.Deadline()
	conn.SetDeadline(deadline)
	stop := context.AfterFunc(ctx, func() { conn.Close() })
	defer stop()
	pending := map[[12]byte]*net.UDPAddr{}
	for _, addr := range targets {
		msg, e := stun.Build(stun.TransactionID, stun.BindingRequest)
		if e != nil {
			return ""
		}
		if _, e = conn.WriteToUDP(msg.Raw, addr); e != nil {
			return ""
		}
		pending[msg.TransactionID] = addr
	}
	buf := make([]byte, 1500)
	var first *net.UDPAddr
	for len(pending) > 0 {
		n, from, err := conn.ReadFromUDP(buf)
		if err != nil {
			return ""
		}
		m := &stun.Message{Raw: buf[:n]}
		if m.Decode() != nil || m.Type != stun.BindingSuccess {
			continue
		}
		src := pending[m.TransactionID]
		if src == nil || !src.IP.Equal(from.IP) || src.Port != from.Port {
			continue
		}
		var addr stun.XORMappedAddress
		if addr.GetFrom(m) != nil || addr.IP.To4() == nil || !usable(addr.IP) || addr.Port < 1 {
			continue
		}
		delete(pending, m.TransactionID)
		if first == nil {
			first = &net.UDPAddr{IP: append(net.IP(nil), addr.IP...), Port: addr.Port}
			continue
		}
		return compareMapping(first, &net.UDPAddr{IP: addr.IP, Port: addr.Port})
	}
	return ""
}
func compareMapping(a, b *net.UDPAddr) string {
	if !a.IP.Equal(b.IP) {
		return "egress"
	}
	if a.Port != b.Port {
		return "variable"
	}
	return "stable"
}

func sharedIPv4(ip net.IP) bool {
	v := ip.To4()
	return v != nil && v[0] == 100 && v[1] >= 64 && v[1] <= 127
}

func hasPublic(o offer) bool {
	for _, s := range o.Candidates {
		c, e := ice.UnmarshalCandidate(s)
		if e != nil {
			continue
		}
		ip := net.ParseIP(c.Address())
		if usable(ip) && !ip.IsPrivate() && !sharedIPv4(ip) {
			return true
		}
	}
	return false
}
func failure(local, remote offer) string {
	switch {
	case !hasPublic(local):
		return "LOCAL"
	case !hasPublic(remote):
		return "REMOTE"
	case local.Mapping == "variable" || remote.Mapping == "variable":
		return "VARIABLE"
	case local.Mapping == "egress" || remote.Mapping == "egress":
		return "EGRESS"
	case local.Mapping == "stable" && remote.Mapping == "stable":
		return "STABLE"
	default:
		return "UDP"
	}
}

// Keep one authorization and a bounded offer. A legacy peer ignores the
// optional second set of ICE credentials and uses the original candidate set.
func pack(plan offer, alt *endpoint) offer {
	if alt == nil {
		return plan
	}
	spare := alt.local
	plan.Retry = &spare
	for {
		raw, err := json.Marshal(plan)
		if err == nil && len(raw) <= 4000 {
			return plan
		}
		if len(spare.Candidates) > 2 {
			spare.Candidates = spare.Candidates[:len(spare.Candidates)-1]
			continue
		}
		if len(plan.Candidates) > 4 {
			plan.Candidates = plan.Candidates[:len(plan.Candidates)-1]
			continue
		}
		plan.Retry = nil
		return plan
	}
}

var errHandshake = errors.New("QUIC handshake")
var errInvalid = errors.New("invalid route")

func establish(ctx context.Context, host bool, ep, alt *endpoint, remote offer, wait time.Duration, retrying func()) (*quic.Conn, error) {
	if alt == nil || ep.local.Retry == nil || remote.Retry == nil {
		if alt != nil {
			alt.agent.Close()
		}
		return ep.connect(ctx, host, remote)
	}
	first, cancel := context.WithTimeout(ctx, wait)
	c, err := ep.connect(first, host, remote)
	cancel()
	if err == nil || ctx.Err() != nil || errors.Is(err, errInvalid) || errors.Is(err, errHandshake) {
		alt.agent.Close()
		return c, err
	}
	ep.agent.Close()
	retrying()
	return alt.connect(ctx, host, *remote.Retry)
}
func report(err error, local, remote offer) {
	code := failure(local, remote)
	if errors.Is(err, errHandshake) {
		code = "TLS"
	}
	if errors.Is(err, errInvalid) {
		code = "OFFER"
	}
	fmt.Println("ERROR " + code)
}
