using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using Org.BouncyCastle.Crypto;

namespace PrismLink;

internal static class PasswordChannelChecks
{
    // Modify only the last byte of an encrypted application frame, after PAKE.
    sealed class CorruptingStream(Socket socket) : NetworkStream(socket)
    {
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken token = default)
        {
            if (buffer.Span[5] != 4) return base.WriteAsync(buffer, token);
            var bytes = buffer.ToArray();
            bytes[^1] ^= 1;
            return base.WriteAsync(bytes, token);
        }
    }

    static void Check(bool ok, string what)
    {
        if (!ok) throw new Exception(what);
        Console.WriteLine("PASS password channel / " + what);
    }

    enum Case { Success, WrongPassword, BadRequest, BadResponse, Interrupted, Cancelled }

    public static async Task RunAsync()
    {
        foreach (var test in Enum.GetValues<Case>()) await Run(test);
        await RejectMalformed();
    }

    static async Task RejectMalformed()
    {
        var password = RandomNumberGenerator.GetHexString(20);
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        byte[][] frames = [
            [.."PLP2"u8, 0, 1, 6, 64], // unknown version
            [.."PLP1"u8, 1, 1, 6, 64], // reflected server frame
            [.."PLP1"u8, 0, 3, 0, 32], // out of order
            [.."PLP1"u8, 0, 1, 255, 255], // oversized
            [.."PLP1"u8, 0, 1, 6, 64, ..new byte[1600]] // zero group element
        ];
        foreach (var frame in frames)
        {
            using var input = new MemoryStream(frame, writable:false);
            try
            {
                await PasswordChannel.ServeAsync(input, password, (_,_) => throw new Exception("Unexpected callback"), stop.Token);
                throw new Exception("Unexpected accepted frame");
            }
            catch (InvalidDataException) {}
        }
        Console.WriteLine("PASS password channel / reject malformed frames");
    }

    static async Task Run(Case test)
    {
        string password = "测试" + RandomNumberGenerator.GetHexString(20);
        byte[] request = RandomNumberGenerator.GetBytes(8192);
        byte[] response = RandomNumberGenerator.GetBytes(1);
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var token = stop.Token;
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start(1);
        using var client = new TcpClient();
        await client.ConnectAsync((IPEndPoint)listener.LocalEndpoint, token);
        using var host = await listener.AcceptTcpClientAsync(token);
        listener.Stop();
        int calls = 0;
        async Task Serve()
        {
            using NetworkStream stream = test == Case.BadResponse ? new CorruptingStream(host.Client) : host.GetStream();
            try
            {
                await PasswordChannel.ServeAsync(stream, password, (bytes, _) =>
                {
                    calls++;
                    if (!bytes.SequenceEqual(request)) throw new Exception("Unexpected request");
                    return Task.FromResult(response);
                }, token);
            }
            finally { host.Close(); }
        }
        var server = Serve();
        using NetworkStream transport = test == Case.BadRequest ? new CorruptingStream(client.Client) : client.GetStream();
        if (test is Case.Interrupted or Case.Cancelled)
        {
            await transport.WriteAsync("PLP1"u8.ToArray(), token);
            if (test == Case.Interrupted) client.Close();
            else stop.Cancel();
            try { await server; }
            catch (EndOfStreamException) when (test == Case.Interrupted) {}
            catch (OperationCanceledException) when (test == Case.Cancelled) {}
            Check((server.IsFaulted || server.IsCanceled) && calls == 0, test.ToString());
            return;
        }
        var requester = PasswordChannel.RequestAsync(transport, test == Case.WrongPassword ? password+"!" : password, request, token);
        try { await Task.WhenAll(server, requester); }
        catch (Exception) when (test != Case.Success && !token.IsCancellationRequested) {}
        Check(test switch
        {
            Case.Success => calls == 1 && requester.Result.SequenceEqual(response),
            Case.WrongPassword => calls == 0 && requester.IsFaulted && server.Exception?.InnerException is CryptoException,
            Case.BadRequest => calls == 0 && requester.IsFaulted && server.Exception?.InnerException is AuthenticationTagMismatchException,
            Case.BadResponse => calls == 1 && server.IsCompletedSuccessfully && requester.Exception?.InnerException is AuthenticationTagMismatchException,
            _ => false
        }, test.ToString());
    }
}
