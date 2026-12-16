using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace PrismLink;

internal record Profile(string Name, string Size, int Fps, int Mbps)
{
    public static readonly Profile[] All = [
        new("4K", "3840x2160", 120, 120), new("4K", "3840x2160", 60, 80),
        new("1440p", "2560x1440", 120, 70), new("1080p", "1920x1080", 60, 30)
    ];
}

internal sealed record Preferences
{
    public string Address { get; set; } = "";
    public bool English { get; set; } = !System.Globalization.CultureInfo.CurrentUICulture.Name.StartsWith("zh");
    public int Preset { get; set; }
    public int Rate { get; set; } = 120;
    public int Codec { get; set; }
    public bool Windowed { get; set; }
    public bool Stats { get; set; }
    public bool LowLatency { get; set; }
    public int ScrollPercent { get; set; } = 25;
    public bool FullColor { get; set; }
    public static readonly string[] Codecs = ["auto", "HEVC", "AV1", "H.264"];

    public string[] Command(bool pair)
    {
        if (!Network.PrivateAddress(Address)) throw new ArgumentException(Lang.Text("请填写对方的局域网或组网 IPv4 地址。", "Enter a LAN or VPN IPv4 address."));
        if (pair) return ["pair", Address];
        if (Preset is < 0 or > 3 || Codec is < 0 or > 3 || Rate is < 10 or > 250)
            throw new ArgumentException(Lang.Text("画质参数无效。", "Invalid stream settings."));
        var p = Profile.All[Preset];
        return ["stream", Address, "Desktop", "--resolution", p.Size, "--fps", p.Fps.ToString(),
            "--bitrate", (Rate * 1000).ToString(), "--video-codec", Codecs[Codec],
            "--video-decoder", "hardware", "--display-mode", Windowed ? "windowed" : "borderless",
            "--absolute-mouse", "--capture-system-keys", "fullscreen", "--keep-awake",
            LowLatency ? "--no-vsync" : "--vsync", LowLatency ? "--no-frame-pacing" : "--frame-pacing",
            Stats ? "--performance-overlay" : "--no-performance-overlay",
            FullColor ? "--yuv444" : "--no-yuv444", "--no-quit-after", "--no-hdr", "--no-game-optimization"];
    }
}

internal record LocalLink(string Name, string Ip, long Speed, int Priority)
{
    public string SpeedLabel => Speed switch {
        <= 0 => Lang.Text("速率未知", "Unknown speed"), >= 1_000_000_000 => $"{Speed / 1e9:0.##} Gbps", _ => $"{Speed / 1e6:0.#} Mbps"
    };
    public override string ToString() => $"{Ip}   ·   {Name}";
}

internal static class Network
{
    public static bool PrivateAddress(string? s)
    {
        if (!IPAddress.TryParse(s, out var ip) || ip.AddressFamily != AddressFamily.InterNetwork || ip.ToString() != s)
            return false;
        var a = ip.GetAddressBytes();
        return a[0] == 10 || a[0] == 172 && a[1] is >= 16 and <= 31 ||
               a[0] == 192 && a[1] == 168 || a[0] == 100 && a[1] is >= 64 and <= 127;
    }

    public static LocalLink[] Links()
    {
        List<LocalLink> result = [];
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up || nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
            try
            {
                var prop = nic.GetIPProperties();
                long speed = 0;
                if (OperatingSystem.IsWindows()) speed = nic.Speed;
                bool virtualNic = Regex.IsMatch(nic.Description + " " + nic.Name, @"VMware|Hyper-V|VirtualBox|TAP-|Wintun|Tunnel|vEthernet|utun|Meta", RegexOptions.IgnoreCase);
                int priority = virtualNic ? 0 : nic.NetworkInterfaceType is NetworkInterfaceType.Ethernet or NetworkInterfaceType.Wireless80211 ? 2 : 1;
                if (OperatingSystem.IsWindows() && prop.GatewayAddresses.Count > 0 && !virtualNic) priority += 2;
                foreach (var uni in prop.UnicastAddresses)
                    if (PrivateAddress(uni.Address.ToString())) result.Add(new(nic.Name, uni.Address.ToString(), speed, priority));
            }
            catch (Exception e) when (e is NetworkInformationException or PlatformNotSupportedException) { }
        }
        return result.OrderByDescending(x => x.Priority).ThenByDescending(x => x.Speed).ToArray();
    }

    public static async Task<long> ProbeAsync(string address)
    {
        if (!PrivateAddress(address) || Links().Any(x => x.Ip == address))
            throw new ArgumentException(Lang.Text("请输入另一台电脑的内网 IPv4 地址。", "Enter another computer's private IPv4 address."));
        using var http = new HttpClient(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false })
            { Timeout = TimeSpan.FromSeconds(4), MaxResponseContentBufferSize = 32768 };
        var watch = Stopwatch.StartNew();
        var info = await http.GetStringAsync($"http://{address}:47989/serverinfo?uniqueid=0123456789ABCDEF");
        watch.Stop();
        using var reader = XmlReader.Create(new StringReader(info), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit });
        var root = XElement.Load(reader);
        if (root.Element("uniqueid") is null || root.Element("appversion") is null)
            throw new IOException(Lang.Text("没有检测到兼容的共享服务。", "No compatible sharing service detected."));
        return watch.ElapsedMilliseconds;
    }
}
