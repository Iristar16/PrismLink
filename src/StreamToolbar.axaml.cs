using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace PrismLink;

// Frame coordinates and pointer position use physical pixels on Windows, points on macOS.
internal readonly record struct StreamFrame(nint Window,int Center,int Top,double Scale,bool Full,int X,int Y)
{
    public bool Hover(bool visible) =>
        Math.Abs(X-Center)<=(visible?158:116)*Scale && Y>=Top && Y<Top+(visible?64:14)*Scale;
}

public partial class StreamToolbar : Window, IDisposable
{
    readonly DispatcherTimer timer=new();
    Process? stream;
    long hideAfter, nextSwitch;
    nint current;
    bool disposed;

    public StreamToolbar()
    {
        InitializeComponent();
        Width=Lang.English ? 300 : 234;
        if(OperatingSystem.IsWindows()) Win32Properties.AddWndProcHookCallback(this,MouseActivation);
    }

    static nint MouseActivation(nint hwnd,uint msg,nint wParam,nint lParam,ref bool handled)
    {
        if(msg!=0x21) return 0; // WM_MOUSEACTIVATE
        handled=true;
        return 3; // MA_NOACTIVATE: receive the click without minimizing the stream.
    }

    internal static StreamToolbar Attach(Process player)
    {
        var bar=new StreamToolbar { stream=player };
        bar.timer.Interval=TimeSpan.FromMilliseconds(OperatingSystem.IsMacOS()?100:40);
        bar.timer.Tick+=bar.Tick;
        bar.timer.Start();
        return bar;
    }

    StreamFrame? Frame()
    {
        if(stream==null || stream.HasExited) return null;
        return OperatingSystem.IsWindows()?WindowsStream.Read(stream.Id):
               OperatingSystem.IsMacOS()?MacStream.Read(stream.Id,IsActive && IsVisible):null;
    }

    void Tick(object? sender,EventArgs args)
    {
        if(disposed) return;
        try
        {
            if(stream==null || stream.HasExited) { Dispose(); return; }
            Update(Frame(),Environment.TickCount64);
        }
        catch(Exception e) when(e is InvalidOperationException or EntryPointNotFoundException or DllNotFoundException)
        { Dispose(); }
    }

    void Update(StreamFrame? value,long now)
    {
        if(value is not {} frame || now<nextSwitch)
        {
            if(IsVisible) Hide();
            hideAfter=0;
            return;
        }
        if(frame.Hover(IsVisible)) hideAfter=now+400;
        if(now>=hideAfter)
        {
            if(IsVisible) Hide();
            return;
        }
        current=frame.Window;
        Full.Classes.Set("selected",frame.Full);
        Windowed.Classes.Set("selected",!frame.Full);
        var target=new PixelPoint(frame.Center-(int)Math.Round(Width*frame.Scale/2),frame.Top);
        if(Position!=target) Position=target;
        if(!IsVisible)
        {
            if(OperatingSystem.IsMacOS()) MacStream.FloatAboveStream(this);
            Show();
            Position=target;
        }
    }

    void SwitchMode(object? sender,RoutedEventArgs args)
    {
        if(disposed || stream==null || stream.HasExited) return;
        if(!StartSwitch(Frame(),sender==Full,Environment.TickCount64)) return;
        if(OperatingSystem.IsWindows()) WindowsStream.Toggle(current,stream.Id);
        else if(OperatingSystem.IsMacOS()) MacStream.Toggle(stream.Id,IsActive);
        Hide();
    }

    bool StartSwitch(StreamFrame? frame,bool full,long now)
    {
        if(now<nextSwitch || frame is not {} active || active.Window!=current || active.Full==full) return false;
        nextSwitch=now+700;
        hideAfter=0;
        return true;
    }

