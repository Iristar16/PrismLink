using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;

namespace PrismLink;

// Exactly one helper per attempt. Its only control channel is the inherited
// pipe. EOF terminates it, including when PrismLink crashes.
internal sealed class InternetPeer : IDisposable
{
    readonly Process process;
    int disposed;
    public JsonElement Offer { get; private set; }
    public Task Ended { get; }

    static string Locate()
    {
        if (OperatingSystem.IsMacOS()) return Path.Combine(AppContext.BaseDirectory,"PrismPeer");
        using var input = typeof(InternetPeer).Assembly.GetManifestResourceStream("PrismPeer.exe") ??
            throw new FileNotFoundException(Lang.Text("此版本缺少直连组件。","The direct connection component is missing."));
        string hash=Convert.ToHexString(SHA256.HashData(input));
        var folder=Directory.CreateDirectory(Path.Combine(Engines.Home,"Engines","Peer-"+hash[..16])).FullName;
        string path=Path.Combine(folder,"PrismPeer.exe");
        if (File.Exists(path))
        {
            using var file=File.OpenRead(path);
            if (Convert.ToHexString(SHA256.HashData(file))==hash) return path;
            throw new InvalidDataException();
        }
        input.Position=0;
        var temp=path+"."+Guid.NewGuid().ToString("N");
        try
        {
            using (var output=File.Create(temp)) input.CopyTo(output);
            File.Move(temp,path);
        }
        finally { File.Delete(temp); }
        return path;
    }

    InternetPeer(InternetOptions options,bool host)
    {
        var info=new ProcessStartInfo(options.TestPeer??Locate())
        {
            RedirectStandardInput=true, RedirectStandardOutput=true, RedirectStandardError=true,
            UseShellExecute=false, CreateNoWindow=true, ArgumentList={host?"host":"viewer"}
        };
        process=Process.Start(info)??throw new IOException();
        process.BeginErrorReadLine();
        Ended=process.WaitForExitAsync();
    }

    public static async Task<InternetPeer> Prepare(InternetOptions opts,bool host,CancellationToken token)
    {
        var peer=new InternetPeer(opts,host);
        try
        {
            using var gather=CancellationTokenSource.CreateLinkedTokenSource(token);
            gather.CancelAfter(TimeSpan.FromSeconds(11));
            var raw=await peer.process.StandardOutput.ReadLineAsync(gather.Token);
            if (raw=="ERROR GATHER") throw new DirectFailure(raw);
            if (raw is not {Length:>0 and <=5000}) throw new IOException();
            peer.Offer=JsonSerializer.Deserialize<JsonElement>(raw);
            return peer;
        }
        catch { peer.Dispose(); throw; }
    }

    public async Task Connect(JsonElement plan,CancellationToken token,Action? retrying=null)
    {
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(28));
        if (plan.ValueKind!=JsonValueKind.Object) throw new InvalidDataException();
        var line=JsonSerializer.Serialize(plan);
        await process.StandardInput.WriteLineAsync(line.AsMemory(),timeout.Token);
        var result=await process.StandardOutput.ReadLineAsync(timeout.Token);
        if (result=="RETRY")
        {
            retrying?.Invoke();
            result=await process.StandardOutput.ReadLineAsync(timeout.Token);
        }
        if (result!="READY") throw new DirectFailure(result);
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed,1)!=0) return;
        try
        {
            try { process.StandardInput.Close(); } catch (IOException) {}
            if (!process.WaitForExit(800)) { process.Kill(); process.WaitForExit(1200); }
        }
        catch(InvalidOperationException){}
        finally { process.Dispose(); }
    }
}

// Only map known helper events. Never display raw peer data or credentials.
internal sealed class DirectFailure(string? code) : IOException(Describe(code))
{
    static string Describe(string? code) => code switch
    {
        "ERROR GATHER"=>Lang.Text("未找到可用网卡，请检查网络和虚拟网卡。","No usable network interface. Check network and tunnel settings."),
        "ERROR LOCAL"=>Lang.Text("本机未获取公网候选地址。请检查 STUN、UDP 和虚拟网卡。","No public candidate here. Check STUN, UDP and tunnel settings."),
        "ERROR REMOTE"=>Lang.Text("对端未提供公网候选地址。请检查对端 STUN 和 UDP。","No public candidate from the peer. Check its STUN and UDP access."),
        "ERROR VARIABLE"=>Lang.Text("检测到公网端口随目标变化。请换一侧网络再试，未启用中继。","UDP mapping varies by destination. Try another network. Relay is off."),
        "ERROR EGRESS"=>Lang.Text("检测到不同的公网出口。请检查两端的分流规则。","Different public exits detected. Check routing rules on both devices."),
        "ERROR STABLE"=>Lang.Text("两端端口映射稳定，但 UDP 未连通。请检查防火墙或网络策略。","Mappings look stable, but UDP failed. Check firewall and network policies."),
        "ERROR UDP"=>Lang.Text("UDP 打洞超时。请检查两端网络和防火墙，未启用中继。","UDP checks timed out. Check both networks and firewalls. Relay is off."),
        "ERROR TLS"=>Lang.Text("UDP 已连通，加密握手失败。请检查两端时间和网络。","UDP connected but the secure handshake failed. Check clocks and network."),
        "ERROR OFFER"=>Lang.Text("对端直连信息不可用。请更新两端并重新连接。","Peer connection details unavailable. Update both apps and reconnect."),
        "ERROR PORT"=>Lang.Text("本机无法绑定串流端口。请检查是否已有共享或串流。","Cannot bind local ports. Check for another share or stream."),
        _=>Lang.Text("直连组件提前退出。请检查安装是否完整。","The connection helper stopped. Verify the installation.")
    };
}
