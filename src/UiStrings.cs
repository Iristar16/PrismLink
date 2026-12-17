using Avalonia;

namespace PrismLink;

internal static class UiStrings
{
    public static void Apply(bool english)
    {
        Lang.English=english;
        var strings=Application.Current!.Resources;
        strings["UiScroll"]=Lang.Text("远程滚动速度","Remote scroll speed");
        strings["UiScrollHint"]=Lang.Text("触控板和滚轮均生效，鼠标移动不变。重连后生效。","Applies to trackpad and wheel scrolling after reconnecting. Pointer speed stays the same.");
        strings["UiInstallViewer"]=Lang.Text("安装或更新 PrismViewer","Set up PrismViewer");
        strings["UiAppTitle"]=Lang.Text("PrismLink  ·  远程桌面", "PrismLink  ·  Remote Desktop");
        strings["UiControl"]=Lang.Text("远程控制", "Control");
        strings["UiShare"]=Lang.Text("共享本机", "Share");
        strings["UiHelp"]=Lang.Text("使用指南", "Help");
        strings["UiStatsHint"]=Lang.Text("控制端按 Ctrl + Alt + Shift + S 查看实际帧率", "Press Ctrl + Alt + Shift + S on the viewer to see FPS");
        strings["UiConnectTitle"]=Lang.Text("连接远程电脑", "Connect to a computer");
        strings["UiEnableSharing"]=Lang.Text("请先在对方电脑上开启「共享本机」", "Start sharing on the remote computer first.");
        strings["UiPinMode"]=Lang.Text("验证码", "PIN");
        strings["UiPassword"]=Lang.Text("密码", "Password");
        strings["UiQualityHint"]=Lang.Text("画质、码率与高级设置", "Quality, bitrate and advanced settings");
        strings["UiQuality"]=Lang.Text("画质设置", "Stream settings");
        strings["UiEnterIP"]=Lang.Text("输入对方电脑的 IPv4 地址", "Remote IPv4 address");
        strings["UiHostIP"]=Lang.Text("主机 IPv4 地址", "Host IPv4 address");
        strings["UiCheckHint"]=Lang.Text("检测对方是否已开启共享", "Check if the host is sharing");
        strings["UiCheck"]=Lang.Text("检测", "Check");
        strings["UiEnterPassword"]=Lang.Text("输入对方设置的共享密码", "Enter the sharing password");
        strings["UiSharePassword"]=Lang.Text("共享密码", "Sharing password");
        strings["UiConnect"]=Lang.Text("连接桌面", "Connect");
        strings["UiFirst"]=Lang.Text("首次连接？", "First time?");
        strings["UiPair"]=Lang.Text("配对设备", "Pair device");
        strings["UiNoIP"]=Lang.Text("未找到内网地址", "No LAN address found");
        strings["UiLocalIP"]=Lang.Text("本机地址", "Local address");
        strings["UiCopy"]=Lang.Text("复制", "Copy");
        strings["UiSetPassword"]=Lang.Text("设置共享密码（可选，至少 10 位）", "Optional password (10+ characters)");
        strings["UiPasswordHelp"]=Lang.Text("设置共享密码，至少 10 位，留空仅用验证码", "Use 10 or more characters. Leave blank for PIN only.");
        strings["UiBlank"]=Lang.Text("留空仅用验证码。知道密码的人可直接控制本机。", "Leave blank for PIN only. Anyone with the password can connect.");
        strings["UiStart"]=Lang.Text("开启共享", "Start sharing");
        strings["UiRefreshIP"]=Lang.Text("刷新地址", "Refresh address");
        strings["UiMotion"]=Lang.Text("动态测试", "Motion test");
        strings["UiSource"]=Lang.Text("请求来源", "Request from");
        strings["UiEnterPin"]=Lang.Text("输入控制端显示的四位验证码", "Enter the four digits shown on the viewer");
        strings["UiPin"]=Lang.Text("四位验证码", "Four-digit PIN");
        strings["UiDeny"]=Lang.Text("拒绝", "Deny");
        strings["UiAllow"]=Lang.Text("允许控制", "Allow control");
        strings["UiEncrypted"]=Lang.Text("加密直连", "Encrypted connection");
        strings["UiStatus"]=Lang.Text("本机状态", "Device info");
        strings["UiClose"]=Lang.Text("关闭", "Close");
        strings["UiPreset"]=Lang.Text("画质预设", "Quality preset");
        strings["UiBitrate"]=Lang.Text("视频码率", "Video bitrate");
        strings["UiCodec"]=Lang.Text("视频编码", "Video codec");
        strings["UiAuto"]=Lang.Text("自动协商（推荐）", "Auto (recommended)");
        strings["UiWindowed"]=Lang.Text("窗口模式", "Windowed mode");
        strings["UiPerformance"]=Lang.Text("显示性能统计", "Show performance stats");
        strings["UiLowLatency"]=Lang.Text("低延迟优先", "Low latency");
        strings["UiLatencyHelp"]=Lang.Text("关闭垂直同步与帧平滑，可能出现画面撕裂", "Disables VSync and frame pacing. Tearing may occur.");
        strings["UiColor"]=Lang.Text("4:4:4 色度采样", "4:4:4 chroma");
        strings["UiColorHelp"]=Lang.Text("保留彩色文字细节，需要两端硬件支持。掉帧时建议关闭。", "Sharper color text. Both devices must support 4:4:4. Turn off if frames drop.");
        strings["UiScreen"]=Lang.Text("主显示器", "Primary display");
        strings["UiNetwork"]=Lang.Text("网络连接", "Network");
        strings["UiMac"]=Lang.Text("Mac 控制端请从随包磁盘映像安装 PrismViewer。Mac 共享端请安装 Sunshine，允许录屏和辅助功能。","On Mac, install PrismViewer from the included disk image to connect. To share, install Sunshine and allow screen recording and Accessibility.");
        strings["UiHostHelp"]=Lang.Text("在被控端开启共享", "Start sharing on the host");
        strings["UiHostSteps"]=Lang.Text("两台电脑接入同一局域网或可信虚拟专网。在「共享本机」中可设置密码，留空仅用验证码。点击「开启共享」，将 IPv4 地址告诉对方。", "Use a trusted LAN or VPN. Under Share, set a password or leave it blank for PIN only. Click Start sharing and give the viewer your IPv4 address.");
        strings["UiPinHelp"]=Lang.Text("用验证码配对", "Pair with a PIN");
        strings["UiPinSteps"]=Lang.Text("控制端输入 IPv4 地址，点击「配对设备」。被控端核对来源，输入控制端显示的四位验证码并允许控制。配对成功后，控制端点击「连接桌面」。", "On the viewer, enter the IPv4 address and click Pair device. Verify the request on the host, enter the PIN and allow control. Then click Connect on the viewer.");
        strings["UiPasswordTitle"]=Lang.Text("用密码直接连接", "Connect with a password");
        strings["UiPasswordSteps"]=Lang.Text("控制端选择「密码」，输入 IPv4 地址和共享密码即可连接。知道密码的人可直接控制本机。停止共享后，密码和本次授权都将失效。", "Select Password and enter the host IPv4 address and password. Anyone with the password can connect. Stopping sharing revokes all access.");
        strings["UiShortcuts"]=Lang.Text("鼠标移到远程画面顶部中央，选择屏幕 1、屏幕 2、全屏或窗口。\nCtrl + Alt + Shift + S     查看串流性能\nCtrl + Alt + Shift + Q     退出远程桌面", "Move to the top center to switch screens or display modes.\nCtrl + Alt + Shift + S     Show statistics\nCtrl + Alt + Shift + Q     Disconnect");
        strings["UiRefresh"]=Lang.Text("刷新", "Refresh");
        strings["UiDone"]=Lang.Text("完成", "Done");
        strings["UiStop"]=Lang.Text("停止共享并撤销授权", "Stop & revoke access");
        strings["UiDisplayMode"]=Lang.Text("PrismLink · 显示模式", "PrismLink · Display mode");
        strings["UiFull"]=Lang.Text("全屏", "Full screen");
        strings["UiWindow"]=Lang.Text("窗口", "Window");
        strings["UiScreenOne"]=Lang.Text("屏幕 1", "Screen 1");
        strings["UiScreenTwo"]=Lang.Text("屏幕 2", "Screen 2");
    }
}
