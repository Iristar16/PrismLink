using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace PrismLink;

internal enum DirectState { Missing, Available, Installed, External, Conflict }

internal static class ClashDirect
{
    const string Bundle = "io.github.clash-verge-rev.clash-verge-rev";
    const string Marker = "// PrismLink LAN DIRECT";
    internal static string ScriptPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        "Library", "Application Support", Bundle, "profiles", "Script.js");

    static readonly UTF8Encoding Utf8 = new(false, true);
    static readonly string Block = BuildBlock();

    static string BuildBlock()
    {
        using var file = typeof(ClashDirect).Assembly.GetManifestResourceStream("PrismLink-Direct.js")!;
        using var reader = new StreamReader(file);
        // Keep the bundled script in a private scope. Run the user's function first.
        return "\n" + Marker + " BEGIN\n;main = (function(previous) {\n" +
            reader.ReadToEnd().ReplaceLineEndings("\n").TrimEnd() +
            "\nreturn function(config, profileName) {\n" +
            "  return addPrismLinkDirect(previous.call(this, config, profileName) || config);\n" +
            "};\n})(main);\n" + Marker + " END\n";
    }

    static string Read(string path)
    {
        var file = new FileInfo(path);
        if (file.LinkTarget!=null || file.Directory!.LinkTarget!=null || file.Directory.Parent!.LinkTarget!=null ||
            file.Length>1024*1024) throw new IOException();
        // Preserve the original UTF-8 BOM and line endings byte for byte.
        return Utf8.GetString(File.ReadAllBytes(path));
    }

    internal static DirectState Inspect(string path)
    {
        try { return File.Exists(path) ? Classify(Read(path)) : DirectState.Missing; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or DecoderFallbackException)
        { return DirectState.Conflict; }
    }

    static DirectState Classify(string text)
    {
        if (text.Contains(Marker))
            return text.EndsWith(Block,StringComparison.Ordinal) &&
                   !text[..^Block.Length].Contains(Marker) ? DirectState.Installed : DirectState.Conflict;
        if (text.Contains("addPrismLinkDirect(")) return DirectState.External;
        return Regex.IsMatch(text.TrimStart('\uFEFF'), @"(?m)^[ \t]*function[ \t]+main\s*\(")
            && !Regex.IsMatch(text,@"\b(?:const|let|var)\s+main\b")
            ? DirectState.Available : DirectState.Conflict;
    }

    internal static void Change(string path, string backupDir, bool enable)
    {
        var original = Read(path);
        if (Classify(original)!=(enable?DirectState.Available:DirectState.Installed))
            throw new IOException("Script changed");
        var next = enable ? original+Block : original[..^Block.Length];
        var temp = path+"."+Guid.NewGuid().ToString("N")+".tmp";
        Directory.CreateDirectory(backupDir);
        var backup = Path.Combine(backupDir, "Script-"+Guid.NewGuid().ToString("N")+".bak");
        try
        {
            using (var output = new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {
                if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(temp,UnixFileMode.UserRead|UnixFileMode.UserWrite);
                output.Write(Utf8.GetBytes(next));
            }
            if (Read(path)!=original) throw new IOException("Script changed");
            File.Replace(temp,path,backup);
        }
        finally { File.Delete(temp); }
    }

    // Request normal application quit only after the user clicks the restart action.
    // Do not start Clash on machines where it was not running.
    internal static async Task<bool> RestartIfRunning()
    {
        const string request = """
            ObjC.import('AppKit');
            function run() {
              const id = 'io.github.clash-verge-rev.clash-verge-rev';
              const apps = $.NSRunningApplication.runningApplicationsWithBundleIdentifier(id);
              if (Number(apps.count) === 0) return 'idle';
              if (Number(apps.count) !== 1) return 'count ' + apps.count;
              const app = apps.objectAtIndex(0);
              const path = ObjC.unwrap(app.bundleURL.path);
              if (!path || !path.endsWith('.app')) return 'busy';
              if (!app.terminate) return 'declined';
              for (let i=0; i<80; ++i) {
                delay(0.15);
                if (Number($.NSRunningApplication.runningApplicationsWithBundleIdentifier(id).count) === 0) return path;
              }
              return 'busy';
            }
            """;
        using var quit=Process.Start(new ProcessStartInfo("/usr/bin/osascript") {
            UseShellExecute=false,RedirectStandardOutput=true,ArgumentList={"-l","JavaScript","-e",request}
        })!;
        await quit.WaitForExitAsync();
        var status=(await quit.StandardOutput.ReadToEndAsync()).Trim();
        if(quit.ExitCode!=0) return false;
        if(status=="idle") return true;
        if(!Path.IsPathFullyQualified(status) || !status.EndsWith(".app",StringComparison.Ordinal) || !Directory.Exists(status)) return false;
        using var open=Process.Start(new ProcessStartInfo("/usr/bin/open") {
            UseShellExecute=false,ArgumentList={"-g",status}
        })!;
        await open.WaitForExitAsync();
        return open.ExitCode==0;
    }
}
