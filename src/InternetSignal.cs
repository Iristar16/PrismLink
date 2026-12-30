using System.Net.WebSockets;
using System.Reflection;
using System.Text;

namespace PrismLink;

internal sealed record InternetOptions(Uri Endpoint, string? TestPeer = null)
{
    public static InternetOptions Production()
    {
        var url = typeof(InternetOptions).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key=="PairingEndpoint")?.Value;
        if (!Uri.TryCreate(url,UriKind.Absolute,out var endpoint) || endpoint.Scheme != "wss" ||
            endpoint.AbsolutePath != "/v1" || endpoint.UserInfo.Length!=0 || endpoint.Query.Length!=0)
            throw new IOException(Lang.Text("此版本尚未配置外网配对服务。","The pairing service is not configured in this build."));
        return new(endpoint);
    }

    public static string Normalize(string? code) => (code??"").Replace(" ","").Replace("-","");
    public static bool Valid(string code) => code.Length == 12 && code.All(char.IsAsciiDigit);
}

// Bridges the existing bounded J-PAKE frames to a hibernating Worker. Only
// the four authentication rounds use this socket, no desktop traffic.
internal sealed class InternetSignal : Stream
{
    readonly ClientWebSocket socket = new();
    readonly byte[] buffer = new byte[8228];
    int offset, remaining;
    public static async Task<InternetSignal> Open(InternetOptions opts, bool host, string code, CancellationToken token)
    {
        if (!InternetOptions.Valid(code) || !(opts.Endpoint.Scheme=="wss" ||
            (opts.Endpoint.Scheme=="ws" && opts.Endpoint.IsLoopback))) throw new ArgumentException(nameof(code));
        var s = new InternetSignal();
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            var o = s.socket.Options;
            o.Proxy = null;
            o.KeepAliveInterval = TimeSpan.FromSeconds(25);
            o.KeepAliveTimeout = TimeSpan.FromSeconds(12);
            o.SetRequestHeader("X-Prism-Device",code);
            o.SetRequestHeader("X-Prism-Role",host ? "host" : "viewer");
            await s.socket.ConnectAsync(opts.Endpoint,timeout.Token);
            await s.Expect(host ? "READY" : "START",timeout.Token);
            return s;
        }
        catch { s.Dispose(); throw; }
    }

    public async Task Expect(string message,CancellationToken token)
    {
        var n = await Receive(WebSocketMessageType.Text,token);
        if (!buffer.AsSpan(0,n).SequenceEqual(Encoding.ASCII.GetBytes(message))) throw new InvalidDataException();
    }

    async Task<int> Receive(WebSocketMessageType type, CancellationToken token)
    {
        int length=0;
        while (true)
        {
            var r=await socket.ReceiveAsync(buffer.AsMemory(length),token);
            if (r.MessageType!=type || r.Count==0) throw new EndOfStreamException();
            length+=r.Count;
            if (r.EndOfMessage) return length;
            if (length>=buffer.Length) throw new InvalidDataException();
        }
    }
    public override async ValueTask<int> ReadAsync(Memory<byte> dest, CancellationToken token=default)
    {
        if (remaining==0)
        {
            remaining=await Receive(WebSocketMessageType.Binary, token);
            offset=0;
        }
        int n=Math.Min(dest.Length,remaining);
        buffer.AsMemory(offset,n).CopyTo(dest);
        remaining-=n;
        offset+=n;
        return n;
    }
    public override ValueTask WriteAsync(ReadOnlyMemory<byte> b, CancellationToken token=default) =>
        socket.SendAsync(b,WebSocketMessageType.Binary,true,token);

    protected override void Dispose(bool disposing) { if (disposing) socket.Dispose(); base.Dispose(disposing); }
    public override bool CanRead=>true;
    public override bool CanWrite=>true;
    public override bool CanSeek=>false;
    public override void Flush(){}
    public override Task FlushAsync(CancellationToken token)=>Task.CompletedTask;
    public override int Read(byte[] b,int offset,int count)=>throw new NotSupportedException();
    public override void Write(byte[] b,int offset,int count)=>throw new NotSupportedException();
    public override long Seek(long offset,SeekOrigin origin)=>throw new NotSupportedException();
    public override long Position{get=>throw new NotSupportedException();set=>throw new NotSupportedException();}
    public override long Length=>throw new NotSupportedException();
    public override void SetLength(long value)=>throw new NotSupportedException();
}
