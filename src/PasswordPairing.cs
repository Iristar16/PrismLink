using System.Formats.Asn1;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;

namespace PrismLink;

internal sealed record HostProof(Guid Id, byte[] Certificate, byte[] SessionKey);

// A password-authenticated client supplies only its public certificate and
// proof of possession. Sunshine's PIN protocol stays on the host's loopback.
// No manual pairing is auto-approved, including requests from the same LAN IP.
internal sealed partial class HostApi
{
    internal static bool IsInternal(PendingPair request) =>
        request.Address=="127.0.0.1" && request.Name?.StartsWith("PL-",StringComparison.Ordinal)==true;

    public async Task<byte[]> AuthorizePasswordAsync(byte[] request, string label, byte[] sessionKey, CancellationToken token)
    {
        var proof=JsonSerializer.Deserialize<ClientProof>(request);
        if (proof is not { Certificate.Length: >0 and <=2048, Secret.Length:16, Signature.Length:256 })
            throw new InvalidDataException();
        using var peer=X509CertificateLoader.LoadCertificate(proof.Certificate);
        using var publicKey=peer.GetRSAPublicKey();
        if (publicKey?.KeySize!=2048 || peer.Extensions.Count!=0 ||
            !publicKey.VerifyData(proof.Secret,proof.Signature,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1))
            throw new CryptographicException();
        using var local=X509Certificate2.CreateFromPem(await File.ReadAllTextAsync(certFile,token));
        using var http=new HttpClient(new HttpClientHandler {UseProxy=false,AllowAutoRedirect=false})
        {
            BaseAddress=new Uri($"http://127.0.0.1:{port}/"),
            MaxResponseContentBufferSize=32768
        };
        string id=RandomNumberGenerator.GetHexString(32);
        async Task<byte[]> Pair(string args, string? field)
        {
            var xml=await http.GetStringAsync($"pair?uniqueid={id}&devicename={label}&{args}",token);
            using var reader=XmlReader.Create(new StringReader(xml),new XmlReaderSettings { DtdProcessing=DtdProcessing.Prohibit });
            var root=XElement.Load(reader);
            if (root.Element("paired")?.Value!="1") throw new IOException(Lang.Text("本机串流组件未接受配对。", "The streaming engine rejected pairing."));
            if (field==null) return [];
            return Convert.FromHexString(root.Element(field)?.Value??throw new InvalidDataException());
        }

        var pin=RandomNumberGenerator.GetInt32(10000).ToString("D4");
        byte[] salt=RandomNumberGenerator.GetBytes(16);
        var pem=Encoding.ASCII.GetBytes(peer.ExportCertificatePem()+"\n");
        var first=Pair($"phrase=getservercert&salt={Convert.ToHexString(salt)}&clientcert={Convert.ToHexString(pem)}","plaincert");
        PendingPair? match=null;
        while (match==null)
        {
            if (first.IsCompleted) { await first; throw new IOException(); }
            match=(await PendingAsync(token)).SingleOrDefault(x=>IsInternal(x) && x.Name==label);
            if (match==null) await Task.Delay(65,token);
        }
        // The API holds this POST open until the final signature is accepted.
        var approval=ApproveAsync(match.Id,pin,label,token);
        if (await Task.WhenAny(approval,first)==approval && !await approval) throw new IOException();
        using var actual=X509Certificate2.CreateFromPem(Encoding.ASCII.GetString(await first));
        if (!actual.RawDataMemory.Span.SequenceEqual(local.RawDataMemory.Span)) throw new CryptographicException();

        // These AES-ECB fields and the two challenges are prescribed by GameStream.
        // The separate LAN password channel uses authenticated encryption.
        using var aes=Aes.Create();
        aes.Key=SHA256.HashData((byte[])[..salt,..Encoding.ASCII.GetBytes(pin)])[..16];
        string Encrypt(byte[] value)=>Convert.ToHexString(aes.EncryptEcb(value,PaddingMode.None));
        var challenge=RandomNumberGenerator.GetBytes(16);
        var answer=aes.DecryptEcb(await Pair("clientchallenge="+Encrypt(challenge),"challengeresponse"),PaddingMode.None);
        if (answer.Length!=48) throw new CryptographicException();
        var hash=SHA256.HashData((byte[])[..answer[32..],..Signature(peer),..proof.Secret]);
        var reply=await Pair("serverchallengeresp="+Encrypt(hash),"pairingsecret");
        using var key=local.GetRSAPublicKey();
        if (reply.Length<=16 || key==null || !key.VerifyData(reply[..16],reply[16..],HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1))
            throw new CryptographicException();
        var expected=SHA256.HashData((byte[])[..challenge,..Signature(local),..reply[..16]]);
        if (!CryptographicOperations.FixedTimeEquals(expected,answer.AsSpan(0,32))) throw new CryptographicException();
        await Pair("clientpairingsecret="+Convert.ToHexString((byte[])[..proof.Secret,..proof.Signature]),null);
        if (!await approval) throw new IOException(Lang.Text("本机串流组件未完成授权。", "The streaming engine did not grant access."));
        return JsonSerializer.SerializeToUtf8Bytes(new HostProof(hostId,local.RawData,sessionKey));
    }

    static byte[] Signature(X509Certificate2 cert)
    {
        var fields=new AsnReader(cert.RawDataMemory,AsnEncodingRules.DER).ReadSequence();
        fields.ReadEncodedValue(); // tbsCertificate
        fields.ReadEncodedValue(); // signatureAlgorithm
        return fields.ReadBitString(out _);
    }

    public async Task RevokePasswordAsync(string label, CancellationToken token)
    {
        var list=await client.GetFromJsonAsync<JsonElement>("clients/list",token);
        foreach (var entry in list.GetProperty("named_certs").EnumerateArray())
        {
            if (entry.GetProperty("name").GetString()!=label) continue;
            string uuid=entry.GetProperty("uuid").GetString()??throw new InvalidDataException();
            if (!await AnswerAsync(HttpMethod.Post,JsonSerializer.Serialize(new { uuid,enabled=false }),"clients/update",token) ||
                !await AnswerAsync(HttpMethod.Post,JsonSerializer.Serialize(new { uuid }),"clients/unpair",token))
                throw new IOException(Lang.Text("撤销密码连接失败。", "Could not revoke password access."));
        }
    }
}
