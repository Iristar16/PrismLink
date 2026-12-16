using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace PrismLink;

internal sealed record HostStatus(PendingPair[] Pending, int Trusted, bool Streaming=false);
internal sealed record PendingPair(string Id, string Name, string Address)
{
    public override string ToString() => Lang.Text("来源   ", "From   ") + Address + "   ·   " + new string((Name ?? "").Where(c => char.IsLetterOrDigit(c) || c is '-' or '_').Take(24).ToArray());
}

// Use only the application's private data directory. The owner stops the
// Sunshine child process before disposing this instance.
internal sealed partial class HostApi : IDisposable
{
    private readonly HttpClient client;
    private readonly string sessionFile;
    private readonly string logFile;
    private long offset;
    private bool streaming;

    private readonly int port;
    private readonly Guid hostId;
    private readonly string certFile;

    public HostApi(string exeDir, bool loopbackOnly = false, int port = 47989)
    {
        this.port=port;
        string config = Directory.CreateDirectory(Path.Combine(exeDir, "config")).FullName;
        logFile = Path.Combine(config, "sunshine.log");
        if (File.Exists(logFile)) File.Delete(logFile);
        string prefix = "";
        if (OperatingSystem.IsMacOS())
        {
            // On macOS Sunshine resolves relative settings under ~/.config/sunshine,
            // even if a different config file is passed on the command line.
            if (config.IndexOfAny(['#', '=', '\r', '\n']) >= 0)
                throw new ArgumentException(Lang.Text("共享目录路径不能包含 #、= 或换行符。", "The sharing path cannot contain #, = or line breaks."), nameof(exeDir));
            File.SetUnixFileMode(config, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            prefix = config + "/";
        }

        // Keep the host recognizable to Moonlight, but never reload client
        // authorizations, even after an abnormal shutdown.
        string hostFile = Path.Combine(config, "prismlink.id");
        if (!File.Exists(hostFile))
            File.WriteAllText(hostFile, Guid.NewGuid().ToString());
        hostId = Guid.Parse(File.ReadAllText(hostFile));
        string uniqueid = hostId.ToString();
        sessionFile = Path.Combine(config, "prismlink-session.json");
        File.WriteAllText(sessionFile, JsonSerializer.Serialize(new { root = new { uniqueid } }));

        // Sunshine v2026.914.233613 stores hash(password + salt) as reversed
        // SHA-256 bytes, uppercase hex (httpcommon.cpp and utility.h).
        const string username = "PrismLink";
        string secret = RandomNumberGenerator.GetHexString(64);
        string salt = RandomNumberGenerator.GetHexString(16);
        byte[] digest = SHA256.HashData(Encoding.UTF8.GetBytes(secret + salt));
        Array.Reverse(digest);
        string password = Convert.ToHexString(digest);
        File.WriteAllText(Path.Combine(config, "prismlink-admin.json"),
            JsonSerializer.Serialize(new { username, salt, password }));
        File.WriteAllText(Path.Combine(config, "prismlink-apps.json"),
            """{"env":{},"apps":[{"name":"Desktop","image-path":"desktop.png"}]}""");
        File.WriteAllText(Path.Combine(config, "sunshine.conf"), $"""
            file_state = {prefix}prismlink-session.json
            credentials_file = {prefix}prismlink-admin.json
            file_apps = {prefix}prismlink-apps.json
            log_path = {prefix}sunshine.log
            cert = {prefix}credentials/cacert.pem
            pkey = {prefix}credentials/cakey.pem
            origin_web_ui_allowed = pc
            upnp = disabled
            lan_encryption_mode = 2
            wan_encryption_mode = 2
            system_tray = disabled
            controller = disabled
            gamepad_driver = vigembus
            install_steam_audio_drivers = disabled
            dd_configuration_option = disabled
            nvenc_opengl_vulkan_on_dxgi = disabled
            nvenc_latency_over_power = disabled
            amd_usage = ultralowlatency
            amd_quality = speed

            """ + (loopbackOnly ? $"\nport = {port}\nbind_address = 127.0.0.1\nkeyboard = disabled\nmouse = disabled\nstream_audio = disabled\n" : ""));

        certFile = Path.Combine(config, "credentials", "cacert.pem");
        client = new HttpClient(new HttpClientHandler
        {
            UseProxy = false,
            AllowAutoRedirect = false,
            ServerCertificateCustomValidationCallback = (_, peer, _, _) =>
            {
                // Sunshine generates this self-signed certificate at first launch.
                if (peer is null || !File.Exists(certFile)) return false;
                using var expected = X509Certificate2.CreateFromPem(File.ReadAllText(certFile));
                return peer.RawDataMemory.Span.SequenceEqual(expected.RawDataMemory.Span);
            }
        })
        {
            BaseAddress = new Uri($"https://127.0.0.1:{port+1}/api/"),
            Timeout = TimeSpan.FromSeconds(15)
        };
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Basic", Convert.ToBase64String(Encoding.ASCII.GetBytes(username + ":" + secret)));
    }

    public async Task<HostStatus> StatusAsync()
    {
        var requests = await PendingAsync(default).ConfigureAwait(false);
        var paired = await client.GetFromJsonAsync<JsonElement>("clients/list").ConfigureAwait(false);
        int count = paired.GetProperty("named_certs").EnumerateArray().Count(x => x.GetProperty("enabled").GetBoolean());
        // The client list contains permissions, not active streams. Use only
        // the engine's explicit connect/disconnect events for the indicator.
        try
        {
            using var log = new FileStream(logFile,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
            if (log.Length < offset) offset=0;
            log.Position=offset;
            using var reader = new StreamReader(log);
            while (reader.ReadLine() is string line)
            {
                if (line.EndsWith("CLIENT CONNECTED",StringComparison.Ordinal)) streaming=true;
                if (line.EndsWith("CLIENT DISCONNECTED",StringComparison.Ordinal)) streaming=false;
            }
            offset=log.Position;
        }
        catch (IOException) { }
        return new HostStatus(requests.Where(x=>!IsInternal(x)).ToArray(), count, streaming);
    }

    async Task<PendingPair[]> PendingAsync(CancellationToken token)
    {
        var pending = await client.GetFromJsonAsync<JsonElement>("pin", token).ConfigureAwait(false);
        return pending.GetProperty("pairings").Deserialize<PendingPair[]>(JsonSerializerOptions.Web) ?? [];
    }

    public async Task<bool> ApproveAsync(string id, string pin, string name="PrismLink", CancellationToken token=default)
    {
        if (id.Length != 32 || !id.All(char.IsAsciiHexDigit) || pin.Length != 4 || !pin.All(char.IsAsciiDigit))
            return false;

        return await AnswerAsync(HttpMethod.Post, JsonSerializer.Serialize(new { pairing_id = id, pin, name }), "pin", token);
    }

    public Task<bool> DeclineAsync(string id) =>
        AnswerAsync(HttpMethod.Delete, JsonSerializer.Serialize(new { pairing_id = id }));

    private async Task<bool> AnswerAsync(HttpMethod method, string json, string path="pin", CancellationToken token=default)
    {
        using var body = new StringContent(json, Encoding.UTF8, "application/json");
        using var request = new HttpRequestMessage(method, path) { Content = body };
        using var response = await client.SendAsync(request,token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<JsonElement>(token).ConfigureAwait(false);
        return result.GetProperty("status").GetBoolean();
    }

    public void Dispose()
    {
        client.Dispose();
        File.Delete(sessionFile);
    }
}
