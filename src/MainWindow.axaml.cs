using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PrismLink;

public partial class MainWindow : Window
{
    static readonly string PrefsPath = Path.Combine(Engines.Home, "preferences.json");
    readonly Preferences prefs = LoadPreferences();
    int selectedPreset;
    enum PanelKind { Quality, Info, Help }
    readonly Button[] profiles = new Button[4];
    bool sharingPage, closed, launching, approving;
    SharedDesktop? host;
    PasswordAccess? passwordAccess;
    PasswordSession? activeSession;
    readonly CancellationTokenSource closing=new();
    bool passwordMode, lanPassword;
    Process? player;
    StreamToolbar? toolbar;
    HostStatus status = new([],0);

    public MainWindow()
    {
        UiStrings.Apply(prefs.English);
        InitializeComponent();
        ConfigureDesktop();
        LanguageText.Text=Lang.English?"中文":"English";
        SizeChanged += (_,_) => UpdateLayoutMode();
        for (int i=0; i<profiles.Length; i++)
        {
            var entry = Profile.All[i];
            var labels = new StackPanel { Spacing=3 };
            labels.Children.Add(new TextBlock { Text=entry.Name, FontSize=18, FontWeight=FontWeight.SemiBold, HorizontalAlignment=HorizontalAlignment.Center });
            labels.Children.Add(new TextBlock { Text=entry.Fps+" FPS", FontSize=13, FontWeight=FontWeight.Medium, HorizontalAlignment=HorizontalAlignment.Center });
            var b = profiles[i] = new Button { Content=labels, Classes={"preset"} };
            int index = i;
            b.Click += (_,_) => { selectedPreset=index; Rate.Value=entry.Mbps; UpdatePreview(); };
            Grid.SetColumn(b,i*2);
            Presets.Children.Add(b);
        }
        ScrollOptions.IsVisible=OperatingSystem.IsMacOS();
        ScrollSpeed.ValueChanged+=(_,_)=>ScrollLabel.Text=(int)ScrollSpeed.Value+"%";
        Activated+=(_,_)=>CheckViewer();
        Address.Text = prefs.Address;
        RestoreQuality();
        Rate.ValueChanged += (_,_)=>UpdatePreview();
        RefreshLocal();
        UpdatePreview();
        Address.TextChanged += (_,_) => { if (!sharingPage && !launching) SetMessage(""); };
        ClientPassword.TextChanged += (_,_) => { if (passwordMode && !sharingPage && !launching && !string.IsNullOrEmpty(ClientPassword.Text)) SetMessage(""); };
        Closing += (_,e) =>
        {
            if (HideToTray(e)) return;
            closed=true;
            toolbar?.Dispose();
            closing.Cancel();
            ClientPassword.Text=HostPassword.Text="";
            ClientOtp.Text=InternetPassword.Text="";
            ClearEnrollment();
            directSession?.Dispose();
            SavePreferences();
            StopSharing();
            if (player is {HasExited:false} proc)
            {
                try { if (!proc.CloseMainWindow() || !proc.WaitForExit(1600)) { proc.Kill(); proc.WaitForExit(1500); } }
                catch (Exception) when (proc.HasExited) { }
            }
            activeSession?.Dispose();
        };
        KeyDown += (_,e) => { if (e.Key==Key.Escape && Overlay.IsVisible) { HideDialog(); e.Handled=true; } };
#if DEBUG
        if (Environment.GetEnvironmentVariable("PRISM_PREVIEW") is string dir)
        {
            async void PreviewOpened(object? sender,EventArgs e)
            {
                Opened-=PreviewOpened;
                await RenderChecks(dir);
            }
            Opened+=PreviewOpened;
        }
#endif
    }

    static bool ViewerHasScreens()
    {
        try
        {
            var info=Path.Combine(Path.GetDirectoryName(Engines.MacViewer)!,"..","Info.plist");
            return File.ReadAllBytes(info).AsSpan().IndexOf("PrismLinkControlsVersion"u8)>=0;
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException) { return false; }
    }

    void CheckViewer()
    {
        ViewerHelp.IsVisible=OperatingSystem.IsMacOS() && !sharingPage && !ViewerHasScreens();
    }


    string? viewerState;
    bool viewerStarted, panelShown, scrollReceived;
    void ReadViewerStatus()
    {
        if(viewerState!=null)
        {
            viewerStarted=true;
            panelShown=File.Exists(Path.Combine(viewerState,"PRISM_PANEL_READY"));
            scrollReceived=File.Exists(Path.Combine(viewerState,"PRISM_SCROLL_READY"));
        }
        ViewerStatus.IsVisible=OperatingSystem.IsMacOS() && !sharingPage;
        if(!ViewerStatus.IsVisible) return;
        ViewerStatus.Text=!File.Exists(Engines.MacViewer) ? Lang.Text("请安装 PrismViewer","Install PrismViewer") :
            !ViewerHasScreens() ? Lang.Text("双屏切换需要更新 PrismViewer","Update PrismViewer to switch screens") :
            !viewerStarted ? Lang.Text("PrismViewer 已就绪","PrismViewer ready") :
            Lang.Text("PrismViewer   ·   "+(panelShown?"工具栏已显示":"工具栏未确认")+"   ·   "+(scrollReceived?"已收到滚动":"未收到滚动"),
                      "PrismViewer   ·   "+(panelShown?"Toolbar shown":"Toolbar unconfirmed")+"   ·   "+(scrollReceived?"Scroll received":"No scroll yet"));
    }

    void ViewerHelpClick(object? sender,RoutedEventArgs e) =>
        SetMessage(Lang.Text("打开 PrismViewer-1.2.4.dmg，将新版拖入「应用程序」并替换旧版。","Open PrismViewer-1.2.4.dmg and replace PrismViewer in Applications."));

    void ChangeLanguage(object? sender,RoutedEventArgs e)
    {
        prefs.English=!prefs.English;
        UiStrings.Apply(prefs.English);
        UpdateTray();
        RefreshDisplay();
        LanguageText.Text=Lang.English?"中文":"English";
        Title=host==null?Lang.Text("PrismLink  ·  远程桌面","PrismLink  ·  Remote Desktop"):
            status.Streaming?Lang.Text("PrismLink  ·  正在传输桌面","PrismLink  ·  Streaming"):Lang.Text("PrismLink  ·  共享已开启","PrismLink  ·  Sharing");
        UpdatePreview();
        if (sharingPage)
        {
            Animation.Content=Pattern.IsVisible?Lang.Text("结束测试","End test"):Lang.Text("动态测试","Motion test");
            UpdateHost();
        }
        SetMessage("");
        SavePreferences();
    }

