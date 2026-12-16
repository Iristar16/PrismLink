using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Org.BouncyCastle.Crypto.Agreement.JPake;
using Org.BouncyCastle.Math;

namespace PrismLink;

// One request and response per connection. The caller owns the stream and
// closes it on success or failure. No reusable tokens or password verifiers.
internal static class PasswordChannel
{
    const string Client = "PrismLink/password/v1/client";
    const string Server = "PrismLink/password/v1/server";
    const int P = 384, Q = 32; // NIST_3072 group element and scalar widths.
    const int Nonce = 12, Tag = 16, MaxData = 8192;
    static readonly JPakePrimeOrderGroup Group = JPakePrimeOrderGroups.NIST_3072;

    public static async Task<byte[]> RequestAsync(Stream stream, string password, byte[] outgoing, CancellationToken token)
    {
        CheckSize(outgoing.Length);
        var secret = await Authenticate(stream, false, password, token);
        try
        {
            await Send(stream, false, 4, Seal(secret, Client, outgoing), token);
            return Open(secret, Server, await Receive(stream, true, 4, token));
        }
        finally { CryptographicOperations.ZeroMemory(secret); }
    }

    public static async Task ServeAsync(Stream stream, string password,
        Func<byte[], CancellationToken, Task<byte[]>> reply, CancellationToken token)
    {
        var secret = await Authenticate(stream, true, password, token);
        try
        {
            var request = Open(secret, Client, await Receive(stream, false, 4, token));
            token.ThrowIfCancellationRequested();
            var response = await reply(request, token);
            CheckSize(response.Length);
            await Send(stream, true, 4, Seal(secret, Server, response), token);
        }
        finally { CryptographicOperations.ZeroMemory(secret); }
    }

    static async Task<byte[]> Authenticate(Stream stream, bool server, string password, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (password.Length is < 1 or > 64 || password.Contains('\0')) throw new ArgumentException(nameof(password));
        var peer = server ? Client : Server;
        var chars = password.ToCharArray();
        JPakeParticipant participant;
        try { participant = new JPakeParticipant(server ? Server : Client, chars, Group); }
        finally { Array.Clear(chars); }

        // Require a complete, bounded client frame before doing proof work.
        // The server also withholds its final MAC until the client MAC validates.
        async Task Round(byte step, Func<byte[]> create, Action<byte[]> validate)
        {
            if (server)
            {
                var remote = await Receive(stream, false, step, token);
                var local = create();
                validate(remote);
                await Send(stream, true, step, local, token);
            }
            else
            {
                await Send(stream, false, step, create(), token);
                validate(await Receive(stream, true, step, token));
            }
        }

        await Round(1, () =>
        {
            var r = participant.CreateRound1PayloadToSend();
            return [..Encode(r.Gx1, P), ..Encode(r.Gx2, P), ..Proof(r.KnowledgeProofForX1), ..Proof(r.KnowledgeProofForX2)];
        }, data => participant.ValidateRound1PayloadReceived(new JPakeRound1Payload(peer,
            Element(data, 0), Element(data, P), ReadProof(data, 2*P), ReadProof(data, 3*P+Q))));

        await Round(2, () =>
        {
            var r = participant.CreateRound2PayloadToSend();
            return [..Encode(r.A, P), ..Proof(r.KnowledgeProofForX2s)];
        }, data => participant.ValidateRound2PayloadReceived(new JPakeRound2Payload(peer,
            Element(data, 0), ReadProof(data, P))));

        var material = participant.CalculateKeyingMaterial();
        // Bouncy Castle represents the SHA-256 confirmation tag as a signed integer.
        await Round(3, () => Encode(participant.CreateRound3PayloadToSend(material).MacTag, Q, signed:true),
            data => participant.ValidateRound3PayloadReceived(new JPakeRound3Payload(peer, new BigInteger(data)), material));
        return material.ToByteArrayUnsigned();
    }

    static byte[] Encode(BigInteger n, int width, bool signed = false)
    {
        var output = new byte[width];
        if (signed && n.SignValue < 0) Array.Fill(output, (byte)0xff);
        var bytes = signed ? n.ToByteArray() : n.ToByteArrayUnsigned();
        bytes.CopyTo(output, width - bytes.Length);
        return output;
    }

    static byte[] Proof(BigInteger[] proof) => [..Encode(proof[0], P), ..Encode(proof[1], Q)];
    static BigInteger Element(byte[] data, int offset)
    {
        var value = new BigInteger(1, data, offset, P);
        if (value.SignValue == 0 || value.CompareTo(Group.P) >= 0) throw new InvalidDataException();
        return value;
    }
    static BigInteger[] ReadProof(byte[] data, int offset)
    {
        var scalar = new BigInteger(1, data, offset+P, Q);
        if (scalar.CompareTo(Group.Q) >= 0) throw new InvalidDataException();
        return [Element(data, offset), scalar];
    }

    static async Task Send(Stream stream, bool server, byte step, byte[] data, CancellationToken token)
    {
        byte[] frame = new byte[8 + data.Length];
        "PLP1"u8.CopyTo(frame);
        frame[4] = server ? (byte)1 : (byte)0;
        frame[5] = step;
        BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(6), checked((ushort)data.Length));
        data.CopyTo(frame, 8);
        await stream.WriteAsync(frame, token);
        await stream.FlushAsync(token);
    }

    static async Task<byte[]> Receive(Stream stream, bool server, byte step, CancellationToken token)
    {
        var header = new byte[8];
        await stream.ReadExactlyAsync(header, token);
        if (!header.AsSpan(0,4).SequenceEqual("PLP1"u8) || header[4] != (server ? 1 : 0) || header[5] != step)
            throw new InvalidDataException();
        int size = BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(6));
        if (step == 4) CheckSize(size - Nonce - Tag);
        else if (size != (step switch { 1 => 4*P + 2*Q, 2 => 2*P + Q, 3 => Q, _ => -1 }))
            throw new InvalidDataException();
        var data = new byte[size];
        await stream.ReadExactlyAsync(data, token);
        return data;
    }

    static void CheckSize(int length)
    {
        if (length is < 1 or > MaxData) throw new InvalidDataException();
    }

    static AesGcm Cipher(byte[] secret, string sender)
    {
        Span<byte> key = stackalloc byte[32];
        HKDF.DeriveKey(HashAlgorithmName.SHA256, secret, key, default, Encoding.ASCII.GetBytes(sender));
        try { return new AesGcm(key, Tag); }
        finally { CryptographicOperations.ZeroMemory(key); }
    }

    static byte[] Seal(byte[] secret, string sender, byte[] data)
    {
        using var cipher = Cipher(secret, sender);
        var result = new byte[Nonce + data.Length + Tag];
        var nonce = result.AsSpan(0, Nonce);
        RandomNumberGenerator.Fill(nonce);
        cipher.Encrypt(nonce, data, result.AsSpan(Nonce, data.Length), result.AsSpan(^Tag));
        return result;
    }

    static byte[] Open(byte[] secret, string sender, byte[] data)
    {
        using var cipher = Cipher(secret, sender);
        var result = new byte[data.Length - Nonce - Tag];
        cipher.Decrypt(data.AsSpan(0, Nonce), data.AsSpan(Nonce, result.Length), data.AsSpan(^Tag), result);
        return result;
    }
}
