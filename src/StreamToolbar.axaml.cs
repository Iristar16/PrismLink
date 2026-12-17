using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace PrismLink;

// Frame coordinates and pointer position use physical pixels on Windows.
internal readonly record struct StreamFrame(nint Window,int Center,int Top,double Scale,bool Full,int X,int Y)
{
    public bool Hover(bool visible,double width) =>
        Math.Abs(X-Center)<=(width/2+(visible?12:0))*Scale && Y>=Top &&
        Y<Top+(visible?64:14)*Scale;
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
        Width=Lang.English ? 552 : 420;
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
        bar.timer.Interval=TimeSpan.FromMilliseconds(40);
        bar.timer.Tick+=bar.Tick;
        bar.timer.Start();
        return bar;
    }

    StreamFrame? Frame()
    {
        if(stream==null || stream.HasExited) return null;
        return WindowsStream.Read(stream.Id);
    }

    void Tick(object? sender,EventArgs args)
    {
        if(disposed) return;
        try
        {
            if(stream==null || stream.HasExited) { Dispose(); return; }
            long now=Environment.TickCount64;
            Update(Frame(),now);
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
        if(frame.Hover(IsVisible,Width)) hideAfter=now+400;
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
            Show();
            Position=target;
        }
    }

    void SwitchMode(object? sender,RoutedEventArgs args)
    {
        if(disposed || stream==null || stream.HasExited) return;
        var action=ActionFor(sender);
        if(!StartSwitch(Frame(),action,Environment.TickCount64)) return;
        if(OperatingSystem.IsWindows()) WindowsStream.Send(current,stream.Id,action);
        Hide();
    }

    ToolbarAction ActionFor(object? sender) => sender==ScreenOne ? ToolbarAction.ScreenOne :
        sender==ScreenTwo ? ToolbarAction.ScreenTwo : sender==Full ? ToolbarAction.Full : ToolbarAction.Window;

    bool StartSwitch(StreamFrame? frame,ToolbarAction action,long now)
    {
        if(now<nextSwitch || frame is not {} active || active.Window!=current) return false;
        if(action==(active.Full?ToolbarAction.Full:ToolbarAction.Window)) return false;
        nextSwitch=now+(action is ToolbarAction.ScreenOne or ToolbarAction.ScreenTwo ? 400 : 700);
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
        if(StartSwitch(frame,ActionFor(Full),2000) || StartSwitch(frame with {Window=2},ActionFor(Windowed),2000) ||
           !StartSwitch(frame,ActionFor(Windowed),2000) || StartSwitch(frame,ActionFor(Windowed),2050) ||
           !StartSwitch(frame with {Full=false},ActionFor(Full),2900)) throw new InvalidOperationException("toolbar mode toggle");
        if(!StartSwitch(frame,ActionFor(ScreenTwo),3700) || StartSwitch(frame,ActionFor(ScreenOne),3750) ||
           !StartSwitch(frame with {Full=false},ActionFor(ScreenOne),4200) ||
           WindowsStream.Key(ActionFor(ScreenOne))!=(112,59) || WindowsStream.Key(ActionFor(ScreenTwo))!=(113,60) ||
           !(frame with {X=pos.X+(int)Width/2-3,Y=pos.Y+30}).Hover(true,Width))
            throw new InvalidOperationException("screen selection");
        File.WriteAllText(Path.Combine(dir,"toolbar.txt"),"PASS reveal, selected state, hide, foreground, switch both ways, screen 1/2, ignore duplicate");
    }
#endif
}

internal enum ToolbarAction { Full, Window, ScreenOne, ScreenTwo }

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

    internal static (int key,int scan) Key(ToolbarAction action) => action switch {
        ToolbarAction.ScreenOne => (0x70,0x3B),
        ToolbarAction.ScreenTwo => (0x71,0x3C),
        _ => (0x58,0x2D)
    };

    public static void Send(nint window,int pid,ToolbarAction action)
    {
        if(!IsPlayer(window,pid)) return;
        // Target only the SDL window we launched. Never dispatch a system-wide shortcut.
        (int key,int scan)[] chord=[(17,29),(16,42),(18,56),Key(action)];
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
