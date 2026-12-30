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
            if (raw is not {Length:>0 and <=5000}) throw new IOException();
            peer.Offer=JsonSerializer.Deserialize<JsonElement>(raw);
            return peer;
        }
        catch { peer.Dispose(); throw; }
    }

    public async Task Connect(JsonElement plan,CancellationToken token)
    {
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        if (plan.ValueKind!=JsonValueKind.Object) throw new InvalidDataException();
        var line=JsonSerializer.Serialize(plan);
        await process.StandardInput.WriteLineAsync(line.AsMemory(),timeout.Token);
        if (await process.StandardOutput.ReadLineAsync(timeout.Token)!="READY") throw new IOException();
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
