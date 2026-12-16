using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;

namespace PrismLink;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        Directory.CreateDirectory(Engines.Home);
        var instance="PrismLink.App." + Environment.UserName.GetHashCodeStable();
#if DEBUG
        if (Environment.GetEnvironmentVariable("PRISM_PREVIEW")!=null) instance+=".Preview";
#endif
        using var guard = new Mutex(true, instance, out bool first);
        if (!first) return;
        AppBuilder.Configure<App>().UsePlatformDetect().StartWithClassicDesktopLifetime(args);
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
