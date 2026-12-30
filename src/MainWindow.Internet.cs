using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using QRCoder;

namespace PrismLink;

public partial class MainWindow
{
    bool internetMode, internetSharing;
    InternetAuthenticator? enrollment;
    InternetAccess? internetAccess;
    InternetSession? directSession;
    InternetStage? displayedStage;
    Bitmap? qr;

    void ShareModeClick(object? sender,RoutedEventArgs e)
    {
        if (host!=null || launching || !sharingPage || internetSharing==(sender==InternetShare)) return;
        internetSharing=sender==InternetShare;
        HostPassword.Text=InternetPassword.Text="";
        SetMessage("");
        if(internetSharing) LoadAuthenticator(false);
        else ClearEnrollment();
        UpdateHost();
    }

    void ClearEnrollment()
    {
        EnrollCode.Text="";
        OtpImage.Source=null;
        qr?.Dispose();
        qr=null;
        enrollment?.Dispose();
        enrollment=null;
    }

    void ResetAuthenticator(object? sender,RoutedEventArgs e)
    {
        if(!internetSharing || host!=null || launching) return;
        LoadAuthenticator(true);
        UpdateHost();
    }

    void LoadAuthenticator(bool reset)
    {
        ClearEnrollment();
        try
        {
#if DEBUG
            if (Environment.GetEnvironmentVariable("PRISM_PREVIEW")!=null)
                enrollment=new InternetAuthenticator(reset?null:new byte[28]);
            else
#endif
            enrollment=InternetAuthenticator.Load(reset);
            if(!enrollment.Bound)
            {
                using var data=QRCodeGenerator.GenerateQrCode(enrollment.Enrollment(),QRCodeGenerator.ECCLevel.M);
                using var image=new PngByteQRCode(data);
                using var png=new MemoryStream(image.GetGraphic(5));
                OtpImage.Source=qr=new Bitmap(png);
            }
            SetMessage("");
        }
        catch
        {
            ClearEnrollment();
            SetMessage(Lang.Text("读取本机验证器失败，请检查系统权限或重新绑定。","Cannot load the authenticator. Check system permissions or link it again."),true);
        }
    }

    void DrawInternetHost(bool active)
    {
        ShareModes.IsVisible=!active;
        LanShare.Classes.Set("selected",!internetSharing);
        InternetShare.Classes.Set("selected",internetSharing);
        LanSetup.IsVisible=LanActions.IsVisible=!internetSharing;
        InternetSetup.IsVisible=internetSharing&&!active;
        OnlineCard.IsVisible=internetSharing&&active;
        EnrollCard.IsVisible=enrollment is {Bound:false};
        BoundCard.IsVisible=!EnrollCard.IsVisible;
        BoundTitle.Text=enrollment==null?Lang.Text("验证器不可用","Authenticator unavailable"):
            Lang.Text("手机验证器已绑定","Authenticator linked");
        if (!internetSharing) return;
        RequestRow.IsVisible=false;
        LocalAddress.IsVisible=!active;
        if(!active)
        {
            HostHint.Text=Lang.Text("连接后可查看并控制本机。仅允许直连，停止共享后设备码失效。",
                "Viewers can control this computer directly until sharing stops.");
            return;
        }
        var stage=displayedStage=internetAccess?.Stage;
        bool ready=stage is InternetStage.Ready;
        bool live=stage==InternetStage.Connected;
        HostTitle.Text=stage switch
        {
            InternetStage.Ready=>Lang.Text("等待外网连接","Waiting for a viewer"),
            InternetStage.Checking=>Lang.Text("正在验证身份","Verifying identity"),
            InternetStage.RetryingDirect=>Lang.Text("正在换端口重试","Retrying on fresh ports"),
            InternetStage.Direct=>Lang.Text("正在建立直连","Connecting directly"),
            InternetStage.Connected=>Lang.Text("P2P 已直连","P2P connected"),
            InternetStage.Limited=>Lang.Text("连接尝试过多","Too many attempts"),
            InternetStage.Retry=>Lang.Text("正在重新连接配对服务","Reconnecting to pairing service"),
            _=>Lang.Text("正在准备外网共享","Preparing Internet sharing")
        };
        HostHint.Text=ready && internetAccess?.LastIssue is string issue ? issue :
            live?Lang.Text("桌面通过加密直连传输。停止共享可立即断开。","Encrypted direct connection. Stop sharing to disconnect."):
            stage==InternetStage.Limited?Lang.Text("请稍后使用新的动态码重试。","Wait a minute, then try a fresh code."):
            Lang.Text("对方需要设备码、密码和最新的手机动态码。","The viewer needs the device code, password and a fresh authenticator code.");
        var code=internetAccess?.Code;
        OnlineLabel.Text=Lang.Text("本次共享设备码   ·   不使用中继","Device code for this session   ·   No relay");
        OnlineNumber.Text=code!=null && (ready||live||stage is InternetStage.Direct or InternetStage.RetryingDirect or InternetStage.Checking)
            ? code[..4]+" "+code[4..8]+" "+code[8..] : "—";
        CopyDevice.IsEnabled=ready;
        LiveStatus.Text=Lang.Text("外网直连   ·   ","Internet   ·   ")+HostTitle.Text;
        StatusLight.Fill=Brush.Parse(live?"#DF4255":ready?"#0B9B78":"#D88D20");
    }

    async void CopyInternetCode(object? sender,RoutedEventArgs e)
    {
        if(internetAccess is not {Stage:InternetStage.Ready} access || Clipboard==null) return;
        try { await Clipboard.SetTextAsync(access.Code); SetMessage(Lang.Text("设备码已复制。","Device code copied."),ok:true); }
        catch { SetMessage(Lang.Text("请手动复制设备码。","Copy the device code manually."),true); }
    }

    bool ConfirmBinding()
    {
        if(enrollment==null) return false;
        if(enrollment.Bound) return true;
        try
        {
            if(!enrollment.Consume(EnrollCode.Text))
            {
                SetMessage(Lang.Text("请扫描二维码，输入验证器上当前的六位数字。","Scan the QR code and enter the current six digits."),true);
                EnrollCode.Text="";
                EnrollCode.Focus();
                return false;
            }
            EnrollCode.Text="";
            OtpImage.Source=null;
            qr?.Dispose();
            qr=null;
            UpdateHost();
            return true;
        }
        catch
        {
            SetMessage(Lang.Text("无法安全保存验证器，未开启共享。","Cannot save the authenticator securely. Sharing is off."),true);
            return false;
        }
    }
}
