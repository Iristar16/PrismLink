using OtpNet;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Net.NetworkInformation;
using System.Diagnostics;

namespace PrismLink;

internal static class InternetChecks
{
    static void Assert(bool ok,string name)
    {
        if(!ok) throw new Exception(name);
        Console.WriteLine("PASS Internet / "+name);
    }

    public static void Unit()
    {
        foreach (bool english in new[]{false,true})
        {
            Lang.English=english;
            var codes=new[]{"GATHER","LOCAL","REMOTE","VARIABLE","EGRESS","STABLE","UDP","TLS","OFFER","PORT"};
            var messages=codes.Select(c=>new DirectFailure("ERROR "+c).Message).ToArray();
            Assert(messages.Distinct().Count()==codes.Length&&!new DirectFailure("secret-code").Message.Contains("secret-code")&&
                messages.All(m=>m.All(char.IsAscii)==english),"localized and sanitized direct errors");
        }
        Lang.English=false;
        var initial=new byte[28];
        Encoding.ASCII.GetBytes("12345678901234567890").CopyTo(initial,0);
        byte[]? persisted=null;
        using var auth=new InternetAuthenticator(initial,d=>persisted=d.ToArray());
        DateTime t=DateTimeOffset.FromUnixTimeSeconds(59).UtcDateTime;
        Assert(!auth.Consume("1",t)&&!auth.Consume("000000",t),"malformed or wrong OTP rejected");
        Assert(auth.Consume("287082",t),"RFC 6238 six digits");
        Assert(!auth.Consume("287082",t),"reject OTP reuse");
        using var again=new InternetAuthenticator(persisted);
        Assert(!again.Consume("287082",t)&&!again.Consume("287082",t.AddSeconds(90)),"replay across restart and expiry");
        using var unbound=new InternetAuthenticator(null);
        Assert(unbound.Enrollment().StartsWith("otpauth://totp/PrismLink:")&&!unbound.Bound,"binding requires confirmation");
        Assert(!InternetOptions.Valid("123")&&!InternetOptions.Valid("1234567890ab")&&
            InternetOptions.Valid(InternetOptions.Normalize("1234 5678 9012")),"device code format");
    }

    public static async Task Run(bool stream,bool live,bool ultra)
    {
        var opts=new InternetOptions(live?InternetOptions.Production().Endpoint:new Uri("ws://127.0.0.1:18874/v1"),
            Path.GetFullPath("cache/peer-test.exe"));
        var root=Directory.CreateTempSubdirectory("Prism-Internet-").FullName;
        try
        {
            ZipFile.ExtractToDirectory("cache/sunshine.zip",root);
            ZipFile.ExtractToDirectory("cache/moonlight.zip",root+"/client");
            using var host=new SharedDesktop(root+"/Sunshine/sunshine.exe",true,45989);
            async Task Wait(Func<bool> success,string message,int seconds=28)
            {
                using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(seconds));
                while(!success())
                {
                    if(timeout.IsCancellationRequested)throw new TimeoutException(message);
                    await Task.Delay(120);
                }
            }

            var ready=Stopwatch.StartNew();
            while(true)
            {
                try { await host.Api.StatusAsync(); break; }
                catch(HttpRequestException)when(ready.Elapsed.TotalSeconds<26){ await Task.Delay(250); }
            }
            Assert(IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners()
                .Where(x=>x.Port is 45984 or 45989 or 45990 or 46010).All(x=>x.Address.ToString()=="127.0.0.1"),"host loopback only");
            var secret=RandomNumberGenerator.GetBytes(28);
            Array.Clear(secret,20,8);
            string password=RandomNumberGenerator.GetHexString(28);
            var totp=new Totp(secret[..20]);
            using var access=new InternetAccess(host.Api,opts,new InternetAuthenticator(secret),password);
            Task Ready()=>Wait(()=>access.Stage==InternetStage.Ready,"host registration");
            await Ready();
            void Stage(InternetStage s)=>Console.WriteLine("Step "+s);
            async Task Reject(string pwd,string otp,string label)
            {
                using var bad=new InternetSession();
                try { await bad.Open(opts,access.Code,pwd,otp,root,Stage,default); }
                catch(IOException ex)
                {
                    if(ex.InnerException is not (EndOfStreamException or InvalidDataException or System.Net.WebSockets.WebSocketException or Org.BouncyCastle.Crypto.CryptoException or CryptographicException))
                        throw;
                    await Ready();
                    Assert((await host.Api.StatusAsync()).Trusted==0,label);
                    return;
                }
                throw new Exception("unexpected authorization");
            }
            await Reject(password+"x",totp.ComputeTotp(),"wrong password");
            await Reject(password,totp.ComputeTotp()=="000000" ? "111111" : "000000","invalid OTP");
            string otp=totp.ComputeTotp();
            string state;
            using(var client=new InternetSession())
            {
                try{await client.Open(opts,access.Code,password,otp,root,Stage,default);}
                catch{Console.WriteLine("Host stage "+access.Stage);throw;}
                state=client.State;
                await Wait(()=>access.Stage==InternetStage.Connected,"ICE and TLS");
                Assert((await host.Api.StatusAsync()).Trusted==1,"one authenticated host certificate and direct transport");
                using var http=new HttpClient(new HttpClientHandler{UseProxy=false}){Timeout=TimeSpan.FromSeconds(7)};
                string check=await http.GetStringAsync("http://127.0.0.2:45989/serverinfo?uniqueid=0123456789ABCDEF");
                Assert(check.Contains(client.HostId.ToString(),StringComparison.OrdinalIgnoreCase),"real Sunshine serverinfo through P2P");
                if(stream)
                {
                    var p=new Preferences{Preset=ultra?0:3,Rate=ultra?120:20,Windowed=true};
                    var args=p.Command(false,client.HostId);
                    using var viewer=Engines.StartClient(root+"/client/Moonlight.exe",state,args);
                    try
                    {
                        await Task.Delay(14000);
                        Assert(!viewer.HasExited && (await host.Api.StatusAsync()).Streaming,"real remote desktop through direct path");
                    }
                    finally
                    {
                        if(!viewer.HasExited && (!viewer.CloseMainWindow() || !viewer.WaitForExit(1400))) viewer.Kill();
                        viewer.WaitForExit(2000);
                        var log=Directory.GetFiles(state,"Moonlight-*.log").LastOrDefault();
                        if(log!=null)
                            foreach(var line in File.ReadLines(log).Where(s=>System.Text.RegularExpressions.Regex.IsMatch(s,
                               "(?i)rendering frame rate|incoming frame rate|network connection:|failed to connect|connection error|error code|video stream:|connection terminated|failed to start|RTSP handshake failed")).TakeLast(9))
                                Console.WriteLine(line);
                    }
                }
            }
            await Ready();
            Assert(!Directory.Exists(state)&&(await host.Api.StatusAsync()).Trusted==0,"disconnect revokes session and deletes temporary identity");
            await Reject(password,otp,"OTP replay denied");
        }
        finally { Directory.Delete(root,true); }
    }
}
