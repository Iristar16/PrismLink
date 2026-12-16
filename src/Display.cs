using System.Runtime.InteropServices;

namespace PrismLink;

internal static class Display
{
    [DllImport("user32.dll", CharSet=CharSet.Unicode)]
    static extern bool EnumDisplaySettingsW(string? device, int mode, [In,Out] byte[] data);
    const string CoreGraphics = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
    [DllImport(CoreGraphics)] static extern uint CGMainDisplayID();
    [DllImport(CoreGraphics)] static extern nint CGDisplayCopyDisplayMode(uint display);
    [DllImport(CoreGraphics)] static extern nuint CGDisplayModeGetPixelWidth(nint mode);
    [DllImport(CoreGraphics)] static extern nuint CGDisplayModeGetPixelHeight(nint mode);
    [DllImport(CoreGraphics)] static extern double CGDisplayModeGetRefreshRate(nint mode);
    [DllImport(CoreGraphics)] static extern void CGDisplayModeRelease(nint mode);

    public static string Info()
    {
        if (OperatingSystem.IsWindows())
        {
            var data = new byte[220]; // DEVMODEW
            data[68] = 220;
            if (EnumDisplaySettingsW(null,-1,data))
                return $"{BitConverter.ToInt32(data,172)} × {BitConverter.ToInt32(data,176)}  ·  {BitConverter.ToInt32(data,184)} Hz";
        }
        if (OperatingSystem.IsMacOS())
        {
            nint mode = CGDisplayCopyDisplayMode(CGMainDisplayID());
            if (mode != 0)
            {
                try
                {
                    var fps = CGDisplayModeGetRefreshRate(mode);
                    var label = fps > 0 ? $"{fps:0.#} Hz" : Lang.Text("可变或未知", "Variable or unknown");
                    return $"{CGDisplayModeGetPixelWidth(mode)} × {CGDisplayModeGetPixelHeight(mode)}  ·  {label}";
                }
                finally { CGDisplayModeRelease(mode); }
            }
        }
        return Lang.Text("请查看系统设置", "See system settings");
    }
}
