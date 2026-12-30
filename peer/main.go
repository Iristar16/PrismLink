// PrismLink's per-session transport. Only the parent app can exchange offers
// over stdin/stdout. No public listener, persistent key, or relay configuration.
package main

import (
	"bufio"
	"bytes"
	"context"
	"crypto/ecdsa"
	"crypto/elliptic"
	"crypto/rand"
	"crypto/tls"
	"crypto/x509"
	"encoding/json"
	"errors"
	"fmt"
	"math/big"
	"net"
	"os"
	"time"

	"github.com/pion/ice/v4"
	"github.com/pion/stun/v4"
	quic "github.com/quic-go/quic-go"
)

type offer struct {
	User       string
	Password   string
	Cert       []byte
	Candidates []string
	Mapping    string `json:",omitempty"`
	Retry      *offer `json:",omitempty"`
}
type endpoint struct {
	agent *ice.Agent
	cert  tls.Certificate
	local offer
}

func gather(ctx context.Context, urls []*stun.URI) (*endpoint, error) {
	return gatherNetworks(ctx, urls, []ice.NetworkType{ice.NetworkTypeUDP4, ice.NetworkTypeUDP6})
}

func gatherNetworks(ctx context.Context, urls []*stun.URI, networks []ice.NetworkType) (*endpoint, error) {
	key, err := ecdsa.GenerateKey(elliptic.P256(), rand.Reader)
	if err != nil {
		return nil, err
	}
	now := time.Now()
	tmpl := &x509.Certificate{SerialNumber: big.NewInt(1), NotBefore: now.Add(-time.Hour), NotAfter: now.Add(24 * time.Hour), DNSNames: []string{"peer.prismlink.invalid"}, KeyUsage: x509.KeyUsageDigitalSignature, ExtKeyUsage: []x509.ExtKeyUsage{x509.ExtKeyUsageClientAuth, x509.ExtKeyUsageServerAuth}}
	der, err := x509.CreateCertificate(rand.Reader, tmpl, tmpl, &key.PublicKey, key)
	if err != nil {
		return nil, err
	}
	opts := []ice.AgentOption{
		ice.WithNetworkTypes(networks), ice.WithInterfaceFilter(physicalCandidate), ice.WithMaxBindingRequests(14),
		ice.WithMulticastDNSMode(ice.MulticastDNSModeDisabled), ice.WithIPFilter(usable), ice.WithRemoteIPFilter(usable),
		ice.WithSTUNGatherTimeout(3500 * time.Millisecond),
	}
	types := []ice.CandidateType{ice.CandidateTypeHost}
	if len(urls) > 0 {
		opts = append(opts, ice.WithUrls(urls))
		types = append(types, ice.CandidateTypeServerReflexive)
	}
	agent, err := ice.NewAgentWithOptions(append(opts, ice.WithCandidateTypes(types))...)
	if err != nil {
		return nil, err
	}
	ok := false
	defer func() {
		if !ok {
			agent.Close()
		}
	}()
	done := make(chan struct{})
	if err = agent.OnCandidate(func(c ice.Candidate) {
		if c == nil {
			close(done)
		}
	}); err != nil {
		return nil, err
	}
	if err = agent.GatherCandidates(); err != nil {
		return nil, err
	}
	select {
	case <-ctx.Done():
		return nil, ctx.Err()
	case <-done:
	}
	u, p, err := agent.GetLocalUserCredentials()
	if err != nil {
		return nil, err
	}
	plan := offer{User: u, Password: p, Cert: der}
	local, err := agent.GetLocalCandidates()
	if err != nil {
		return nil, err
	}
	plan.Candidates = candidates(local)
	if len(plan.Candidates) == 0 {
		return nil, errors.New("no candidates")
	}
	ok = true
	return &endpoint{agent, tls.Certificate{Certificate: [][]byte{der}, PrivateKey: key}, plan}, nil
}

// ICE selects and owns a single packet path. QUIC gets a stable peer address
// even when an ICE candidate pair changes on the same authenticated session.
type packetPath struct {
	*ice.Conn
	peer net.Addr
}

func (p packetPath) ReadFrom(b []byte) (int, net.Addr, error) {
	n, err := p.Read(b)
	return n, p.peer, err
}
func (p packetPath) WriteTo(b []byte, _ net.Addr) (int, error) { return p.Write(b) }

