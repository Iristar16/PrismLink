using OtpNet;
using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace PrismLink;

// A local binding survives a normal restart. No seed or accepted timestep is
// ever sent to the pairing service or stored in preferences.
internal sealed class InternetAuthenticator : IDisposable
{
    readonly byte[] key;
    readonly Action<byte[]>? save;
    long used;
    readonly object gate = new();
    public bool Bound { get; private set; }
    internal InternetAuthenticator(byte[]? record, Action<byte[]>? save = null)
    {
        this.save = save;
        if (record == null) { key = RandomNumberGenerator.GetBytes(20); return; }
        if (record.Length != 28) throw new InvalidDataException();
        key = record[..20];
        used = BinaryPrimitives.ReadInt64BigEndian(record.AsSpan(20));
        Bound = true;
    }

    public static InternetAuthenticator Load(bool reset = false)
    {
        var record = reset ? null : Vault.Read();
        try { return new InternetAuthenticator(record, Vault.Write); }
        finally { if (record != null) CryptographicOperations.ZeroMemory(record); }
    }

    public string Enrollment()
    {
        if (Bound) throw new InvalidOperationException();
        return "otpauth://totp/PrismLink:" + Uri.EscapeDataString(Environment.MachineName) +
            "?secret=" + Base32Encoding.ToString(key) + "&issuer=PrismLink&algorithm=SHA1&digits=6&period=30";
    }

    public static bool Format(string? value) => value is { Length: 6 } && value.All(char.IsAsciiDigit);

    public bool Consume(string? value, DateTime? now = null)
    {
        if (!Format(value)) return false;
        lock (gate)
        {
            if (used == long.MaxValue) return false;
            var otp = new Totp(key);
            if (!otp.VerifyTotp(now ?? DateTime.UtcNow, value!, out long step, new VerificationWindow(1, 1)) || step <= used)
                return false;
            var data = new byte[28];
            key.CopyTo(data, 0);
            BinaryPrimitives.WriteInt64BigEndian(data.AsSpan(20), step);
            try { save?.Invoke(data); }
            finally { CryptographicOperations.ZeroMemory(data); }
            used = step;
            Bound = true;
            return true;
        }
    }

    public void Dispose()
    {
        lock (gate) { used = long.MaxValue; CryptographicOperations.ZeroMemory(key); }
    }

    static class Vault
    {
        static string FileName => Path.Combine(Engines.Home, "authenticator.bin");
        const string Security = "/System/Library/Frameworks/Security.framework/Security";
        static readonly byte[] Service = Encoding.ASCII.GetBytes("local.prismlink.desktop");
        static readonly byte[] Name = Encoding.ASCII.GetBytes("totp-v1");
        [DllImport(Security)] static extern int SecKeychainFindGenericPassword(nint chain, int sl, byte[] svc,
            int nl,byte[] name,out int size,out nint data,out nint item);
        [DllImport(Security)] static extern int SecKeychainAddGenericPassword(nint chain,int sl,byte[] svc,
            int nl,byte[] name,int size,byte[] data,nint item);
        [DllImport(Security)] static extern int SecKeychainItemModifyAttributesAndData(nint item,nint attributes,int size,byte[] data);
        [DllImport(Security)] static extern int SecKeychainItemFreeContent(nint attributes,nint content);
        [DllImport("/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation")] static extern void CFRelease(nint obj);

        static byte[]? Mac(byte[]? replacement)
        {
            if (!OperatingSystem.IsMacOS()) throw new PlatformNotSupportedException();
            int result = SecKeychainFindGenericPassword(0,Service.Length,Service,Name.Length,Name,out int size,out var data,out var item);
            if (result == -25300)
            {
                if (replacement == null) return null;
                result = SecKeychainAddGenericPassword(0,Service.Length,Service,Name.Length,Name,replacement.Length,replacement,0);
                if (result == 0) return null;
            }
            if (result != 0) throw new CryptographicException();
            try
            {
                if (replacement != null)
                {
                    if (SecKeychainItemModifyAttributesAndData(item,0,replacement.Length,replacement) != 0)
                        throw new CryptographicException();
                    return null;
                }
                if (size != 28) throw new InvalidDataException();
                var record = new byte[size];
                Marshal.Copy(data,record,0,size);
                return record;
            }
            finally { SecKeychainItemFreeContent(0,data); CFRelease(item); }
        }

        public static byte[]? Read()
        {
            if (!OperatingSystem.IsWindows()) return Mac(null);
            return !File.Exists(FileName) ? null : ProtectedData.Unprotect(File.ReadAllBytes(FileName),Service,DataProtectionScope.CurrentUser);
        }
        public static void Write(byte[] record)
        {
            if (!OperatingSystem.IsWindows()) { Mac(record); return; }
            var data = ProtectedData.Protect(record,Service,DataProtectionScope.CurrentUser);
            var temp = FileName + "." + Guid.NewGuid().ToString("N");
            try { File.WriteAllBytes(temp,data); File.Move(temp,FileName,true); }
            finally { File.Delete(temp); }
        }
    }
}
