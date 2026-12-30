# PrismLink rendezvous / 设备配对

This Cloudflare Worker pairs one host and one viewer. Host codes are random for each share. The Worker holds open sockets with WebSocket Hibernation. No explicit SQL writes, scheduled jobs, TURN credentials, remote execution, or media routes are present. The two endpoints exchange four bounded, alternating J-PAKE frames per side. An authenticated exchange carries one-time ICE credentials and both ephemeral TLS certificates. The host checks TOTP before issuing a temporary Sunshine authorization. QUIC authenticates each peer against the certificate received inside that exchange.

## 本地验收

在 Windows 上运行 PowerShell 7，安装 .NET SDK 10、Go 1.27.5、Node.js 24 和 Wrangler 4。所有命令从 PrismLink 项目目录执行。需要 Windows 共享组件和图形环境。

```powershell
./build/fetch.ps1
./build/peer.ps1
wrangler dev --local --ip 127.0.0.1 --port 18874 --config pairing/wrangler.jsonc
```

另开一个终端。测试通过两个不同回环地址模拟两台机器，使用独立端口、临时用户数据和真实的串流引擎。测试禁用键鼠和音频。加上 --stream 可启动一次本机窗口化串流，--4k 请求 4K120。测试不改动真实的手机绑定。

```powershell
dotnet run --project test -c Release -- --internet
dotnet run --project test -c Release -- --internet --stream --4k
```

## Deployment

Use an authorized Workers Free account with a workers.dev subdomain. Verify the account and ensure the Worker name is unused when deploying for the first time. A separate account isolates quotas. Worker requests and Durable Object limits are shared with other applications on the same account. Per-IP throttling is per Cloudflare location. A public endpoint can exhaust the shared quotas. Monitor usage before expanding distribution.

```powershell
wrangler whoami
wrangler deploy --dry-run --config pairing/wrangler.jsonc
wrangler deploy --config pairing/wrangler.jsonc
```

Check the deployed /health response (service PrismLink, version 1, relay false). Set the public wss URL with the /v1 path at build time. Both endpoints must use the same service. Never include Cloudflare credentials in an app or a source archive. Run a local two-endpoint check through the deployed service with the following commands. Replace the example subdomain with the actual one.

```powershell
$pairing = 'wss://prismlink-pair.example.workers.dev/v1'
dotnet run --project test -c Release "-p:PairingEndpoint=$pairing" -- --internet --live-signal
./build/release.ps1 -PairingEndpoint $pairing
```

To stop accepting new sessions, disable this specific Worker. Existing direct sessions are independent of the Worker. Stop sharing on the host to disconnect immediately. Connections can fail behind restrictive NATs or UDP firewalls. There is no relay fallback.