func (e *endpoint) connect(ctx context.Context, host bool, remote offer) (*quic.Conn, error) {
	if len(remote.Candidates) < 1 || len(remote.Candidates) > 16 || len(remote.User) < 4 || len(remote.User) > 256 || len(remote.Password) < 22 || len(remote.Password) > 256 {
		return nil, errInvalid
	}
	cert, err := x509.ParseCertificate(remote.Cert)
	if err != nil {
		return nil, errInvalid
	}
	roots := x509.NewCertPool()
	roots.AddCert(cert)
	tc := &tls.Config{Certificates: []tls.Certificate{e.cert}, MinVersion: tls.VersionTLS13, NextProtos: []string{"prismlink/1"},
		ServerName: "peer.prismlink.invalid", RootCAs: roots, SessionTicketsDisabled: true,
		VerifyConnection: func(cs tls.ConnectionState) error {
			if len(cs.PeerCertificates) != 1 || !bytes.Equal(cs.PeerCertificates[0].Raw, remote.Cert) {
				return errors.New("unpaired peer")
			}
			return nil
		},
	}
	if host {
		tc.ClientCAs = roots
		tc.ClientAuth = tls.RequireAndVerifyClientCert
	}
	accepted := 0
	for _, line := range remote.Candidates {
		c, err := ice.UnmarshalCandidate(line)
		if err != nil || !c.NetworkType().IsUDP() || c.Component() != 1 || c.Port() < 1024 || c.Port() > 65535 || !net.ParseIP(c.Address()).IsGlobalUnicast() ||
			(c.Type() != ice.CandidateTypeHost && c.Type() != ice.CandidateTypeServerReflexive) {
			return nil, errInvalid
		}
		if !usable(net.ParseIP(c.Address())) {
			continue
		}
		accepted++
		if err = e.agent.AddRemoteCandidate(c); err != nil {
			return nil, err
		}
	}
	if accepted == 0 {
		return nil, errInvalid
	}
	var path *ice.Conn
	if host {
		path, err = e.agent.Accept(ctx, remote.User, remote.Password)
	} else {
		path, err = e.agent.Dial(ctx, remote.User, remote.Password)
	}
	if err != nil {
		return nil, err
	}
	pc := packetPath{path, path.RemoteAddr()}
	if pc.peer == nil {
		return nil, errors.New("missing path")
	}
	cfg := &quic.Config{EnableDatagrams: true, MaxIncomingStreams: 32, MaxIncomingUniStreams: -1, KeepAlivePeriod: 3 * time.Second, MaxIdleTimeout: 15 * time.Second, InitialPacketSize: 1200, DisablePathMTUDiscovery: true}
	if !host {
		conn, err := quic.Dial(ctx, pc, pc.peer, tc, cfg)
		if err != nil {
			return nil, errHandshake
		}
		return conn, nil
	}
	l, err := quic.Listen(pc, tc, cfg)
	if err != nil {
		return nil, err
	}
	// quic.Listen owns the transport for the lifetime of the accepted session.
	c, err := l.Accept(ctx)
	if err != nil {
		l.Close()
		return nil, errHandshake
	}
	go func() { <-c.Context().Done(); l.Close() }()
	return c, nil
}

func run() error {
	// The parent never passes passwords, offers or keys on the command line.
	if len(os.Args) != 2 || (os.Args[1] != "host" && os.Args[1] != "viewer") {
		return errors.New("role")
	}
	host := os.Args[1] == "host"
	ctx, cancel := context.WithCancel(context.Background())
	defer cancel()
	lines := make(chan string, 1)
	go func() {
		defer cancel()
		s := bufio.NewScanner(os.Stdin)
		if s.Scan() {
			lines <- s.Text()
		}
		for s.Scan() {
			return
		}
	}()
	setup, stop := context.WithTimeout(ctx, 55*time.Second)
	defer stop()
	// Gather fresh sockets in parallel. No extra authentication or relay.
	discovery, finish := context.WithTimeout(setup, 7*time.Second)
	defer finish()
	urls := resolveServers(discovery, net.DefaultResolver.LookupIP)
	mapped := make(chan string, 1)
	go func() { mapped <- mapping(discovery, urls) }()
	extra := make(chan *endpoint, 1)
	go func() {
		alt, _ := gatherNetworks(discovery, urls, []ice.NetworkType{ice.NetworkTypeUDP4})
		extra <- alt
	}()
	ep, err := gather(discovery, urls)
	alt := <-extra
	if err != nil {
		if alt != nil {
			alt.agent.Close()
		}
		fmt.Println("ERROR GATHER")
		return err
	}
	defer ep.agent.Close()
	if alt != nil {
		defer alt.agent.Close()
	}
	ep.local.Mapping = <-mapped
	ep.local = pack(ep.local, alt)
	finish()
	if err = json.NewEncoder(os.Stdout).Encode(ep.local); err != nil {
		return err
	}
	var other offer
	select {
	case <-setup.Done():
		return setup.Err()
	case line := <-lines:
		if len(line) > 5000 || json.Unmarshal([]byte(line), &other) != nil {
			return errors.New("input")
		}
	}
	attempt, endAttempt := context.WithTimeout(setup, 24*time.Second)
	defer endAttempt()
	c, err := establish(attempt, host, ep, alt, other, 10*time.Second, func() { fmt.Println("RETRY") })
	if err != nil {
		report(err, ep.local, other)
		return err
	}

	defer c.CloseWithError(0, "closed")
	ready := false
	err = desktop(ctx, c, host, func() { ready = true; fmt.Println("READY") })
	if !ready && err != nil {
		fmt.Println("ERROR PORT")
	}
	return err
}
func main() {
	if err := run(); err != nil {
		os.Exit(1)
	}
}
