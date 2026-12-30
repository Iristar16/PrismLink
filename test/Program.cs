using PrismLink;
using System.Diagnostics;
using System.IO.Compression;
using System.Net.NetworkInformation;
using System.Security.Cryptography;

void Check(bool ok, string what)
{
    if (!ok) throw new Exception(what);
    Console.WriteLine("PASS " + what);
}
InternetChecks.Unit();
if (args.Contains("--internet"))
{
    await InternetChecks.Run(args.Contains("--stream"),args.Contains("--live-signal"),args.Contains("--4k"));
    return;
}
await DirectChecks.Run(args.Length==2 && args[0]=="--direct-fixture" ? args[1] : null);
if(args.Contains("--direct-fixture")) return;
var p = new Preferences { Address = "192.168.1.9" };
Check(p.Command(true).SequenceEqual(["pair", "192.168.1.9"]), "pairing without PIN in arguments");
Check(string.Join(' ', p.Command(false)).Contains("Desktop --resolution 3840x2160 --fps 120 --bitrate 120000 --video-codec auto --video-decoder hardware"), "4K120 / hardware / 120Mbps");
Check(string.Join(' ',p.Command(false)).Contains("--display-mode borderless"),"toolbar-compatible fullscreen");
Check(string.Join(' ',(p with {Windowed=true}).Command(false)).Contains("--display-mode windowed"),"windowed startup");
Check(new[] {"8.8.8.8","127.0.0.1"," --help", "10.0.0.1;foo","10.1","100.128.1.1","2001:db8::2"}.All(x => !Network.PrivateAddress(x)), "reject invalid and public targets");
Check(new[] {"10.0.0.1","192.168.1.1","172.31.5.222","100.64.1.2"}.All(Network.PrivateAddress), "LAN / CGNAT");
Check(Network.Links().All(l => Network.PrivateAddress(l.Ip)), "local addresses");
var markers=Directory.CreateTempSubdirectory("PrismLink-viewer-");
try
{
    var start=new ProcessStartInfo { WorkingDirectory=markers.FullName };
    Engines.ConfigureMacViewer(start,p.ScrollPercent);
    Check(start.Environment["PRISM_SCROLL"]=="25" && start.Environment["PRISM_LANG"]==(Lang.English?"en":"zh"),"Mac viewer speed and language");
    foreach(var key in new[]{"PRISM_PANEL_READY","PRISM_SCROLL_READY"})
    {
        var marker=Path.Combine(markers.FullName,key);
        Check(start.Environment[key]==marker,"session marker "+key);
        File.WriteAllText(marker,"");
    }
    Engines.ConfigureMacViewer(start,10);
    Check(start.Environment["PRISM_SCROLL"]=="10" && !markers.EnumerateFiles().Any(),"reconnect resets viewer state");
}
finally { markers.Delete(true); }
await PasswordChannelChecks.RunAsync();
Check(!PasswordAccess.Valid("1234") && !PasswordAccess.Valid(new string(' ',20)) && PasswordAccess.Valid("测试密码ABC123"),"password bounds");
if(args.Contains("--password-loopback")) await AccessChecks.RunAsync();
if (!args.Contains("--loopback")) return;

string dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "PrismLink-test-"+Guid.NewGuid().ToString("N"))).FullName;
Console.WriteLine("Test data " + dir);
try
{
    ZipFile.ExtractToDirectory("cache/sunshine.zip", dir);
    ZipFile.ExtractToDirectory("cache/moonlight.zip", dir+"/client");
    string host = dir + "/Sunshine/sunshine.exe", client = dir+"/client/Moonlight.exe", state = dir+"/user";
    async Task<HostStatus> Wait(SharedDesktop h, Func<HostStatus, bool> ready)
    {
        var timer = Stopwatch.StartNew();
        while(true)
        {
            if (h.Process.HasExited) throw new Exception("Sunshine exited: "+h.Process.ExitCode);
            await Task.Delay(350);
            try
            {
                var status = await h.Api.StatusAsync();
                if (ready(status)) return status;
                if (timer.Elapsed.TotalSeconds > 20) throw new TimeoutException("Host waiting for pairing");
            }
            catch (HttpRequestException e) when (e.StatusCode == null && timer.Elapsed.TotalSeconds < 20) {}
        }
    }
    void LocalOnly()
    {
        var listening = IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Where(x => x.Port is 47984 or 47989 or 47990 or 48010).ToArray();
        Check(listening.Length >= 3 && listening.All(x => x.Address.ToString() == "127.0.0.1"), "loopback only");
    }
    using (var h = new SharedDesktop(host, true))
    {
        Check((await Wait(h,_=>true)).Trusted == 0, "pinned API / initially unpaired");
        LocalOnly();
        Check(!await h.Api.ApproveAsync("bad", "9abc"), "reject malformed request");
        if (args.Contains("--reject"))
        {
            using var trial=Engines.StartClient(client,dir+"/trial",["pair","127.0.0.1"]);
            try
            {
                var request=(await Wait(h,s=>s.Pending.Length>0)).Pending.Single();
                Check(await h.Api.DeclineAsync(request.Id), "decline a real request");
                Check((await Wait(h,s=>s.Pending.Length==0)).Trusted==0, "denied device remains untrusted");
            }
            finally { if (!trial.HasExited) {trial.Kill(); trial.WaitForExit();} }
        }
        var code = RandomNumberGenerator.GetInt32(10000).ToString("D4");
        using (var proc = Engines.StartClient(client, state, ["pair","127.0.0.1","--pin",code]))
        {
            try
            {
                var pending = (await Wait(h,s=>s.Pending.Length>0)).Pending.Single();
                Check(pending.Address.Contains("127.0.0.1"), "pending address");
                Check(await h.Api.ApproveAsync(pending.Id,code), "confirmed real client PIN");
                Check((await Wait(h,s=>s.Trusted==1)).Pending.Length==0, "pair complete");
                await Task.Delay(700);
            }
            finally { if (!proc.HasExited) {proc.Kill(); proc.WaitForExit();} }
        }
        if (args.Contains("--stream"))
        {
            p.Windowed = true;
            if (args.Contains("--1440")) {p.Preset=2; p.Rate=70;}
            var cmd = p.Command(false);
            cmd[1] = "127.0.0.1";
            using var player = Engines.StartClient(client,state,cmd);
            try
            {
                await Task.Delay(18000);
                using var stream = new FileStream(dir+"/Sunshine/config/sunshine.log", FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using var reader = new StreamReader(stream);
                var serverLog = reader.ReadToEnd();
                Check(!player.HasExited && serverLog.Contains("CLIENT CONNECTED"), "real Desktop stream");
                Check(serverLog.Contains("Video encryption enabled"), "video encryption enabled");
                Check((await h.Api.StatusAsync()).Streaming, "live sharing indicator");
            }
            finally
            {
                if (!player.HasExited && (!player.CloseMainWindow() || !player.WaitForExit(2500))) player.Kill();
                player.WaitForExit();
            }
        }
    }
    Check(!File.Exists(dir+"/Sunshine/config/prismlink-session.json"), "session trust cleared on stop");
    using(var h = new SharedDesktop(host, true))
        Check((await Wait(h,_=>true)).Trusted==0, "no authorization after restart");
    Check(!IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(x => x.Port is 47989 or 47990), "host sockets closed");
}
finally
{
    foreach(var logfile in Directory.EnumerateFiles(dir, "*.log", SearchOption.AllDirectories))
        foreach(var line in File.ReadLines(logfile))
            if(System.Text.RegularExpressions.Regex.IsMatch(line, @"(?i)fatal|failed to find|unrecognized|^Video stream:|frame rate|Video bitrate:|Video encryption|found .*encoder|CLIENT CONNECT|CLIENT DISCONNECT|rendering frame|hardware decoder|desktop resolution|refresh rate|stream.*fps|video format|unknown option"))
                Console.WriteLine(line);
    Directory.Delete(dir, true);
}
