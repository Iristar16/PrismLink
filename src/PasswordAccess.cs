using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text.Json;

namespace PrismLink;

internal sealed class PasswordAccess : IDisposable
{
    public const int Port=48012;
    readonly TcpListener listener;
    readonly CancellationTokenSource stop=new();
    readonly SemaphoreSlim slots=new(3);
    readonly Queue<long> attempts=new();
    readonly HostApi api;
    public int ListeningPort => ((IPEndPoint)listener.LocalEndpoint).Port;
    public volatile bool Failed;
    public bool Throttled { get { lock(attempts) return Limited(); } }

    public static bool Valid(string password) =>
        password.Length is >=10 and <=64 && password.Trim().Length>=10 && !password.Any(char.IsControl);

    // Bind only to the private IPv4 selected when the owner starts sharing.
    public PasswordAccess(HostApi api, string address, string password, bool test=false)
    {
        if (!Valid(password)) throw new ArgumentException(Lang.Text("共享密码需要 10 到 64 个字符，首尾空格不计入最短长度。", "Use 10 to 64 characters excluding leading and trailing spaces."));
        if (test ? address!="127.0.0.1" : !Network.PrivateAddress(address))
            throw new ArgumentException(Lang.Text("请先选择本机内网 IPv4 地址。", "Select a local IPv4 address first."));
        this.api=api;
        listener=new TcpListener(IPAddress.Parse(address),test?0:Port);
        listener.Start(4);
        _=ListenAsync(password,test,stop.Token);
    }

    // Limit attempts over the entire share, including attempts from different IPs.
    bool Limited()
    {
        long now=Environment.TickCount64;
        while (attempts.TryPeek(out var when) && now-when>=30000) attempts.Dequeue();
        return attempts.Count>=5;
    }

    async Task ListenAsync(string password, bool test, CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested)
            {
                var socket=await listener.AcceptTcpClientAsync(token);
                var remote=((IPEndPoint)socket.Client.RemoteEndPoint!).Address;
                if (!(test?IPAddress.IsLoopback(remote):Network.PrivateAddress(remote.ToString())) ||
                    Throttled || !slots.Wait(0))
                {
                    socket.Dispose();
                    continue;
                }
                lock(attempts) attempts.Enqueue(Environment.TickCount64);
                _=Task.Run(()=>ServeAsync(socket,password,token));
            }
        }
        catch (Exception) { if (!token.IsCancellationRequested) Failed=true; }
    }

    async Task ServeAsync(TcpClient socket, string password, CancellationToken stopToken)
    {
        string? label=null;
        var sessionKey=RandomNumberGenerator.GetBytes(32);
        try
        {
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(stopToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(18));
            socket.NoDelay=true;
            var stream=socket.GetStream();
            await PasswordChannel.ServeAsync(stream,password,(request,ct)=>
            {
                label="PL-"+RandomNumberGenerator.GetHexString(32);
                return api.AuthorizePasswordAsync(request,label,sessionKey,ct);
            },timeout.Token);
            lock (attempts) attempts.Clear();
            // Only the authenticated peer can keep this temporary authorization alive.
            byte[] proof=new byte[32];
            while (!stopToken.IsCancellationRequested)
            {
                timeout.CancelAfter(TimeSpan.FromSeconds(25));
                byte[] challenge=RandomNumberGenerator.GetBytes(32);
                await stream.WriteAsync(challenge,timeout.Token);
                await stream.ReadExactlyAsync(proof,timeout.Token);
                if (!CryptographicOperations.FixedTimeEquals(proof,HMACSHA256.HashData(sessionKey,challenge))) break;
            }
        }
        catch (Exception) { /* Disconnect on malformed traffic, timeout or authentication failure. */ }
        finally
        {
            CryptographicOperations.ZeroMemory(sessionKey);
            socket.Dispose();
            if (label!=null && !stopToken.IsCancellationRequested)
            {
                using var deadline=CancellationTokenSource.CreateLinkedTokenSource(stopToken);
                deadline.CancelAfter(TimeSpan.FromSeconds(6));
                try { await api.RevokePasswordAsync(label,deadline.Token); }
                catch (Exception) { if (!stopToken.IsCancellationRequested) Failed=true; }
            }
            slots.Release();
        }
    }

    public void Dispose()
    {
        stop.Cancel();
        listener.Stop();
    }
}

internal sealed class PasswordSession : IDisposable
{
    readonly TcpClient socket=new(AddressFamily.InterNetwork);
    readonly ClientIdentity identity=new();
    byte[] sessionKey=[];
    public string State { get; private set; }="";
    public Guid HostId { get; private set; }

    public async Task OpenAsync(string ip,string password,string parent,CancellationToken token,
        int testPort=0,int streamPort=47989)
    {
        if (testPort!=0 ? ip!="127.0.0.1" : !Network.PrivateAddress(ip))
            throw new ArgumentException(Lang.Text("请输入对方的内网 IPv4 地址。", "Enter the private IPv4 address of the host."));
        if (!PasswordAccess.Valid(password)) throw new ArgumentException(Lang.Text("请输入 10 到 64 位的共享密码。", "Enter a sharing password of 10 to 64 characters."));
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            await socket.ConnectAsync(IPAddress.Parse(ip),testPort==0?PasswordAccess.Port:testPort,timeout.Token);
        }
        catch (Exception e) when (e is SocketException or OperationCanceledException)
        {
            throw new IOException(Lang.Text("无法连接密码服务。请确认对方已设置密码，并允许 TCP 48012。", "Check that the host set a password and allows TCP 48012."));
        }
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        socket.NoDelay=true;
        HostProof reply;
        try
        {
            var data=await PasswordChannel.RequestAsync(socket.GetStream(),password,identity.CreateProof(),timeout.Token);
            reply=JsonSerializer.Deserialize<HostProof>(data)??throw new InvalidDataException();
        }
        catch (Exception) { throw new IOException(Lang.Text("密码验证失败。请核对密码，连续输错后请等 30 秒再试。", "Check the password. After repeated failures, wait 30 seconds.")); }
        HostId=reply.Id;
        sessionKey=reply.SessionKey;
        State=identity.WriteState(parent,ip,reply.Id,reply.Certificate,streamPort);
    }

    public async Task MonitorAsync(CancellationToken token)
    {
        byte[] challenge=new byte[32];
        var stream=socket.GetStream();
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);
        bool first=true;
        while (!token.IsCancellationRequested)
        {
            timeout.CancelAfter(TimeSpan.FromSeconds(25));
            await stream.ReadExactlyAsync(challenge,timeout.Token);
            if (!first) await Task.Delay(TimeSpan.FromSeconds(8),token);
            await stream.WriteAsync(HMACSHA256.HashData(sessionKey,challenge),timeout.Token);
            first=false;
        }
    }

    public void Dispose()
    {
        socket.Dispose();
        CryptographicOperations.ZeroMemory(sessionKey);
        identity.Dispose();
    }
}
