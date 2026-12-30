# PrismLink 1.4.2

Closing the main window hides it in the tray. **Connections and sharing stay active.** On Windows, click the PrismLink icon in the notification area or launch the app again to restore the window. If the icon is hidden, expand the overflow menu. Right-click the icon and choose **Quit PrismLink** or **Stop sharing and quit** to disconnect and revoke access. On Mac, use the PrismLink menu bar icon.

PrismLink is a bilingual remote desktop application for Windows and macOS. Only share with someone you trust. The viewer can see the screen, hear audio and operate the host's keyboard and mouse.

## Install

- **Windows x64** — Run PrismLink-Setup-x64.exe or extract the portable ZIP and launch PrismLink.exe. Both bundles include the streaming engines.
- **Mac** — Choose arm64 for Apple silicon or x64 for Intel. Extract the archive and move PrismLink.app into Applications. Open the included disk images and install PrismViewer for viewing and Sunshine for sharing. Allow screen recording and Accessibility for sharing. Viewer controls run inside PrismViewer without Accessibility permission. macOS builds are experimental.
- The Windows app is unsigned. Mac builds use ad hoc signing and are not notarized. Verify the checksums in the release. Keep your system security settings enabled.

Select **Control** or **Share** in the sidebar and choose **LAN** or **Internet**. In a narrow window, hover over a sidebar icon to see its label. **Device info** is at the bottom left. **Stream settings** is below the connection form.

Use the language button at the top right to switch between English and Chinese. Your preference is saved locally. Moonlight and Sunshine manage their own languages.

## Internet direct connection

1. Use version 1.3.0 or later on both computers. On the host, select **Share → Internet**. On first use, scan the private QR code with Google or Microsoft Authenticator and enter the six digits. Set a 10–64 character password and select **Start sharing**.
2. Under **Control → Internet**, enter the host's 12-digit code, password and a fresh authenticator code. A code used during enrollment cannot be reused. Check your clock if verification fails. After repeated failures, wait a minute.
3. Only one viewer can connect at a time. Stop sharing to revoke access and expire the device code. To change phones, use **Link again** on the host. The old binding remains valid until the new one is confirmed.

Cloudflare handles rendezvous and STUN. The host checks both factors. The seed stays in Windows user-protected storage or macOS Keychain. The peers exchange addresses to establish a direct encrypted link. Video, audio and input never use a relay. Some networks block direct UDP and will fail to connect. Do not forward the host's ports. Start with 1080p60 and increase quality if your connection supports it.

## Connect over a trusted LAN or VPN

1. Open **Share → LAN** on the host and select its private IPv4 address. Leave the password blank for PIN approval only, or set a separate 10–64 character password for this sharing session. Select **Start sharing**. Anyone with this password can connect directly while sharing is enabled.
2. On the viewer select **Control → LAN** and enter the host address. For **PIN**, click **Pair device**, verify the request on the host and enter the four digits displayed by Moonlight. After approval close the pairing prompt and click **Connect**. For **Password**, enter the sharing password and click **Connect**.
3. Move the pointer to the top center of the video to choose **Window** or **Full screen**. The toolbar hides automatically. To change the next launch mode, open stream settings and toggle **Windowed mode**.
4. Ctrl + Alt + Shift + Q disconnects the viewer. Select **Stop & revoke access** on the host to end all access. PIN approvals otherwise last until sharing stops. A password connection uses its own temporary identity.

## Direct routing on Mac

Before connecting, open **Device info → Enable direct** in PrismLink. This backs up the current user's global Clash Verge Rev script and adds two rules across profiles for streaming ports on private networks. Clash will be asked to quit and reopen if running. Connections may drop briefly. If relaunch fails, quit and reopen Clash. If closed, it reads the rules at next launch.

Use Rule mode. Global proxy mode ignores these rules. TUN can still count direct traffic. Matching uses destination IPv4 range, protocol and port, so other apps using the same targets and ports also match. For removal select **Remove rules**. PrismLink leaves manual installations alone. The button requires the standard stable Clash Verge Rev profiles/Script.js and a conventional function main entry. Keep backups in ~/Library/Application Support/PrismLink/ClashBackups private.

## Switch host screens

Move to the top center of the stream and select **Screen 1** or **Screen 2**. Use an extended desktop on the host. Screen order follows the host streaming service and can differ from Windows display numbers. Switching does not change the primary monitor or desktop layout. With only one display, both buttons select it. On Mac, replace **both** PrismLink.app and PrismViewer.app from the new archive, including the bundled PrismViewer-1.2.4.dmg.

## Mac toolbar and scrolling

Start the connection in PrismLink. The toolbar appears for about four seconds, then when you move to the top center of the video. Click Window or Full screen. If needed, press Control + Option + Shift + X. Check Device info after disconnecting to see if the toolbar appeared and the viewer received scroll input.

Adjust Remote scroll speed in stream settings, apply and reconnect. Try 25% or 10–15% for a lighter response. Set 100% for original speed. The setting affects trackpads and wheel scrolling inside the session. Pointer motion stays unchanged.

## Quality and troubleshooting

- Open the resolution and FPS selector to adjust the bitrate, preset or codec. 4K at 120 FPS is a target. Check received and rendered frame rates with Ctrl + Alt + Shift + S. Try 4K60 or 1440p120 if frames drop.
- Use a trusted network and allow the apps only there. Password access also needs TCP 48012 on the selected private address. After repeated failures, wait 30 seconds. Do not expose the host to the public internet.
- If the toolbar is unavailable, Ctrl + Alt + Shift + X toggles display mode. On Mac use Control + Option + Shift + X.
- Data is stored under %LOCALAPPDATA%\PrismLink on Windows and ~/Library/Application Support/PrismLink on Mac. This directory can contain private keys and logs. Keep it private.

## Components

The packages include Moonlight Qt 6.2.0 (modified as PrismViewer on Mac) and Sunshine v2026.914.233613. See [component notices](第三方组件.md) and the licenses folder for licenses, corresponding source links and build information. [Moonlight source](https://github.com/moonlight-stream/moonlight-qt/tree/v6.2.0) and [Sunshine source](https://github.com/SunshineStream/Sunshine/tree/v2026.914.233613) use submodules. Check out the exact tags recursively when building.
