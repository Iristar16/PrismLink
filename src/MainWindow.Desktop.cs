using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform;
using Avalonia.Threading;

namespace PrismLink;

public partial class MainWindow
{
    TrayIcon? tray;
    readonly NativeMenuItem trayOpen=new();
    readonly NativeMenuItem trayExit=new();
    WindowState lastVisibleState=WindowState.Normal;
    bool exitRequested;

    void ConfigureDesktop()
    {
        ExtendClientAreaToDecorationsHint=true;
        ExtendClientAreaChromeHints=ExtendClientAreaChromeHints.PreferSystemChrome;
        ExtendClientAreaTitleBarHeightHint=44;
        if (OperatingSystem.IsMacOS())
        {
            ExtendClientAreaChromeHints |= ExtendClientAreaChromeHints.OSXThickTitleBar;
            Brand.Padding=new Thickness(0,34,0,0);
        }
        else
        {
            // Align with Avalonia's 32-DIP Windows caption buttons.
            Tools.Margin=new Thickness(0,0,150,12);
            ToolDivider.IsVisible=true;
        }

        if (OperatingSystem.IsWindows())
        {
            var restore=new EventWaitHandle(false,EventResetMode.AutoReset,Program.RestoreEventName);
            var registration=ThreadPool.RegisterWaitForSingleObject(restore,
                (_,_)=>Dispatcher.UIThread.Post(RestoreWindow),null,Timeout.Infinite,false);
            Closed+=(_,_)=>{ registration.Unregister(null); restore.Dispose(); };
        }
        Opened+=(_,_)=>{ if (tray==null) CreateTray(); };
        Closed+=(_,_)=>{ tray?.Dispose(); tray=null; };
        PropertyChanged+=(_,change)=>
        {
            if (change.Property==WindowStateProperty && WindowState!=WindowState.Minimized)
                lastVisibleState=WindowState;
            if (change.Property==TitleProperty) UpdateTray();
        };
    }

    void CreateTray()
    {
        trayOpen.Click+=(_,_)=>RestoreWindow();
        trayExit.Click+=(_,_)=>ExitFromTray();
        var menu=new NativeMenu();
        menu.Items.Add(trayOpen);
        menu.Items.Add(new NativeMenuItemSeparator());
        menu.Items.Add(trayExit);
        tray=new TrayIcon { Icon=Icon, Menu=menu };
        tray.Clicked+=(_,_)=>RestoreWindow();
        UpdateTray();
        tray.IsVisible=true;
    }

    void UpdateTray()
    {
        if (tray==null) return;
        tray.ToolTipText=Title;
        trayOpen.Header=Lang.Text("打开 PrismLink","Open PrismLink");
        trayExit.Header=host==null ? Lang.Text("退出 PrismLink","Quit PrismLink")
            : Lang.Text("停止共享并退出","Stop sharing and quit");
    }

    void RestoreWindow()
    {
        if (closed || exitRequested) return;
        if (!IsVisible) Show();
        if (WindowState==WindowState.Minimized) WindowState=lastVisibleState;
        Activate();
    }

    void ExitFromTray()
    {
        exitRequested=true;
        Close();
    }

    bool HideToTray(WindowClosingEventArgs e)
    {
        if (exitRequested || tray is not { IsVisible:true } ||
            e.CloseReason is not (WindowCloseReason.WindowClosing or WindowCloseReason.Undefined)) return false;
        e.Cancel=true;
        Hide();
        return true;
    }

    void DragTitle(object? sender,PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        if (e.ClickCount==2)
            WindowState=WindowState==WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        else BeginMoveDrag(e);
        e.Handled=true;
    }
}
