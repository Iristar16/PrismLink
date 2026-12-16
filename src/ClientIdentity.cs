using System.Buffers.Text;
using System.Net;
using System.Net.Sockets;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Principal;
using System.Text;
using System.Text.Json;

namespace PrismLink;

internal sealed record ClientProof(byte[] Certificate, byte[] Secret, byte[] Signature);

// A password connection has a fresh identity, separate from manual PIN pairings.
internal sealed class ClientIdentity : IDisposable
{
    readonly RSA key = RSA.Create(2048);
    string? state;
    public X509Certificate2 Certificate { get; }

    public ClientIdentity()
    {
        var request = new CertificateRequest("CN=NVIDIA GameStream Client", key,
            HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var start = DateTimeOffset.UtcNow.AddMinutes(-1);
        Certificate = request.CreateSelfSigned(start, start.AddDays(1));
    }

    public byte[] CreateProof()
    {
        var secret = RandomNumberGenerator.GetBytes(16);
        var signature = key.SignData(secret, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return JsonSerializer.SerializeToUtf8Bytes(new ClientProof(Certificate.RawData, secret, signature));
    }

    public string WriteState(string parent, string address, Guid hostId, byte[] hostCertificate, int port = 47989)
    {
        if (!IPAddress.TryParse(address, out var ip) || ip.AddressFamily != AddressFamily.InterNetwork ||
            ip.ToString() != address) throw new ArgumentException("IPv4", nameof(address));
        if (port is < 1 or > 65535) throw new ArgumentOutOfRangeException(nameof(port));
        if (state != null) throw new InvalidOperationException();
        var clientDer = Certificate.RawData;
        using var server = X509CertificateLoader.LoadCertificate(hostCertificate);
        string path = Path.Combine(Directory.CreateDirectory(parent).FullName, Guid.NewGuid().ToString("N"));
        if (Path.Exists(path)) throw new IOException();
        if (OperatingSystem.IsWindows())
        {
            using var user = WindowsIdentity.GetCurrent();
            var acl = new DirectorySecurity();
            acl.SetAccessRuleProtection(true, false);
            acl.AddAccessRule(new FileSystemAccessRule(user.User!, FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None, AccessControlType.Allow));
            acl.CreateDirectory(path);
        }
        else Directory.CreateDirectory(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        state = path;

        // Moonlight 6.2 uses QSettings in the current directory in portable mode.
        // Qt on Darwin prefers the organization domain over the organization name.
        File.WriteAllText(Path.Combine(path, "portable.dat"), "");
        var organization = OperatingSystem.IsMacOS() ? "moonlight-stream.com" : "Moonlight Game Streaming Project";
        var folder = Directory.CreateDirectory(Path.Combine(path, organization));
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, BufferSize = 0 };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        using var ini = new FileStream(Path.Combine(folder.FullName, "Moonlight.ini"), options);
        ini.Write(Encoding.ASCII.GetBytes($"[General]\nuniqueid={RandomNumberGenerator.GetHexString(16, true)}\n"));
        WritePem(ini, "certificate", "CERTIFICATE", clientDer);
        var privateKey = key.ExportPkcs8PrivateKey();
        try { WritePem(ini, "key", "PRIVATE KEY", privateKey); }
        finally { CryptographicOperations.ZeroMemory(privateKey); }
        ini.Write(Encoding.ASCII.GetBytes($"""

            [hosts]
            size=1
            1\hostname=PrismLink
            1\uuid={hostId:D}
            1\manualaddress={address}
            1\manualport={port}
            1\nvidiasw=false

            """));
        WritePem(ini, @"1\srvcert", "CERTIFICATE", server.RawData);
        return path;
    }

    // QSettings encodes PEM bytes as a quoted @ByteArray with literal \n escapes.
    // Encode one PEM line at a time so no immutable string contains the private key.
    static void WritePem(Stream ini, string field, string label, ReadOnlySpan<byte> der)
    {
        ini.Write(Encoding.ASCII.GetBytes($"{field}=\"@ByteArray(-----BEGIN {label}-----\\n"));
        Span<byte> line = stackalloc byte[64];
        try
        {
            while (!der.IsEmpty)
            {
                Base64.EncodeToUtf8(der[..Math.Min(48, der.Length)], line, out int consumed, out int written);
                ini.Write(line[..written]);
                ini.Write("\\n"u8);
                der = der[consumed..];
            }
        }
        finally { CryptographicOperations.ZeroMemory(line); }
        ini.Write(Encoding.ASCII.GetBytes($"-----END {label}-----\\n)\"\n"));
    }

    public void Dispose()
    {
        Certificate.Dispose();
        key.Dispose();
        if (Interlocked.Exchange(ref state, null) is not string path) return;
        try { Directory.Delete(path, recursive: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
