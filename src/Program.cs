using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace PrismLink;

internal static class Program
{
    internal static string RestoreEventName { get; private set; } = "";

    [STAThread]
    public static void Main(string[] args)
    {
        Directory.CreateDirectory(Engines.Home);
        var instance="PrismLink.App." + Environment.UserName.GetHashCodeStable();
#if DEBUG
        if (Environment.GetEnvironmentVariable("PRISM_PREVIEW")!=null) instance+=".Preview";
#endif
        RestoreEventName=instance+".Restore";
        using var guard = new Mutex(true, instance, out bool first);
        if (!first)
        {
            if (OperatingSystem.IsWindows()) ActivateRunningWindow();
            return;
        }
        AppBuilder.Configure<App>().UsePlatformDetect().StartWithClassicDesktopLifetime(args);
    }

    [DllImport("user32.dll")] static extern bool IsIconic(nint window);
    [DllImport("user32.dll")] static extern bool ShowWindowAsync(nint window, int command);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(nint window);

    static void ActivateRunningWindow()
    {
        // A window hidden in the tray has no Process.MainWindowHandle.
        if (OperatingSystem.IsWindows() && EventWaitHandle.TryOpenExisting(RestoreEventName,out var restore))
        {
            using (restore) restore.Set();
        }
        using var self=Process.GetCurrentProcess();
        var running=Process.GetProcessesByName(self.ProcessName);
        try
        {
            foreach (var app in running)
            {
                if (app.Id==self.Id || app.SessionId!=self.SessionId) continue;
                // The first launch may still be loading the UI after acquiring the mutex.
                for (int i=0; i<40 && !app.HasExited && app.MainWindowHandle==0; i++)
                {
                    Thread.Sleep(50);
                    app.Refresh();
                }
                if (app.HasExited || !app.MainWindowTitle.StartsWith("PrismLink  ·  ",StringComparison.Ordinal)) continue;
                var handle=app.MainWindowHandle;
                if (IsIconic(handle)) ShowWindowAsync(handle,9); // SW_RESTORE
                SetForegroundWindow(handle);
                return;
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // The previous instance may have closed during activation.
        }
        finally { foreach (var app in running) app.Dispose(); }
    }

    private static string GetHashCodeStable(this string name) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(name)))[..12];
}

public sealed class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);
    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.MainWindow = new MainWindow();
        base.OnFrameworkInitializationCompleted();
    }
}