    static Preferences LoadPreferences()
    {
#if DEBUG
        if (Environment.GetEnvironmentVariable("PRISM_PREVIEW")!=null) return new() { English=Environment.GetEnvironmentVariable("PRISM_EN")=="1" };
#endif
        try
        {
            var data=JsonSerializer.Deserialize<Preferences>(File.ReadAllText(PrefsPath));
            if (data is { Preset: >=0 and <=3, Codec: >=0 and <=3, Rate: >=10 and <=250 }) return data;
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) {}
        return new();
    }

    void RestoreQuality()
    {
        selectedPreset=prefs.Preset;
        Codec.SelectedIndex=prefs.Codec;
        Windowed.IsChecked=prefs.Windowed;
        Stats.IsChecked=prefs.Stats;
        Latency.IsChecked=prefs.LowLatency;
        FullColor.IsChecked=prefs.FullColor;
        ScrollSpeed.Value=Math.Clamp(prefs.ScrollPercent,10,100);
        ScrollLabel.Text=(int)ScrollSpeed.Value+"%";
        Rate.Value=prefs.Rate;
    }

    void SavePreferences()
    {
#if DEBUG
        if (Environment.GetEnvironmentVariable("PRISM_PREVIEW")!=null) return;
#endif
        prefs.Address = Network.PrivateAddress(Address.Text?.Trim()) ? Address.Text!.Trim() : "";
        try { File.WriteAllText(PrefsPath,JsonSerializer.Serialize(prefs)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { SetMessage(Lang.Text("无法保存偏好，设置仅本次生效。", "Could not save preferences. Changes apply to this session only."),true); }
    }

    void RefreshDisplay()
    {
        var display=Display.Info();
        DisplayInfo.Text=display;
        RailDisplay.Text=display.Replace("  ·  "," · ");
    }

    void RefreshLocal()
    {
        RefreshDisplay();
        ReadViewerStatus();
        if(OperatingSystem.IsMacOS() && Machine.IsVisible) DisplayDirect(ClashDirect.Inspect(ClashDirect.ScriptPath));
        if (passwordAccess!=null) return;
        string? selected=(Links.SelectedItem as LocalLink)?.Ip;
        var links=Network.Links();
        Links.ItemsSource=links;
        Links.SelectedItem=links.FirstOrDefault(x=>x.Ip==selected) ?? links.FirstOrDefault();
        LinkInfo.Text=links.FirstOrDefault() is {} link ? link.Name + (link.Speed>0?"  ·  "+link.SpeedLabel:"") : Lang.Text("未检测到内网", "No LAN detected");
    }

    void RefreshClick(object? sender,RoutedEventArgs e)
    {
        if (passwordAccess!=null) { SetMessage(Lang.Text("停止共享后可更换密码连接使用的地址。", "Stop sharing before changing the password connection address.")); return; }
        RefreshLocal();
        if (!Overlay.IsVisible) SetMessage(Lang.Text("已刷新本机地址。", "Local address refreshed."));
    }

    void SetMessage(string text, bool error=false, bool ok=false)
    {
        Feedback.IsVisible=sharingPage && text.Length>0;
        var target=sharingPage ? Message : ClientHint;
        target.Text=!sharingPage && text.Length==0 ? internetMode?Lang.Text("两台电脑通过 P2P 直连，桌面流量不经过中继。","Connect directly over P2P. No relay is used."):passwordMode?Lang.Text("输入对方的 IPv4 地址和本次共享密码。", "Enter the host IPv4 address and sharing password."):Lang.Text("请先在对方电脑上开启「共享本机」。", "Start sharing on the remote computer first.") : text;
        ToolTip.SetTip(target,text.Length>0 ? text : null);
        target.Foreground=Brush.Parse(error?"#B83F2D":ok?"#087A66":"#586A84");
    }

    void UpdateLayoutMode()
    {
        bool narrow=Bounds.Width<800;
        bool dense=Bounds.Height<603;
        Main.Classes.Set("narrow",narrow);
        Main.Classes.Set("short",dense);
        Side.Width=narrow ? 80 : Math.Clamp(Bounds.Width*.273,252,298);
        Brand.Margin=new Thickness(narrow?21:27,0);
        BrandText.IsVisible=ControlLabel.IsVisible=ShareLabel.IsVisible=InfoText.IsVisible=InfoChevron.IsVisible=!narrow;
        Artwork.Opacity=narrow ? .42 : .78;
        Header.Height=44;
        Footer.Height=dense?60:78;
        MotionBox.Height=dense?72:109;
    }

    void ModeClick(object? sender,RoutedEventArgs e)
    {
        if (launching || sharingPage) return;
        if (sender is Button current && current.Classes.Contains("selected")) return;
        internetMode=sender==InternetMode;
        if (sender==CodeMode || sender==PasswordMode) lanPassword=sender==PasswordMode;
        passwordMode=lanPassword || internetMode;
        LanMode.Classes.Set("selected",!internetMode);
        LanEntry.IsVisible=LanAuth.IsVisible=AddressLabel.IsVisible=!internetMode;
        DeviceRow.IsVisible=OtpField.IsVisible=CodeLabel.IsVisible=PassLabel.IsVisible=internetMode;
        PasswordRow.IsVisible=passwordMode;
        PairRow.IsVisible=!passwordMode;
        CodeMode.Classes.Set("selected",!passwordMode);
        PasswordMode.Classes.Set("selected",passwordMode&&!internetMode);
        InternetMode.Classes.Set("selected",internetMode);
        ClientPassword.Text=ClientOtp.Text="";
        SetMessage("");
        UpdateLayoutMode();
        if (internetMode) DeviceCode.Focus();
        else if (passwordMode && Network.PrivateAddress(Address.Text?.Trim())) ClientPassword.Focus();
        else Address.Focus();
    }

    void UpdatePreview()
    {
        var p=Profile.All[selectedPreset];
        for (int i=0;i<profiles.Length;i++) profiles[i].Classes.Set("selected",i==selectedPreset);
        RateLabel.Text=(int)Rate.Value+" Mbps";
        PixelSize.Text=p.Size.Replace("x"," × ");
        var current=Profile.All[prefs.Preset];
        QualityLabel.Text=$"{current.Name}  ·  {current.Fps} FPS";
        ToolTip.SetTip(Quality, $"{Lang.Text("画质设置", "Stream settings")}  ·  {prefs.Rate} Mbps  ·  {(prefs.Windowed?Lang.Text("窗口", "Window"):Lang.Text("全屏", "Full screen"))}");
    }

    void TabClick(object? sender,RoutedEventArgs e)
    {
        if (sharingPage==(sender==ShareTab)) return;
        sharingPage=sender==ShareTab;
        Footer.IsVisible=!sharingPage;
        FormScroll.Offset=default;
        CheckViewer();
        ClientPassword.Text=HostPassword.Text=InternetPassword.Text=ClientOtp.Text="";
        if(!sharingPage) ClearEnrollment();
        else if(internetSharing) LoadAuthenticator(false);
        Motion(false);
        ControlTab.Classes.Set("selected",!sharingPage);
        ShareTab.Classes.Set("selected",sharingPage);
        ClientPage.IsVisible=!sharingPage;
        HostPage.IsVisible=sharingPage;
        if(sharingPage) { RefreshLocal(); UpdateHost(); }
        UpdateLayoutMode();
        SetMessage("");
    }

    void ToggleMotion(object? sender,RoutedEventArgs e) => Motion(!Pattern.IsVisible);
    void Motion(bool on)
    {
        MotionBox.IsVisible=on;
        Animation.Content=on?Lang.Text("结束测试", "End test"):Lang.Text("动态测试", "Motion test");
        Pattern.Toggle(on);
    }

    void OpenSettings(object? sender,RoutedEventArgs e) => ShowDialog(PanelKind.Quality);
    void OpenHelp(object? sender,RoutedEventArgs e) => ShowDialog(PanelKind.Help);
    void OpenInfo(object? sender,RoutedEventArgs e) => ShowDialog(PanelKind.Info);
    bool updatingDirect;
    DirectState displayedDirect;
    void DisplayDirect(DirectState state)
    {
        displayedDirect=state;
        DirectCard.IsVisible=state!=DirectState.Missing;
        DirectTitle.Text=Lang.Text("Clash Verge 直连","Clash Verge routing");
        DirectToggle.IsVisible=state is DirectState.Available or DirectState.Installed;
        DirectToggle.IsEnabled=!updatingDirect && !launching && host==null && player==null;
        DirectToggle.Content=state==DirectState.Installed ? Lang.Text("移除直连","Remove rules") : Lang.Text("启用直连","Enable direct");
        DirectNote.Text=state switch {
            DirectState.External=>Lang.Text("已有手动添加的直连脚本，已保留。","Existing manual script preserved."),
            DirectState.Conflict=>Lang.Text("无法安全修改自定义脚本，原文件已保留。","Custom script could not be safely updated. Original preserved."),
            _ when updatingDirect=>Lang.Text("正在应用设置…","Applying changes…"),
            _ when !DirectToggle.IsEnabled=>Lang.Text("请先结束连接或共享，再修改直连规则。","End the session or stop sharing before changing rules."),
            DirectState.Installed=>Lang.Text("已写入规则。移除时会重启运行中的 Clash，网络可能短暂中断。","Rules installed. Removal restarts Clash if running and may interrupt connections."),
            _=>Lang.Text("在规则模式下直连内网远控端口。将备份全局脚本并重启运行中的 Clash，网络可能短暂中断。","Direct LAN streaming in Rule mode. Backs up the global script and restarts Clash if running. Connections may briefly drop.")
        };
    }

    async void ToggleDirect(object? sender,RoutedEventArgs e)
    {
        if(!OperatingSystem.IsMacOS() || updatingDirect || launching || host!=null || player!=null) return;
        var path=ClashDirect.ScriptPath;
        var state=ClashDirect.Inspect(path);
        bool enable=state==DirectState.Available;
        if(state!=displayedDirect || state is not (DirectState.Available or DirectState.Installed))
        { DisplayDirect(state); return; }
        updatingDirect=true;
        DisplayDirect(state);
        var saved=false;
        string? notice=null;
        try
        {
            ClashDirect.Change(path,Path.Combine(Engines.Home,"ClashBackups"),enable);
            saved=true;
            if(!await ClashDirect.RestartIfRunning()) notice=RestartHint();
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            notice=saved?RestartHint():Lang.Text("未能保存，请检查脚本是否可写。","Could not save. Check script write access.");
        }
        finally
        {
            updatingDirect=false;
            DisplayDirect(ClashDirect.Inspect(path));
            if(notice!=null) DirectNote.Text=notice;
        }
        static string RestartHint()=>Lang.Text("规则已更新，请退出并重新打开 Clash Verge。","Rules updated. Quit and reopen Clash Verge to apply.");
    }

    void ShowDialog(PanelKind kind)
    {
        Settings.IsVisible=kind==PanelKind.Quality;
        Machine.IsVisible=RefreshInfo.IsVisible=kind==PanelKind.Info;
        Instructions.IsVisible=kind==PanelKind.Help;
        DialogTitle.Text=kind==PanelKind.Quality?Lang.Text("画质设置", "Stream settings"):kind==PanelKind.Info?Lang.Text("本机状态", "Device info"):Lang.Text("使用指南", "Help");
        Accept.Content=Settings.IsVisible?Lang.Text("应用设置", "Apply settings"):Lang.Text("完成", "Done");
        if (Machine.IsVisible)
        {
            RefreshLocal();
            LocalLabel.Text=sharingPage?Lang.Text("编码方式", "Encoder"):Lang.Text("解码方式", "Decoder");
            LocalValue.Text=sharingPage?Lang.Text("自动选择", "Automatic"):Lang.Text("硬件解码", "Hardware decoding");
            Shortcut.Text=sharingPage&&internetSharing?Lang.Text("外网模式仅允许已验证的直连，未启用中继。","Authenticated P2P only. Relay is off."):sharingPage?Lang.Text("密码连接限所选 IPv4 地址，串流服务监听本机 IPv4 接口。请只在可信网络中开启共享。", "Password access uses the selected IPv4 address. Streaming listens on local IPv4 interfaces. Use trusted networks only."):
                Lang.Text("Ctrl + Alt + Shift + S     查看帧率与丢帧\nCtrl + Alt + Shift + Q     退出远程桌面", "Ctrl + Alt + Shift + S     Frame rate and losses\nCtrl + Alt + Shift + Q     Disconnect");
        }
        MacNote.IsVisible=OperatingSystem.IsMacOS();
        LiveInfo.IsEnabled=false;
        Overlay.IsVisible=true;
        DialogScroll.Offset=default;
        Accept.Focus();
    }

    void CloseOverlay(object? sender,RoutedEventArgs e)
    {
        if (sender==Accept && Settings.IsVisible)
        {
            prefs.Preset=selectedPreset;
            prefs.Rate=(int)Rate.Value;
            prefs.Codec=Codec.SelectedIndex;
            prefs.Windowed=Windowed.IsChecked==true;
            prefs.Stats=Stats.IsChecked==true;
            prefs.LowLatency=Latency.IsChecked==true;
            prefs.FullColor=FullColor.IsChecked==true;
            prefs.ScrollPercent=(int)ScrollSpeed.Value;
            SavePreferences();
        }
        HideDialog();
    }
    void HideDialog()
    {
        if(updatingDirect) return;
        Overlay.IsVisible=false;
        LiveInfo.IsEnabled=true;
        if(Settings.IsVisible) { RestoreQuality(); UpdatePreview(); }
        if (!sharingPage && internetMode) DeviceCode.Focus();
        else if (!sharingPage && passwordMode && Network.PrivateAddress(Address.Text?.Trim())) ClientPassword.Focus();
        else if (!sharingPage) Address.Focus();
        else if (RequestRow.IsVisible) Pin.Focus();
        else if (host!=null) LiveInfo.Focus();
        else StartStop.Focus();
    }

    void Busy(bool busy)
    {
        launching=busy;
        Language.IsEnabled=!busy;
        ControlTab.IsEnabled=!sharingPage || (!busy && host==null);
        ShareTab.IsEnabled=sharingPage || !busy;
        ClientPage.IsEnabled=Quality.IsEnabled=!busy;
        StartStop.IsEnabled=!busy;
        HostPassword.IsEnabled=!busy;
        ShareModes.IsEnabled=InternetSetup.IsEnabled=!busy;
        Links.IsEnabled=!busy && passwordAccess==null;
    }

    async Task<bool> ProbeTarget()
    {
        string ip=Address.Text?.Trim()??"";
        SetMessage(Lang.Text("正在检测共享服务…", "Checking host…"));
        try
        {
            var elapsed=await Network.ProbeAsync(ip);
            SetMessage(Lang.Text($"主机可达，服务响应 {elapsed} ms。", $"Host reachable in {elapsed} ms. ")+(passwordMode?Lang.Text("请用共享密码连接。", "Enter the sharing password."):Lang.Text("首次连接请先配对。", "Pair before connecting for the first time.")),ok:true);
            return true;
        }
        catch (ArgumentException ex) { SetMessage(ex.Message,true); }
        catch { SetMessage(Lang.Text("未找到共享服务。请核对地址、共享状态和被控端的防火墙权限。", "Host unavailable. Check the IP address, sharing status and firewall."),true); }
        return false;
    }
    void AddressKey(object? sender, KeyEventArgs e)
    {
        if(e.Key!=Key.Enter || launching) return;
        e.Handled=true;
        if(passwordMode) ClientPassword.Focus();
        else ProbeClick(null,e);
    }
    void PasswordKey(object? sender, KeyEventArgs e)
    {
        if(e.Key!=Key.Enter || launching || !passwordMode) return;
        e.Handled=true;
        if(internetMode && sender==ClientPassword) { ClientOtp.Focus(); return; }
        ClientClick(Connect,e);
    }
    async void ProbeClick(object? sender,RoutedEventArgs e)
    {
        Busy(true);
        try { await ProbeTarget(); }
        finally { Busy(false); }
    }

    async void ClientClick(object? sender,RoutedEventArgs e)
    {
        if (launching || host!=null) return;
        bool pair=sender==Pair;
        if (passwordMode && pair) return;
        string password=ClientPassword.Text??"";
        string code=InternetOptions.Normalize(DeviceCode.Text);
        string otp=ClientOtp.Text??"";
        if(internetMode && !InternetOptions.Valid(code))
        {
            SetMessage(Lang.Text("请输入对方的 12 位设备码。","Enter the host's 12-digit code."),true);
            DeviceCode.Focus();
            return;
        }
        if(passwordMode && !PasswordAccess.Valid(password))
        {
            SetMessage(Lang.Text("请输入 10 到 64 位的共享密码。", "Enter a sharing password of 10 to 64 characters."),true);
            ClientPassword.Focus();
            return;
        }
        if(internetMode && !InternetAuthenticator.Format(otp))
        {
            SetMessage(Lang.Text("请输入手机验证器当前的六位动态码。","Enter the current six digits from your authenticator."),true);
            ClientOtp.Focus();
            return;
        }
        Busy(true);
        PasswordSession? session=null;
        InternetSession? direct=null;
        using var monitorStop=CancellationTokenSource.CreateLinkedTokenSource(closing.Token);
        try
        {
            SavePreferences();
            var macViewer=OperatingSystem.IsMacOS()?Engines.Prepare(false):null;
            if((!internetMode && !await ProbeTarget()) || closed) return;
            SetMessage(Lang.Text("正在准备控制端…", "Preparing viewer…"));
            var exe=macViewer ?? await Task.Run(()=>Engines.Prepare(false));
            if(closed) return;
            string state=Engines.ClientState;
            if(internetMode)
            {
                var options=InternetOptions.Production();
                ClientPassword.Text=ClientOtp.Text="";
                SetMessage(Lang.Text("正在查找设备…","Looking up device…"));
                direct=new InternetSession();
                var progress=new Progress<InternetStage>(stage=>
                {
                    if(closed || player!=null || !launching) return;
                    SetMessage(stage==InternetStage.Checking?Lang.Text("正在验证密码和动态码…","Checking password and authenticator…"):
                        stage==InternetStage.RetryingDirect?Lang.Text("首轮未连通，正在换 UDP 端口重试…","Retrying with new UDP ports…"):
                        Lang.Text("验证通过，正在建立 P2P 直连…","Verified. Connecting directly…"));
                });
                await Task.Run(()=>direct.Open(options,code,password,otp,Path.Combine(Engines.Home,"Temporary"),
                    ((IProgress<InternetStage>)progress).Report,closing.Token));
                password=otp="";
                if(closed) return;
                directSession=direct;
                state=direct.State;
            }
            var args=prefs.Command(pair,direct?.HostId);
            if(passwordMode && !internetMode)
            {
                ClientPassword.Text="";
                SetMessage(Lang.Text("正在验证共享密码…", "Checking password…"));
                session=new PasswordSession();
                await Task.Run(()=>session.OpenAsync(prefs.Address,password,Path.Combine(Engines.Home,"Temporary"),closing.Token));
                password="";
                if (closed) return;
                activeSession=session;
                state=session.State;
                args[1]=session.HostId.ToString("D");
            }
            long started=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            using var proc=Engines.StartClient(exe,state,args,prefs.ScrollPercent);
            if(!pair && OperatingSystem.IsMacOS()) viewerState=state;
            player=proc;
            if(!pair && OperatingSystem.IsWindows()) toolbar=StreamToolbar.Attach(proc);
            SetMessage(pair?Lang.Text("请在被控端输入 Moonlight 显示的四位验证码。", "Enter the four-digit Moonlight PIN on the host."):Lang.Text("鼠标移到画面顶部中央，可切换屏幕、全屏或窗口。", "Move to the top center of the stream to switch screens or display modes."),ok:true);
            if(direct!=null) SetMessage(Lang.Text("P2P 已直连，未使用中继。鼠标移到顶部可打开工具栏。","Direct P2P, no relay. Move to the top for controls."),ok:true);
            var exit=proc.WaitForExitAsync();
            if(session!=null || direct!=null)
            {
                var monitor=direct!=null?direct.Ended.WaitAsync(monitorStop.Token):session!.MonitorAsync(monitorStop.Token);
                await Task.WhenAny(monitor,exit);
                monitorStop.Cancel();
                try { await monitor; }
                catch(Exception ex) when(ex is IOException or OperationCanceledException or ObjectDisposedException or System.Net.Sockets.SocketException) {}
                if(!proc.HasExited && !closed)
                {
                    if(!proc.CloseMainWindow() || !proc.WaitForExit(1500)) proc.Kill();
                    await exit;
                    SetMessage(Lang.Text("连接已断开，请确认共享状态后重试。", "Disconnected. Check the host and try again."),true);
                    return;
                }
            }
            await exit;
            SetMessage(pair?Lang.Text("请确认配对结果。成功后点击「连接桌面」。", "Check the pairing result. If successful, click Connect."):SessionSummary(started,state));
        }
        catch (Exception ex) { if(!closed) SetMessage(ex.Message,true); }
        finally
        {
            if(viewerState!=null) { ReadViewerStatus(); viewerState=null; }
            session?.Dispose();
            direct?.Dispose();
            directSession=null;
            activeSession=null;
            toolbar?.Dispose();
            toolbar=null;
            player=null;
            Busy(false);
            if(passwordMode && !closed) ClientPassword.Focus();
        }
    }

    static string SessionSummary(long started,string state)
    {
        var log=Directory.GetFiles(state,"Moonlight-*.log").OrderDescending().FirstOrDefault();
        if (log!=null && File.GetLastWriteTimeUtc(log)>=DateTimeOffset.FromUnixTimeSeconds(started).UtcDateTime)
        {
            var lines=string.Join('\n',File.ReadLines(log).TakeLast(150));
            string Read(string field) => Regex.Match(lines,field+@": ([\d.]+)").Groups[1].Value;
            var fps=Read("Rendering frame rate");
            var incoming=Read("Incoming frame rate from network");
            var loss=Read("Frames dropped by your network connection");
            if (fps!="" && incoming!="" && loss!="") return Lang.Text($"本次会话平均接收 {incoming} FPS，渲染 {fps} FPS，网络丢帧 {loss}%。", $"Received {incoming} FPS, rendered {fps} FPS, network loss {loss}%.");
        }
        return Lang.Text("串流窗口已关闭。若未连接成功，请检查共享状态和画质设置。", "Stream closed. If it failed, check sharing and quality settings.");
    }

    async void CopyIp(object? sender,RoutedEventArgs e)
    {
        try
        {
            if (Links.SelectedItem is LocalLink link && Clipboard!=null)
            { await Clipboard.SetTextAsync(link.Ip); SetMessage(Lang.Text("已复制本机地址。", "Local address copied."),ok:true); }
            else SetMessage(Lang.Text("请先检查网络连接。", "Check your network connection."),true);
        }
        catch { SetMessage(Lang.Text("无法写入剪贴板，请手动复制地址。", "Clipboard unavailable. Copy the address manually."),true); }
    }
    void UpdateHost() => RenderHost(host!=null);

    void RenderHost(bool active)
    {
        bool pending=status.Pending.Length>0;
        bool ready=active && !launching;
        bool connected=status.Streaming;
        ActiveBar.IsVisible=active;
        HostPage.Classes.Set("setup",!active);
        Main.Margin=new Thickness(0,0,0,active?64:0);
        Overlay.Margin=new Thickness(0,0,0,active?64:0);
        string state=connected?Lang.Text("正在传输桌面", "Streaming"):ready?Lang.Text("共享已开启", "Sharing on"):Lang.Text("正在启动共享", "Starting sharing");
        StatusLight.Fill=Brush.Parse(connected?"#DF4255":ready?"#0B9B78":"#D88D20");
        LiveStatus.Text=Lang.Text($"{state}   ·   已授权 {status.Trusted} 台设备", $"{state}   ·   Trusted {status.Trusted}")+(passwordAccess!=null?Lang.Text("   ·   密码已启用", "   ·   Password on"):"");
        HostTitle.Text=pending?Lang.Text("确认配对请求", "Review pairing request"):!active?Lang.Text("共享这台电脑", "Share this computer"):
            !ready?Lang.Text("正在启动共享", "Starting sharing"):connected?Lang.Text("正在共享桌面", "Sharing desktop"):status.Trusted>0 || passwordAccess!=null?Lang.Text("等待连接", "Waiting for connection"):Lang.Text("等待对方配对", "Waiting for pairing");
        HostHint.Text=pending?Lang.Text("请核对请求来源，只允许你信任的设备控制本机。", "Verify the source. Allow only devices you trust."):
            !active?Lang.Text("连接后，对方可查看屏幕、听到系统声音并操作键鼠。", "Viewers can see, hear and control this computer."):
            !ready?Lang.Text("正在检测本机的硬件编码器…", "Checking hardware encoder…"):connected?Lang.Text("停止共享会断开所有连接，并清除本次授权。", "Stopping sharing disconnects everyone and revokes access."):
            passwordAccess!=null?Lang.Text("对方可以用密码直接连接，也可以通过验证码配对。", "Viewers can use a password or pair with a PIN."):
            status.Trusted>0?Lang.Text("对方现在可以点击「连接桌面」。", "The viewer can now click Connect."):Lang.Text("仅限验证码连接。请对方输入本机地址，点击「配对设备」。", "PIN only. Ask the viewer to enter this address and click Pair device.");
        if (pending) Motion(false);
        RequestRow.IsVisible=pending;
        LocalAddress.IsVisible=!pending;
        StartStop.IsVisible=!active;
        HostPasswordRow.IsVisible=!active;
        DrawInternetHost(active);
        UpdateLayoutMode();
        Decline.IsEnabled=Requests.IsEnabled=Pin.IsEnabled=Approve.IsEnabled=pending && !approving;
        if (!pending) Pin.Text="";
    }

    void RequestChanged(object? sender,SelectionChangedEventArgs e) => Pin.Text="";
    void ChangeStatus(HostStatus next)
    {
        if(status.Trusted==next.Trusted && status.Streaming==next.Streaming && next.Pending.SequenceEqual(status.Pending)) return;
        string? selected=(Requests.SelectedItem as PendingPair)?.Id;
        status=next;
        Requests.ItemsSource=next.Pending;
        Requests.SelectedItem=next.Pending.FirstOrDefault(x=>x.Id==selected)??next.Pending.FirstOrDefault();
        UpdateHost();
        Title=next.Streaming?Lang.Text("PrismLink  ·  正在传输桌面", "PrismLink  ·  Streaming"):Lang.Text("PrismLink  ·  共享已开启", "PrismLink  ·  Sharing");
        if (!approving) SetMessage("");
        if (next.Pending.Length>0 && !Overlay.IsVisible) Pin.Focus();
    }

    async void HostClick(object? sender,RoutedEventArgs e)
    {
        if(host!=null) { StopSharing(); return; }
        if(launching) return;
        string password=(internetSharing?InternetPassword.Text:HostPassword.Text)??"";
        if(internetSharing && !PasswordAccess.Valid(password))
        {
            SetMessage(Lang.Text("外网共享需要 10 至 64 位密码。","Internet sharing requires a 10–64 character password."),true);
            InternetPassword.Focus();
            return;
        }
        if(password.Length>0 && !PasswordAccess.Valid(password))
        {
            SetMessage(Lang.Text("密码至少 10 位，首尾空格不计。留空可只用验证码。", "Use at least 10 characters or leave blank for PIN only."),true);
            HostPassword.Focus();
            return;
        }
        string address=(Links.SelectedItem as LocalLink)?.Ip??"";
        if(!internetSharing && password.Length>0 && !Network.PrivateAddress(address))
        {
            SetMessage(Lang.Text("请先选择本机内网 IPv4 地址。", "Select a local IPv4 address first."),true);
            return;
        }
        InternetOptions? options=null;
        if(internetSharing)
        {
            try { options=InternetOptions.Production(); }
            catch(IOException ex) { SetMessage(ex.Message,true); return; }
            if(!ConfirmBinding()) return;
        }
        Busy(true);
        SharedDesktop? current=null;
        SetMessage(Lang.Text("正在准备共享并检测硬件编码器…", "Preparing sharing and checking the hardware encoder…"));
        try
        {
            var exe=await Task.Run(()=>Engines.Prepare(true));
            if (closed) return;
            current=host=new SharedDesktop(exe,internet:internetSharing);
            UpdateTray();
            HostPassword.Text=InternetPassword.Text="";
            UpdateHost();
            SetMessage("");
            var wait=Stopwatch.StartNew();
            while(host==current)
            {
                if(current.Process.HasExited) throw new IOException(Lang.Text("共享进程已退出，请检查端口冲突和录屏权限。", "Host exited. Check ports and screen recording permissions."));
                try
                {
                    var initial=await current.Api.StatusAsync();
                    if(host!=current) return;
                    ChangeStatus(initial);
                    break;
                }
                catch (HttpRequestException ex) when(ex.StatusCode==null && wait.Elapsed.TotalSeconds<25)
                { await Task.Delay(450); }
            }
            if (host!=current) return;
            if (options!=null)
            {
                internetAccess=new InternetAccess(current.Api,options,enrollment!,password);
                enrollment=null;
                password="";
            }
            else if (password.Length>0)
            {
                passwordAccess=new PasswordAccess(current.Api,address,password);
                password="";
            }
            Busy(false);
            Title=Lang.Text("PrismLink  ·  共享已开启", "PrismLink  ·  Sharing");
            UpdateHost();
            SetMessage("");
            int failures=0;
            while(host==current)
            {
                await Task.Delay(1150);
                if(host!=current) return;
                if(current.Process.HasExited) throw new IOException(Lang.Text("共享进程意外退出。", "Host stopped unexpectedly."));
                if(passwordAccess?.Failed==true) throw new IOException(Lang.Text("密码服务异常，共享已关闭。", "Password service failed. Sharing stopped."));
                if(internetAccess is {} online)
                {
                    if(online.Stage==InternetStage.Failed) throw new IOException(Lang.Text("外网配对中断，请检查网络后重新开启共享。","Pairing service unavailable. Check the network and restart sharing."));
                    if(online.Stage!=displayedStage) { UpdateHost(); SetMessage(""); }
                }
                if(approving) continue;
                try
                {
                    var latest=await current.Api.StatusAsync();
                    if(host==current && !approving) ChangeStatus(latest);
                    failures=0;
                }
                catch (HttpRequestException) when (++failures<3) {}
            }
        }
        catch(Exception ex)
        {
            if(closed || current!=host) return;
            StopSharing();
            SetMessage(Lang.Text("开启或维护共享失败。", "Sharing failed. ")+ex.Message,true);
        }
        finally { if (host==null) Busy(false); }
    }
    void StopSharing()
    {
        var current=host;
        if(current==null) return;
        host=null;
        UpdateTray();
        internetAccess?.Dispose();
        internetAccess=null;
        displayedStage=null;
        if(!closed && internetSharing) LoadAuthenticator(false);
        passwordAccess?.Dispose();
        passwordAccess=null;
        HostPassword.Text="";
        if (Overlay.IsVisible) HideDialog();
        Motion(false);
        Title=Lang.Text("PrismLink  ·  远程桌面", "PrismLink  ·  Remote Desktop");
        approving=false;
        try { current.Dispose(); SetMessage(Lang.Text("共享已停止，本次授权已清除。", "Sharing stopped. All access revoked.")); }
        catch(Exception ex) { SetMessage(Lang.Text("清理异常，请检查 Sunshine 是否退出。", "Cleanup failed. Check whether Sunshine is still running. ")+ex.Message,true); }
        status=new([],0);
        Requests.ItemsSource=null;
        Busy(false);
        UpdateHost();
    }
    void PinKey(object? sender,KeyEventArgs e) { if (e.Key==Key.Enter) ApproveClick(null,e); }
    async void ApproveClick(object? sender,RoutedEventArgs e)
    {
        if(approving || host is not {} current || Requests.SelectedItem is not PendingPair pending) return;
        var code=Pin.Text?.Trim()??"";
        bool deny=sender==Decline;
        if (!deny && (code.Length!=4 || !code.All(char.IsAsciiDigit))) {SetMessage(Lang.Text("请输入四位数字。", "Enter four digits."),true);return;}
        approving=true; Pin.Text=""; UpdateHost();
        SetMessage(Lang.Text("正在验证配对…", "Verifying PIN…"));
        try
        {
            bool ok=await (deny?current.Api.DeclineAsync(pending.Id):current.Api.ApproveAsync(pending.Id,code));
            if(host!=current) return;
            var next=await current.Api.StatusAsync();
            if (host!=current) return;
            ChangeStatus(next);
            SetMessage(deny?Lang.Text("未授权新设备。", "Request denied."):ok?Lang.Text("已完成配对，请在控制端点击「连接桌面」。", "Paired. Click Connect on the viewer."):Lang.Text("配对未通过，请重新发起配对。", "Pairing failed. Please try again."),!ok,ok);
        }
        catch { if (host==current) SetMessage(Lang.Text("配对超时或请求已失效，请重试。", "Pairing timed out or expired. Try again."),true); }
        finally { if (host==current) { approving=false; UpdateHost(); } }
    }

#if DEBUG
    async Task RenderChecks(string dir)
    {
        static void Verify(bool ok, string scenario)
        {
            if (!ok) throw new InvalidOperationException("UI check failed: "+scenario);
        }
        async Task Picture(string file, int scale=1)
        {
            await Task.Delay(280);
            using var bmp=new Avalonia.Media.Imaging.RenderTargetBitmap(new((int)Bounds.Width*scale,(int)Bounds.Height*scale),new(96*scale,96*scale));
            bmp.Render(this);
            bmp.Save(Path.Combine(dir,file+".png"));
        }
        foreach (var weight in new[] { FontWeight.Normal, FontWeight.Medium, FontWeight.SemiBold })
        {
            var face=new Typeface(FontFamily, FontStyle.Normal, weight).GlyphTypeface;
            Verify(face.FamilyName=="PrismLink Sans" && face.Weight==weight, $"embedded font {weight}");
            Verify("远程连接4K × 120 FPS".All(c=>face.GetGlyph(c)!=0), $"UI glyphs {weight}");
            Verify("0123456789".Select(c=>face.GetGlyphAdvance(face.GetGlyph(c))).Distinct().Count()==1, $"tabular digits {weight}");
        }
        using(var bar=new StreamToolbar()) await bar.CheckPreview(dir);
        Verify(tray is { IsVisible:true,Icon:not null } && tray.Menu?.Items.Count==3,"tray startup");
        var firstTray=tray;
        var initial=Lang.English;
        ChangeLanguage(null,new RoutedEventArgs());
        Verify(initial!=Lang.English && ConnectText.Text==Lang.Text("连接桌面","Connect"),"switch language");
        Verify(trayOpen.Header==Lang.Text("打开 PrismLink","Open PrismLink"),"tray language");
        ChangeLanguage(null,new RoutedEventArgs());
        WindowState=WindowState.Minimized;
        await Task.Delay(250);
        RestoreWindow();
        await Task.Delay(280);
        Verify(WindowState==WindowState.Normal && IsVisible,"restore from tray");
        Address.Text="192.168.1.28";
        Close();
        Verify(!IsVisible && !closed && !closing.IsCancellationRequested && tray==firstTray,"close hides without cleanup");
        RestoreWindow();
        Verify(IsVisible && tray==firstTray && Address.Text=="192.168.1.28","restore same window and draft");
        Address.Text="";
        if (OperatingSystem.IsWindows())
        {
            Close();
            using var signal=EventWaitHandle.OpenExisting(Program.RestoreEventName);
            signal.Set();
            for (int i=0;i<40 && !IsVisible;i++) await Task.Delay(50);
            Verify(IsVisible && !closed && tray==firstTray,"hidden window accepts relaunch");
        }
        Verify(initial==Lang.English && ConnectText.Text==Lang.Text("连接桌面","Connect"),"restore language");
        await Picture("client");
        var titleY=ClientPage.TranslatePoint(default,this)?.Y;
        Verify(BrandText.IsVisible && Footer.IsVisible,"full navigation and settings");
        ModeClick(InternetMode,new RoutedEventArgs());
        Verify(!LanEntry.IsVisible && OtpField.IsVisible && !PairRow.IsVisible && ClientOtp.PasswordChar=='•',"Internet fields");
        await Picture("internet");
        Verify(ClientPage.TranslatePoint(default,this)?.Y==titleY,"title position across modes");
        Verify(FormScroll.Extent.Height<=FormScroll.Viewport.Height+1,"no clipped controls");
        ClientOtp.Text="123456";
        ModeClick(InternetMode,new RoutedEventArgs());
        Verify(ClientOtp.Text=="123456","reselecting active network keeps typed input");
        Verify(!LanAuth.IsVisible && !LanMode.Classes.Contains("selected"),"Internet hides LAN authentication");
        ModeClick(LanMode,new RoutedEventArgs());
        Verify(LanAuth.IsVisible && CodeMode.Classes.Contains("selected"),"default LAN method");
        Verify(string.IsNullOrEmpty(ClientOtp.Text) && LanEntry.IsVisible,"no OTP retained");
        await Picture("client-2x",2);
        ShowDialog(PanelKind.Quality);
        await Picture("settings");
        await Picture("settings-2x",2);
        ScrollOptions.IsVisible=true;
        await Picture("settings-mac");
        ScrollSpeed.Value=45;
        HideDialog();
        Verify(ScrollSpeed.Value==25,"cancel scrolling speed");
        ShowDialog(PanelKind.Quality);
        ScrollSpeed.Value=40;
        CloseOverlay(Accept,new RoutedEventArgs());
        Verify(prefs.ScrollPercent==40,"save scrolling speed");
        ScrollOptions.IsVisible=false;
        ShowDialog(PanelKind.Quality);
        profiles[2].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Verify(selectedPreset==2 && Rate.Value==70,"select profile");
        HideDialog();
        Verify(selectedPreset==0 && Rate.Value==120 && prefs.Preset==0,"cancel changes");
        ShowDialog(PanelKind.Quality);
        profiles[1].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Rate.Value=90;
        Windowed.IsChecked=true;
        CloseOverlay(Accept,new RoutedEventArgs());
        Verify(prefs.Preset==1 && prefs.Rate==90 && prefs.Windowed && QualityLabel.Text!.EndsWith("60 FPS"),"apply changes");
        ShowDialog(PanelKind.Quality);
        profiles[0].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Windowed.IsChecked=false;
        CloseOverlay(Accept,new RoutedEventArgs());
        Address.Text="192.168.100.200";
        await Picture("address");
        ModeClick(PasswordMode,new RoutedEventArgs());
        Verify(!PairRow.IsVisible && PasswordRow.IsVisible && ClientPassword.PasswordChar=='•',"password only in password tab");
        ClientPassword.Text="sample-password";
        await Picture("password");
        await Picture("password-2x",2);
        ModeClick(InternetMode,new RoutedEventArgs());
        Verify(string.IsNullOrEmpty(ClientPassword.Text),"LAN password cleared on Internet mode");
        ModeClick(LanMode,new RoutedEventArgs());
        Verify(PasswordMode.Classes.Contains("selected") && PasswordRow.IsVisible && !OtpField.IsVisible,"restore LAN choice");
        ModeClick(CodeMode,new RoutedEventArgs());
        Verify(PairRow.IsVisible && !PasswordRow.IsVisible && string.IsNullOrEmpty(ClientPassword.Text),"changing mode clears password");
        SetMessage(Lang.Text("未找到共享服务。请核对地址、共享状态和被控端的防火墙权限。", "Host unavailable. Check the IP address, sharing status and firewall."),true);
        await Picture("error");
        SetMessage("");
        ShowDialog(PanelKind.Info); await Picture("info");
        DisplayDirect(DirectState.Available);
        ViewerStatus.IsVisible=true;
        ViewerStatus.Text=Lang.Text("PrismViewer 已就绪","PrismViewer ready");
        await Picture("mac-direct");
        DirectCard.IsVisible=ViewerStatus.IsVisible=false;
        HideDialog();
        ShowDialog(PanelKind.Help); await Picture("help"); HideDialog();
        TabClick(ShareTab,new RoutedEventArgs());
        Links.ItemsSource=new LocalLink[]{new(Lang.Text("以太网", "Ethernet"),"192.168.1.28",1000000000,2)};
        Links.SelectedIndex=0;
        await Picture("host");
        ShareModeClick(InternetShare,new RoutedEventArgs());
        Verify(BoundCard.IsVisible && !LanSetup.IsVisible,"Internet host");
        await Picture("online-host");
        RenderHost(true);
        await Picture("preparing");
        Verify(OnlineCard.IsVisible && !CopyDevice.IsEnabled && Stop.IsEffectivelyEnabled && !InternetSetup.IsVisible,"no stale code during startup");
        RenderHost(false);
        Verify(ShareModes.IsVisible && !Footer.IsVisible,"host network selector without client settings");
        ResetAuthenticator(null,new RoutedEventArgs());
        Verify(EnrollCard.IsVisible && qr!=null,"initial binding");
        await Picture("enroll");
        Verify(FormScroll.Extent.Height<=FormScroll.Viewport.Height+1,"enrollment fits");
        ShareModeClick(LanShare,new RoutedEventArgs());
        Verify(qr==null && enrollment==null,"clear QR");
        await Picture("host-2x",2);
        Verify(!RequestRow.IsVisible && !ActiveBar.IsVisible && StartStop.IsVisible && HostPasswordRow.IsVisible,"inactive sharing");
        ControlTab.IsEnabled=false;
        RenderHost(true);
        await Picture("waiting");
        status=new([],1,true); RenderHost(true);
        Motion(true); await Picture("motion");
        ShowDialog(PanelKind.Help);
        await Picture("help-live");
        Verify(ActiveBar.IsVisible && Stop.IsEffectivelyEnabled,"stop available during help");
        HideDialog();
        status=new([new("1","Studio","192.168.1.54")],1,true);
        Requests.ItemsSource=status.Pending;
        Requests.SelectedIndex=0;
        RenderHost(true);
        await Picture("request");
        await Picture("request-2x",2);
        Verify(RequestRow.IsVisible && !Pattern.IsVisible && ActiveBar.IsVisible && Stop.IsEffectivelyEnabled && !HostPasswordRow.IsVisible,"request during stream");
        Width=MinWidth; Height=MinHeight;
        await Picture("request-small");
        Verify(Stop.TranslatePoint(new Point(Stop.Bounds.Width,Stop.Bounds.Height),this) is {} corner &&
            corner.X<=Bounds.Width && corner.Y<=Bounds.Height,"stop button inside compact window");
        Verify(Side.Width==80 && !ControlLabel.IsVisible && Stop.IsEffectivelyEnabled,"compact navigation and stop");
        status=new([],0); RenderHost(false);
        await Picture("host-small");
        ShareModeClick(InternetShare,new RoutedEventArgs());
        ResetAuthenticator(null,new RoutedEventArgs());
        await Picture("enroll-small");
        Verify(FormScroll.Extent.Height<=FormScroll.Viewport.Height+1,"small enrollment fits");
        Verify(StartStop.TranslatePoint(new Point(0,StartStop.Bounds.Height),this)?.Y<=Bounds.Height,"enrollment at minimum height");
        ShareModeClick(LanShare,new RoutedEventArgs());
        await Task.Delay(120);
        Verify(StartStop.TranslatePoint(new Point(0,StartStop.Bounds.Height),this)?.Y<=Bounds.Height-64,"sharing button at minimum height");
        ControlTab.IsEnabled=true;
        TabClick(ControlTab,new RoutedEventArgs());
        Address.Text="";
        await Picture("client-small");
        ViewerHelp.IsVisible=true;
        await Picture("access-small");
        ViewerHelp.IsVisible=false;
        Verify(Pair.TranslatePoint(new Point(0,Pair.Bounds.Height),this)?.Y<=Bounds.Height-64,"pair at minimum height");
        ModeClick(PasswordMode,new RoutedEventArgs());
        await Picture("password-small");
        Verify(FormScroll.Extent.Height<=FormScroll.Viewport.Height+1,"LAN password at minimum height");
        Verify(Connect.TranslatePoint(new Point(0,Connect.Bounds.Height),this)?.Y<=Bounds.Height-64,"password connect at minimum height");
        ModeClick(InternetMode,new RoutedEventArgs());
        await Picture("internet-small");
        Verify(Help.TranslatePoint(new Point(Help.Bounds.Width,0),this)?.X<=Bounds.Width-145,"caption tools fit");
        Verify(FormScroll.Extent.Height<=FormScroll.Viewport.Height+1,"all Internet fields at minimum height");
        Verify(Connect.TranslatePoint(new Point(0,Connect.Bounds.Height),this)?.Y<=Bounds.Height-64,"Internet connect at minimum height");
        ModeClick(CodeMode,new RoutedEventArgs());
        ShowDialog(PanelKind.Quality);
        await Picture("settings-small");
        Verify(DialogScroll.Extent.Height<=DialogScroll.Viewport.Height+1,"settings at minimum height");
        HideDialog();
        Width=800; Height=638;
        await Picture("client-medium");
        Verify(BrandText.IsVisible && FormScroll.Extent.Height<=FormScroll.Viewport.Height+1,"wide navigation threshold");
        Verify(RailDisplay.Bounds.Width>=132,"sidebar has space for display details");
        ModeClick(InternetMode,new RoutedEventArgs());
        Busy(true);
        Verify(!Quality.IsEffectivelyEnabled && !ShareTab.IsEnabled,"settings and sharing locked during connection");
        Busy(false);
        await Picture("internet-medium");
        Verify(FormScroll.Extent.Height<=FormScroll.Viewport.Height+1,"network layout at breakpoint");
        WindowState=WindowState.Maximized;
        await Picture("maximized");
        Verify(Language.TranslatePoint(new Point(0,Language.Bounds.Height/2),this)?.Y>=OffScreenMargin.Top+14,"caption clearance");
        Verify(Footer.TranslatePoint(default,this)?.Y-Connect.TranslatePoint(new Point(0,Connect.Bounds.Height),this)?.Y<180,"quality near connection form");
        WindowState=WindowState.Normal;
        if (Environment.GetEnvironmentVariable("PRISM_MOTION_TEST")=="1")
        {
            TabClick(ShareTab,new RoutedEventArgs());
            Motion(true);
            // No remote role is enabled by preview mode.
            foreach(bool isHost in new[]{false,true})
                if(!File.Exists(await Task.Run(()=>Engines.Prepare(isHost)))) throw new IOException();
            await Task.Delay(30000);
        }
        Close();
        Verify(!IsVisible && !closed,"hide before tray exit");
        ExitFromTray();
        Verify(closed && closing.IsCancellationRequested && tray==null,"quit from hidden state");
        File.WriteAllText(Path.Combine(dir,"result.txt"),"PASS  tray hide, restore, relaunch and quit, maximized window, navigation, LAN/Internet layout, enrollment, embedded fonts, tabular digits, password / PIN, clear password, profile select / cancel / apply, inactive / active / pending, stop available, min size");
    }
#endif
}
