using System.Security.Cryptography;
using System.Text.Json;

namespace PrismLink;

internal enum InternetStage { Registering, Ready, Checking, Direct, RetryingDirect, Connected, Retry, Limited, Failed }
internal record InternetRequest(string Device,string Otp,JsonElement Offer,byte[] Proof);
internal record InternetReply(JsonElement Offer,HostProof Proof);

internal sealed class InternetAccess : IDisposable
{
    readonly CancellationTokenSource stop = new();
    readonly HostApi api;
    readonly InternetOptions options;
    readonly InternetAuthenticator authenticator;
    readonly Queue<long> attempts = new();
    readonly Task loop;
    public volatile string? LastIssue;
    public volatile InternetStage Stage = InternetStage.Registering;
    public string Code { get; } = string.Concat(Enumerable.Range(0,3).Select(_=>
        RandomNumberGenerator.GetInt32(10000).ToString("D4",System.Globalization.CultureInfo.InvariantCulture)));

    public InternetAccess(HostApi api,InternetOptions options,InternetAuthenticator authenticator,string password)
    {
        if (!PasswordAccess.Valid(password)||!authenticator.Bound) throw new ArgumentException();
        this.api=api;
        this.options=options;
        this.authenticator=authenticator;
        loop=Task.Run(()=>Run(password,stop.Token));
    }

    async Task Run(string password,CancellationToken token)
    {
        int failures=0;
        try
        {
            while(!token.IsCancellationRequested)
            {
                while (attempts.TryPeek(out var then) && Environment.TickCount64-then>=60000) attempts.Dequeue();
                if (attempts.Count>=5)
                {
                    Stage=InternetStage.Limited;
                    await Task.Delay(1000,token);
                    continue;
                }
                try
                {
                    using var signal=await InternetSignal.Open(options,true,Code,token);
                    Stage=InternetStage.Ready;
                    failures=0;
                    await signal.Expect("START",token);
                    attempts.Enqueue(Environment.TickCount64);
                    await Serve(signal,password,token);
                }
                catch (Exception) when (!token.IsCancellationRequested && Stage!=InternetStage.Failed)
                {
                    Stage=InternetStage.Retry;
                    failures++;
                }
                if (Stage==InternetStage.Failed || failures>=6) break;
                if (failures!=0) await Task.Delay(Math.Min(30000,750*(1<<Math.Min(5,failures-1))),token);
                Stage=InternetStage.Registering;
            }
        }
        catch(Exception) { }
        finally { if(!token.IsCancellationRequested) Stage=InternetStage.Failed; }
    }

    async Task Serve(InternetSignal signal,string password,CancellationToken token)
    {
        LastIssue=null;
        Stage=InternetStage.Checking;
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(40));
        string? label=null;
        var nonce=RandomNumberGenerator.GetBytes(32);
        InternetPeer? peer=null;
        JsonElement remote=default;
        try
        {
            await PasswordChannel.ServeAsync(signal,password,async (bytes,ct)=>
            {
                var req=JsonSerializer.Deserialize<InternetRequest>(bytes)??throw new InvalidDataException();
                if (req.Device!=Code || !authenticator.Consume(req.Otp)) return "null"u8.ToArray();
                remote=req.Offer;
                peer=await InternetPeer.Prepare(options,true,ct);
                label="PL-"+RandomNumberGenerator.GetHexString(32);
                var proof=await api.AuthorizePasswordAsync(req.Proof,label,nonce,ct);
                var info=JsonSerializer.Deserialize<HostProof>(proof)??throw new InvalidDataException();
                return JsonSerializer.SerializeToUtf8Bytes(new InternetReply(peer.Offer,info));
            },deadline.Token);
            if(peer==null) return;
            Stage=InternetStage.Direct;
            await peer.Connect(remote,token,()=>Stage=InternetStage.RetryingDirect);
            signal.Dispose();
            attempts.Clear();
            Stage=InternetStage.Connected;
            await peer.Ended.WaitAsync(token);
        }
        catch(DirectFailure ex) { LastIssue=ex.Message; throw; }
        finally
        {
            peer?.Dispose();
            CryptographicOperations.ZeroMemory(nonce);
            if (label!=null && !token.IsCancellationRequested)
            {
                using var revoke=new CancellationTokenSource(TimeSpan.FromSeconds(6));
                try { await api.RevokePasswordAsync(label,revoke.Token); }
                catch { Stage=InternetStage.Failed; }
            }
        }
    }

    public void Dispose()
    {
        stop.Cancel();
        try { loop.Wait(1500); } catch (AggregateException) {}
        authenticator.Dispose();
    }
}

internal sealed class InternetSession : IDisposable
{
    readonly ClientIdentity identity = new();
    InternetPeer? peer;
    public string State { get; private set; }="";
    public Guid HostId { get; private set; }
    public Task Ended=>peer?.Ended??Task.CompletedTask;

    public async Task Open(InternetOptions options,string code,string password,string otp,string parent,
        Action<InternetStage> progress,CancellationToken token)
    {
        if (!InternetOptions.Valid(code)||!PasswordAccess.Valid(password)||!InternetAuthenticator.Format(otp))
            throw new ArgumentException(Lang.Text("请核对设备码、密码和六位动态码。","Check the device code, password and six-digit code."));
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(60));
        var ct=deadline.Token;
        var error=Lang.Text("无法找到设备。请核对设备码，确认对方已开启外网共享且未被占用。","Device unavailable. Check the code and make sure Internet sharing is on and idle.");
        try
        {
            using var signal=await InternetSignal.Open(options,false,code,ct);
            progress(InternetStage.Checking);
            error=Lang.Text("无法准备直连，请检查网络和直连组件。","Cannot prepare a direct link. Check your network and PrismPeer.");
            peer=await InternetPeer.Prepare(options,false,ct);
            var request=new InternetRequest(code,otp,peer.Offer,identity.CreateProof());
            error=Lang.Text("验证失败，请核对密码并使用新的动态码。多次失败请等一分钟。","Check the password and use a fresh code. Wait one minute after repeated failures.");
            var bytes=await PasswordChannel.RequestAsync(signal,password,JsonSerializer.SerializeToUtf8Bytes(request),ct);
            var reply=JsonSerializer.Deserialize<InternetReply>(bytes)??throw new InvalidDataException();
            signal.Dispose();
            progress(InternetStage.Direct);
            error=Lang.Text("无法建立 P2P 直连。请检查 UDP 网络和本机串流端口，未启用中继。","P2P failed. Check UDP connectivity and local streaming ports. Relay is off.");
            await peer.Connect(reply.Offer,ct,()=>progress(InternetStage.RetryingDirect));
            HostId=reply.Proof.Id;
            bool test=options.TestPeer!=null;
            State=identity.WriteState(parent,test?"127.0.0.2":"127.0.0.1",HostId,reply.Proof.Certificate,test?45989:47989);
        }
        catch (Exception ex) when (!token.IsCancellationRequested)
        {
            Dispose();
            if (ex is DirectFailure) throw;
            if (ex is System.Net.WebSockets.WebSocketException ws &&
                ws.InnerException is HttpRequestException { StatusCode:null })
                error=Lang.Text("无法连接配对服务。请检查网络和配对域名的分流规则。","Pairing service unreachable. Check the network and domain routing.");
            throw new IOException(error,ex);
        }
    }

    public void Dispose()
    {
        peer?.Dispose();
        identity.Dispose();
    }
}
