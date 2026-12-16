using System.ComponentModel;
using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.Win32.SafeHandles;

namespace PrismLink;

internal static class Engines
{
    public static readonly string Home = OperatingSystem.IsMacOS()
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),"Library","Application Support","PrismLink")
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PrismLink");
    public static string ClientState => Path.Combine(Home, "Client");
    internal const string MacViewer="/Applications/PrismViewer.app/Contents/MacOS/Moonlight";
    public static string Prepare(bool host)
    {
        string name = host ? "Sunshine" : "Moonlight";
        if (OperatingSystem.IsMacOS())
        {
            if (!host) name="PrismViewer";
            string path = host ? "/Applications/Sunshine.app/Contents/MacOS/Sunshine" : MacViewer;
            if (!File.Exists(path)) throw new FileNotFoundException(Lang.Text($"请打开随包的 {name} 磁盘映像，把应用拖入「应用程序」，再重试。", $"Open the included {name} disk image and drag the app to Applications."));
            return path;
        }
        string parent = Path.Combine(Home, "Engines");
        string version = host ? "Sunshine-2026.914.233613" : "Moonlight-6.2.0";
        string folder = Path.Combine(parent, version);
        string exe = Path.Combine(folder, host ? @"Sunshine\sunshine.exe" : "Moonlight.exe");
        if (File.Exists(exe)) return exe;
        Directory.CreateDirectory(parent);
        string staging = Directory.CreateDirectory(Path.Combine(parent, Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            using var payload = Assembly.GetExecutingAssembly().GetManifestResourceStream(name + ".zip")
                ?? throw new IOException(Lang.Text("缺少串流组件，请重新下载完整版本。", "Missing streaming components. Download the full package again."));
            var expected = host ? "233008E46F4C0E501A586CBFD6C4FD4A4C0D414A0B5FC7F13C070EB92EC3824B"
                                : "6F91D268B41ED5CA8066D9D7578DC403B8DB190991FF48F00B1700465F8F7EBF";
            if (Convert.ToHexString(SHA256.HashData(payload)) != expected) throw new IOException(Lang.Text("组件完整性校验失败。", "Component integrity check failed."));
            payload.Position = 0;
            ZipFile.ExtractToDirectory(payload, staging);
            Directory.Move(staging, folder);
        }
        finally { if (Directory.Exists(staging)) Directory.Delete(staging, true); }
        return exe;
    }

    public static Process StartClient(string executable, string state, string[] args, int scrollPercent=25)
    {
        Directory.CreateDirectory(state);
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(state, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        File.WriteAllText(Path.Combine(state, "portable.dat"), "");
        var info = new ProcessStartInfo(executable) { UseShellExecute = false, WorkingDirectory = state };
        if (OperatingSystem.IsMacOS() && args[0]=="stream") ConfigureMacViewer(info,scrollPercent);
        foreach (var arg in args) info.ArgumentList.Add(arg);
        return Process.Start(info) ?? throw new IOException(Lang.Text("无法打开控制端。", "Could not start the viewer."));
    }

    internal static void ConfigureMacViewer(ProcessStartInfo info, int scrollPercent)
    {
        info.Environment["PRISM_LANG"]=Lang.English?"en":"zh";
        info.Environment["PRISM_SCROLL"]=Math.Clamp(scrollPercent,10,100).ToString(System.Globalization.CultureInfo.InvariantCulture);
        foreach (var key in new[]{"PRISM_PANEL_READY","PRISM_SCROLL_READY"})
        {
            var marker=Path.Combine(info.WorkingDirectory,key);
            File.Delete(marker);
            info.Environment[key]=marker;
        }
    }
}

// Own just the child started by this instance. A Windows job also closes the
// desktop if the GUI crashes. On macOS the parent pipe breaks on GUI exit.
internal sealed class SharedDesktop : IDisposable
{
    public readonly HostApi Api;
    public readonly Process Process;
    private SafeFileHandle? job;
    public readonly string DirectoryPath;
    public SharedDesktop(string exe, bool loopbackOnly = false, int port = 47989)
    {
        if (!loopbackOnly && port!=47989) throw new ArgumentException(nameof(port));
        if (System.Net.NetworkInformation.IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners()
            .Any(x => (x.Port-port) is -5 or 0 or 1 or 21))
            throw new IOException(Lang.Text("共享端口已被占用。请先退出其他 Sunshine 实例。", "Sharing ports are in use. Close other Sunshine instances."));
        DirectoryPath = OperatingSystem.IsMacOS() ? Path.Combine(Engines.Home, "Host") : Path.GetDirectoryName(exe)!;
        Api = new HostApi(DirectoryPath, loopbackOnly, port);
        try
        {
            var info = new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = DirectoryPath, CreateNoWindow = true };
            if (OperatingSystem.IsMacOS())
            {
                info.Environment["HOME"] = DirectoryPath;
                info.FileName = "/bin/sh";
                info.RedirectStandardInput = true;
                info.ArgumentList.Add("-c");
                info.ArgumentList.Add("""
                    exec 3<&0
                    "$1" "$2" </dev/null 3<&- &
                    child=$!
                    (read stop <&3; kill -TERM "$child" 2>/dev/null) &
                    guard=$!
                    wait "$child"
                    kill "$guard" 2>/dev/null
                    """);
                info.ArgumentList.Add("PrismLink");
                info.ArgumentList.Add(exe);
                info.ArgumentList.Add(Path.Combine(DirectoryPath, "config", "sunshine.conf"));
            }
            Process = Process.Start(info) ?? throw new IOException(Lang.Text("共享启动失败。", "Could not start sharing."));
            if (OperatingSystem.IsWindows())
            {
                job = CreateJobObjectW(0, null);
                // JOBOBJECT_EXTENDED_LIMIT_INFORMATION for x64, LimitFlags at offset 16.
                byte[] limits = new byte[144];
                BitConverter.GetBytes(0x2000).CopyTo(limits, 16);
                if (job.IsInvalid || !SetInformationJobObject(job, 9, limits, (uint)limits.Length) ||
                    !AssignProcessToJobObject(job, Process.Handle)) throw new Win32Exception(Marshal.GetLastWin32Error());
            }
        }
        catch { Dispose(); throw; }
    }

    public void Dispose()
    {
        if (Process != null)
        {
            if (OperatingSystem.IsMacOS()) Process.StandardInput.Close();
            job?.Dispose();
            if (!Process.WaitForExit(OperatingSystem.IsWindows() ? 600 : 2500))
            {
                Process.Kill(true);
                Process.WaitForExit(2000);
            }
            Process.Dispose();
        }
        Api.Dispose();
    }

    [DllImport("kernel32.dll", SetLastError = true)] static extern SafeFileHandle CreateJobObjectW(nint attr, string? name);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool SetInformationJobObject(SafeFileHandle job, int type, byte[] info, uint size);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool AssignProcessToJobObject(SafeFileHandle job, nint process);
}
