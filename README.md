# PrismLink

**Remote desktop for Windows and macOS with direct Internet, LAN and VPN connections.** On a LAN, use a PIN or a session password. Over the Internet, use a device code, password and authenticator code.

**Windows 与 macOS 远程桌面，支持外网直连、局域网和 VPN。** 局域网可选验证码或本次共享密码。外网直连需输入设备码、密码和手机动态码。

[Download / 下载](https://github.com/Iristar16/PrismLink/releases/latest) · [English guide](Quickstart.md) · [中文使用说明](使用说明.md) · [测试记录](验收记录.md)

| English | 简体中文 |
|---|---|
| ![Connect](docs/client-en.png) | ![连接远程电脑](docs/client-zh.png) |
| ![Direct Internet connection](docs/internet-en.png) | ![外网直连](docs/internet-zh.png) |
| ![Share this computer](docs/host-en.png) | ![共享本机](docs/host-zh.png) |
| ![Display toolbar](docs/toolbar-en.png) | ![悬浮工具栏](docs/toolbar-zh.png) |

## Switch screens / 双屏切换

Move to the top center of the stream and select **Screen 1** or **Screen 2**. Use an extended desktop on the host. Screen order follows the host streaming service and can differ from Windows display numbers. Switching does not change the primary monitor or desktop layout. With only one display, both buttons select it. On Mac, update both PrismLink.app and PrismViewer.app from the new package.

将指针移到远程画面顶部中央，点击「屏幕 1」或「屏幕 2」。屏幕按被控端串流服务的识别顺序编号，可能与 Windows 设置中的编号不同。两台显示器需处于扩展模式。切换只改变串流画面，不改变主屏或桌面布局。单屏电脑点击「屏幕 2」仍显示原屏。 Mac 请同时更新 PrismLink.app 和随包的 PrismViewer.app。

## Mac viewer / Mac 控制端

Install PrismLink.app and PrismViewer.app (inside the bundled DMG) into Applications. Start from PrismLink. The toolbar appears for four seconds at startup and returns at the top center of the video. Adjust Remote scroll speed in stream settings and reconnect. The default is 25%.

将新版 PrismLink.app 和随包磁盘映像中的 PrismViewer.app 放入「应用程序」。从 PrismLink 连接。工具栏在开场显示约四秒，之后移到画面顶部中央可唤出。画质设置中的「远程滚动速度」默认 25%，调整后请重连。

## Clash Verge Rev / Mihomo

Mac 版打开「本机状态 → 启用直连」即可。运行中的 Clash 将尝试重启，网络可能短暂中断。请使用规则模式。以下独立脚本供 Windows 和旧版使用。

On Mac choose **Device info → Enable direct** in Rule mode. This requests a restart of Clash if running and may briefly interrupt connections. The standalone script below is optional for Windows and older releases.

[下载直连脚本 / Download direct routing script](https://github.com/Iristar16/PrismLink/releases/download/v1.2.2/PrismLink-Direct.js) · [查看源码 / View script](PrismLink-Direct.js)

Windows 和 Mac 均可使用。在运行 Clash Verge Rev 的电脑上选择「规则」模式，进入「订阅」的全局扩展脚本。若只有默认模板，复制本脚本全部内容，保存并重新应用配置。已有自定义脚本时，只追加 addPrismLinkDirect 函数，并在原 main 返回最终配置之前调用 addPrismLinkDirect(config)。请保留自己的其他逻辑。重新连接远程桌面，在「连接」里查看策略是否为 DIRECT。

脚本只按目标 IPv4、协议和目标端口匹配。范围包括 10.0.0.0/8、172.16.0.0/12、192.168.0.0/16 和 100.64.0.0/10。同网段内其他应用访问相同端口也会命中。TUN 仍可能显示流量，DIRECT 表示不经代理节点。需要组网的地址仍依赖原来的网络路由。

On Windows or Mac, use Rule mode. Under Profiles, open the global extension script. Replace the default template with the linked script. If you already have a custom script, append only the addPrismLinkDirect function and call addPrismLinkDirect(config) before your existing main returns the final config. Save, reapply and reconnect. Check Connections for DIRECT. Matching uses destination IPv4 range, protocol and port, so other apps using the same targets also match. TUN may still count direct traffic.

## Internet / 外网直连

Use PrismLink 1.3.0 or later on both computers. Select **Share → Internet** on the host. Link a phone authenticator and set a password. Under **Control → Internet**, enter the 12-digit device code, password and fresh six-digit authenticator code. Direct UDP is required. There is no relay fallback.

两端需使用 1.3.0 或更高版本。被控端选择「共享本机 → 外网直连」，绑定手机验证器并设置密码。控制端选择「远程控制 → 外网直连」，输入十二位设备码、密码和新的六位动态码。限制 UDP 的网络可能无法直连，未开启中继。详见[配对服务构建与验收](pairing/README.md)。

**1.5.0** · Upgrade both devices for one automatic retry with fresh UDP ports. Address discovery uses Cloudflare and Google STUN. Reports distinguish changing mappings, UDP failure, handshake errors and local port conflicts. See the [optional Clash Verge rules](PrismLink-Clash-Verge.yaml).

**1.5.0** · 两端升级后可自动换端口重试一次。通过 Cloudflare 和 Google STUN 发现地址，分别提示映射变化、UDP 未连通、握手失败和本机端口冲突。可选用 [Clash Verge 规则](PrismLink-Clash-Verge.yaml)。

## LAN quick start

1. Install PrismLink on both computers. Select **English** or **中文** at the top right. Windows packages include both engines. On Mac, install PrismViewer and Sunshine from the included DMGs for the roles you need.
2. On the host, choose **Share → LAN** and select a private IPv4 address. Leave the password blank for PIN approval only. A sharing password allows anyone who knows it to connect directly while sharing is enabled.
3. On the viewer, choose **Control → LAN**, enter the host address and pair with a PIN or enter the password. Move the pointer to the top center of the video for **Full screen** and **Window**.
4. Select **Stop & revoke access** on the host when finished. No public relay or unattended startup service is included.

## 局域网快速开始

1. 两台电脑分别运行软件，右上角可切换中英文。Windows 包自带串流组件。Mac 请从随包 DMG 安装所需的 PrismViewer 和 Sunshine。
2. 在被控端选择「共享本机 → 局域网」并选好内网 IPv4 地址。密码留空时只接受验证码配对。设置密码后，知道密码的人在共享期间可以直接连接。
3. 在控制端选择「远程控制 → 局域网」，填写地址，用验证码配对或输入密码。鼠标移到画面顶部中央可切换「全屏」和「窗口」。
4. 操作完成后，在被控端点击「停止共享并撤销授权」。请只在可信局域网或虚拟专网中使用。软件不提供公网中继，也不安装开机远控服务。

## Downloads / 下载

| Platform / 平台 | Package / 文件 |
|---|---|
| Windows x64 installer / 安装版 | [PrismLink-Setup-x64.exe](https://github.com/Iristar16/PrismLink/releases/latest/download/PrismLink-Setup-x64.exe) |
| Windows x64 portable / 免安装版 | [PrismLink-Windows-x64.zip](https://github.com/Iristar16/PrismLink/releases/latest/download/PrismLink-Windows-x64.zip) |
| Mac Apple silicon / 苹果芯片 | [PrismLink-macOS-arm64.zip](https://github.com/Iristar16/PrismLink/releases/latest/download/PrismLink-macOS-arm64.zip) |
| Mac Intel | [PrismLink-macOS-x64.zip](https://github.com/Iristar16/PrismLink/releases/latest/download/PrismLink-macOS-x64.zip) |

**Testing and limits.** 4K at 120 FPS is a selectable target. A previous single-PC loopback run rendered 51.66 FPS at that setting. Two-device performance and Mac operation remain unverified. Windows binaries are unsigned. Mac builds use ad hoc signing without notarization. Check SHA256.txt before installation.

**实测与限制**　4K 120 FPS 是可选目标。早期版本在同一台电脑上同时编码解码，实测平均渲染 51.66 FPS。尚未验证异机性能和 Mac 真机运行。Windows 程序未签名，Mac 为临时签名、未经公证。请先核对 SHA256.txt。

## Build from source

On Windows x64 with Go 1.27.5, .NET 10 SDK, PowerShell 7.4+ and Python 3.10+, run `pwsh -File ./build/release.ps1 -PairingEndpoint wss://prismlink-pair.example.workers.dev/v1`. Add `-Iscc "C:\path\to\ISCC.exe"` for the optional Windows installer. Outputs go to `dist/1.5.0`. The script downloads the pinned upstream components, verifies checksums, runs tests and cross-builds Windows and Mac packages. Run `dotnet run --project test` for the basic checks. See [third-party notices](第三方组件.md) for the upstream licenses and sources.

## 源码构建

请把示例地址换成已部署的配对服务地址。在 Windows x64 安装 Go 1.27.5、.NET 10 SDK、PowerShell 7.4 或更高版本、Python 3.10 或更高版本。在本项目目录运行以下命令。

```powershell
pwsh -File ./build/release.ps1 -PairingEndpoint wss://prismlink-pair.example.workers.dev/v1
```

脚本执行 build/fetch.ps1 从固定的官方 GitHub 版本下载串流组件与临时签名工具并比对 SHA-256，再用 NuGet 锁文件还原依赖、运行基础测试、发布各平台版本并在 dist/1.5.0 生成归档及校验值。Windows 直接运行 dist/1.5.0/PrismLink.exe。Mac 包只完成临时签名，未做 Developer ID 签名和公证。开发时在下载依赖后执行 dotnet run --project src -r win-x64。构建使用现成图标和背景，需要重新生成这些资源时使用 Node.js 24、ImageMagick 7 并运行 node design/graphics.mjs。

生成当前用户的 Windows 安装程序时，在上述命令后加上 `-Iscc "C:\路径\ISCC.exe"`，本次使用 Inno Setup 6.7.4。未传入该参数时，脚本仅生成 Windows 便携版、两个 Mac 包和源码包。

界面内嵌的三档 PrismLink Sans 字体已包含在源码中。增加界面文字后，可用 fontTools 4.69.1 及原始可变字体 Noto Sans SC 2.004、DM Sans 4.004 运行 `python design/fonts.py path/to/noto.ttf path/to/dmsans.ttf`。脚本先核验字体文件哈希，随后重建界面字符集并检查数字宽度。

## 验证

- dotnet run --project test 检查命令行、目标地址限制、本地网卡和密码通道。
- dotnet run --project test -- --password-loopback 在 Windows 使用临时目录和 127.0.0.1 的独立测试端口，检查错误密码、手动验证码请求与密码登录并存、Moonlight 获取桌面列表、断开撤权和限速。测试不启动桌面串流。
- dotnet run --project test -- --loopback --reject --stream 用临时隔离配置在 127.0.0.1 运行真实端点，测试拒绝、配对、4K120 协商、视频加密和撤权。额外指定 --1440 可改用 1440p120。需要交互桌面和硬件解码。测试会临时打开客户端并捕获当前桌面，请先收起敏感内容。该模式关闭主机音频、键鼠注入，进程结束后清理临时目录。串流端口只绑定回环，组件仍可能执行局域网发现和检查更新。
- benchmark 目录有独立的 AMD HEVC 吞吐量脚本，需要已有支持 AMF 和 D3D11VA 的 FFmpeg。
- src/Streaming.cs 构造画质参数并检测用户指定的主机，src/Engines.cs 管理两个引擎，src/HostApi.cs 写入独立配置并在本机完成配对，src/MainWindow.axaml 及其代码文件为中文界面。

密码通道仅在设置密码后启动。PasswordChannel.cs 使用 Bouncy Castle 的 J-PAKE 进行双向密码认证，认证后用 HKDF-SHA256 和 AES-GCM 交换临时证书信息。PasswordPairing.cs 在共享端本机回环上完成 Sunshine 内部配对，使用随机请求标识区分手动请求。PasswordAccess.cs 负责按连接撤销授权。ClientIdentity.cs 生成控制端的临时密钥，私钥保留在本机。

源码包包含 PrismLink 源码、依赖清单与构建脚本。独立运行的第三方组件和对应源代码入口见[第三方组件](第三方组件.md)。

### PrismViewer (macOS, GPL-3.0)

The [Mac build workflow](.github/workflows/mac-viewer.yml) checks out Moonlight Qt 6.2.0 recursively at de2467e433821664cdd2224aad8c89a625be1ad9, applies [the source modifications](viewer/patch.py), runs the scroll tests and builds the universal viewer. Run the Mac toolbar test workflow for the separate SDL window test. For a local rebuild, place the generated DMG in cache/mac and update its SHA-256 in build/mac-assets.json.

## Licensing / 许可

The independently authored PrismLink launcher/wrapper source (original C# and AXAML in `src/`) and the original standalone `PrismLink-Direct.js` use the [MIT + NO ANTHROPIC License (MITNA-1.0)](LICENSE), a source-available license, not an OSI-approved open-source license. This does not apply to GPL-3.0 PrismViewer, Moonlight, Sunshine, third-party-derived code, embedded/bundled third-party components, or fonts. Their original licenses and rights remain intact; see [third-party notices](第三方组件.md) and [licenses/](licenses/).

PrismLink 独立原创的启动器/封装层源码（`src/` 中原创 C#、AXAML）以及原创的独立 `PrismLink-Direct.js` 脚本采用 [MITNA-1.0](LICENSE)，属于源码可见许可，并非 OSI 认可的开源许可证。不适用于 GPL-3.0 PrismViewer（含 `viewer/` 源码与修改）、Moonlight、Sunshine、第三方衍生代码、内嵌或随包分发的第三方组件及字体。各自原有许可和权利不受影响。