    public void Dispose()
    {
        if(disposed) return;
        disposed=true;
        timer.Stop();
        timer.Tick-=Tick;
        Close();
    }

#if DEBUG
    internal async Task CheckPreview(string dir)
    {
        var pos=Screens.Primary!.WorkingArea.Center;
        var frame=new StreamFrame(1,pos.X,pos.Y,1,true,pos.X,pos.Y+3);
        Update(frame,1000);
        if(!IsVisible || !Full.Classes.Contains("selected")) throw new InvalidOperationException("toolbar reveal");
        await Task.Delay(200);
        using var bmp=new Avalonia.Media.Imaging.RenderTargetBitmap(new((int)Width*2,104),new(192,192));
        bmp.Render(this);
        bmp.Save(Path.Combine(dir,"toolbar.png"));
        Update(frame with { Full=false,Y=pos.Y+36 },1250);
        if(!IsVisible || !Windowed.Classes.Contains("selected")) throw new InvalidOperationException("toolbar mode");
        Update(frame with { Y=pos.Y+160 },1700);
        if(IsVisible) throw new InvalidOperationException("toolbar hide");
        Update(frame,1900);
        Update(null,1930);
        if(IsVisible) throw new InvalidOperationException("toolbar foreground");
        if(StartSwitch(frame,true,2000) || StartSwitch(frame with {Window=2},false,2000) ||
           !StartSwitch(frame,false,2000) || StartSwitch(frame,false,2050) ||
           !StartSwitch(frame with {Full=false},true,2900)) throw new InvalidOperationException("toolbar mode toggle");
        File.WriteAllText(Path.Combine(dir,"toolbar.txt"),"PASS reveal, selected state, hide, foreground, switch both ways, ignore duplicate");
    }
#endif
}

internal static class WindowsStream
{
    [StructLayout(LayoutKind.Sequential)] struct XY { public int X,Y; }
    [StructLayout(LayoutKind.Sequential)] struct Box { public int Left,Top,Right,Bottom; }
    [DllImport("user32")] static extern nint GetForegroundWindow();
    [DllImport("user32")] static extern uint GetWindowThreadProcessId(nint hwnd,out int pid);
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern int GetClassNameW(nint hwnd,StringBuilder name,int length);
    [DllImport("user32")] static extern bool IsIconic(nint hwnd);
    [DllImport("user32")] static extern int GetWindowLongW(nint hwnd,int index);
    [DllImport("user32")] static extern bool GetClientRect(nint hwnd,out Box rect);
    [DllImport("user32")] static extern bool ClientToScreen(nint hwnd,ref XY point);
    [DllImport("user32")] static extern bool GetCursorPos(out XY point);
    [DllImport("user32")] static extern uint GetDpiForWindow(nint hwnd);
    [DllImport("user32")] static extern bool PostMessageW(nint hwnd,uint msg,nint key,nint data);

    static bool IsPlayer(nint window,int pid)
    {
        if(window==0 || GetForegroundWindow()!=window || IsIconic(window)) return false;
        GetWindowThreadProcessId(window,out var id);
        if(id!=pid) return false;
        var name=new StringBuilder(64);
        return GetClassNameW(window,name,name.Capacity)>0 && name.ToString()=="SDL_app";
    }

    public static StreamFrame? Read(int pid)
    {
        var window=GetForegroundWindow();
        var origin=new XY();
        if(!IsPlayer(window,pid) || !GetClientRect(window,out var r) || r.Right<240 || r.Bottom<90 ||
           !ClientToScreen(window,ref origin) || !GetCursorPos(out var mouse)) return null;
        bool full=(GetWindowLongW(window,-16)&0x00C00000)==0;
        return new(window,origin.X+r.Right/2,origin.Y,Math.Max(1,GetDpiForWindow(window)/96d),full,mouse.X,mouse.Y);
    }

    public static void Toggle(nint window,int pid)
    {
        if(!IsPlayer(window,pid)) return;
        PostToggle(window);
    }

    static void PostToggle(nint window)
    {
        // Target only the SDL window we launched. Never dispatch a system-wide shortcut.
        (int key,int scan)[] chord=[(17,29),(16,42),(18,56),(88,45)];
        int pressed=0;
        foreach(var (key,scan) in chord)
        {
            if(!PostMessageW(window,0x100,key,1|(scan<<16))) break;
            pressed++;
        }
        while(pressed>0)
        {
            var (key,scan)=chord[--pressed];
            PostMessageW(window,0x101,key,unchecked((int)0xC0000001)|(scan<<16));
        }
    }
}
