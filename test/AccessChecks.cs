using System.Diagnostics;
using System.IO.Compression;
using System.Net.NetworkInformation;
using System.Security.Cryptography;

namespace PrismLink;

internal static class AccessChecks
{
    static void Check(bool ok,string message)
    {
        if (!ok) throw new Exception(message);
        Console.WriteLine("PASS access / "+message);
    }

    public static async Task RunAsync()
    {
        const int port=45989;
        string dir=Directory.CreateTempSubdirectory("PrismLink-Access-").FullName;
        try
        {
            ZipFile.ExtractToDirectory("cache/sunshine.zip",dir);
            ZipFile.ExtractToDirectory("cache/moonlight.zip",dir+"/client");
            using var host=new SharedDesktop(dir+"/Sunshine/sunshine.exe",true,port);
            async Task Wait(Func<HostStatus,bool> ready)
            {
                var timer=Stopwatch.StartNew();
                while (timer.Elapsed.TotalSeconds<25)
                {
                    if (host.Process.HasExited) throw new Exception("test host exited");
                    await Task.Delay(175);
                    try { if (ready(await host.Api.StatusAsync())) return; }
                    catch(HttpRequestException ex) when(ex.StatusCode==null) {}
                }
                throw new TimeoutException("host status");
            }
            await Wait(x=>x.Trusted==0);
            var ports=IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners()
                .Where(x=>(x.Port-port) is -5 or 0 or 1 or 21).ToArray();
            Check(ports.Length>=3 && ports.All(x=>x.Address.ToString()=="127.0.0.1"),"isolated host");
            string password=RandomNumberGenerator.GetHexString(20);
            using var access=new PasswordAccess(host.Api,"127.0.0.1",password,true);
            int tcpPort=access.ListeningPort;
            async Task Reject()
            {
                using var bad=new PasswordSession();
                try { await bad.OpenAsync("127.0.0.1",password+"x",dir,default,tcpPort,port); }
                catch(IOException) { return; }
                throw new Exception("accepted wrong password");
            }
            await Reject();
            Check((await host.Api.StatusAsync()) is {Trusted:0,Pending.Length:0},"wrong password grants no trust");
            // Leave a real manual request pending during a password sign-in.
            string pin=RandomNumberGenerator.GetInt32(10000).ToString("D4");
            Directory.CreateDirectory(dir+"/manual");
            File.WriteAllText(dir+"/manual/portable.dat","");
            using var manual=Process.Start(new ProcessStartInfo(dir+"/client/Moonlight.exe")
            {
                WorkingDirectory=dir+"/manual",UseShellExecute=false,WindowStyle=ProcessWindowStyle.Hidden,
                RedirectStandardOutput=true,RedirectStandardError=true,
                ArgumentList={"pair",$"127.0.0.1:{port}","--pin",pin}
            })!;
            manual.BeginOutputReadLine();
            manual.BeginErrorReadLine();
            using var cleanup=new ProcessCleanup(manual);
            await Wait(x=>x.Pending.Length==1);
            var pending=(await host.Api.StatusAsync()).Pending.Single();
            string state;
            using(var session=new PasswordSession())
            {
                await session.OpenAsync("127.0.0.1",password,dir,default,tcpPort,port);
                state=session.State;
                var status=await host.Api.StatusAsync();
                Check(status.Trusted==1 && status.Pending.Single()==pending,"only password client authorized, manual request still pending");
                Check(await host.Api.ApproveAsync(pending.Id,pin),"manual PIN works alongside password");
                await Wait(x=>x.Trusted==2 && x.Pending.Length==0);
                cleanup.Dispose();
                using var cancel=new CancellationTokenSource();
                var monitor=session.MonitorAsync(cancel.Token);
                Check(!Directory.GetFiles(state,"*.ini",SearchOption.AllDirectories).Any(p=>File.ReadAllText(p).Contains(password)),"password absent from client state");
                var info=new ProcessStartInfo(dir+"/client/Moonlight.exe")
                {
                    WorkingDirectory=state,UseShellExecute=false,CreateNoWindow=true,
                    RedirectStandardOutput=true,RedirectStandardError=true
                };
                info.ArgumentList.Add("list");
                info.ArgumentList.Add(session.HostId.ToString("D"));
                using var check=Process.Start(info)!;
                check.BeginErrorReadLine();
                var output=check.StandardOutput.ReadToEndAsync();
                try
                {
                    await check.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(18));
                    Check(check.ExitCode==0 && (await output).Contains("Desktop"),"Moonlight authenticated Desktop list");
                }
                finally { if (!check.HasExited) { check.Kill(); check.WaitForExit(); } }
                cancel.Cancel();
                try { await monitor; } catch(OperationCanceledException) {}
            }
            await Wait(x=>x.Trusted==1);
            Check(!Directory.Exists(state) && !access.Failed,"password session revoked, PIN trust retained and temporary key removed");
            for(int i=0;i<5;i++) await Reject();
            Check(access.Throttled && (await host.Api.StatusAsync()).Trusted==1,"failed attempts limited");
        }
        finally { Directory.Delete(dir,true); }
    }

    sealed class ProcessCleanup(Process process) : IDisposable
    {
        public void Dispose()
        {
            if(!process.HasExited && (!process.CloseMainWindow() || !process.WaitForExit(600)))
            { process.Kill(); process.WaitForExit(); }
        }
    }
}
