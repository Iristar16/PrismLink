using PrismLink;

internal static class DirectChecks
{
    public static async Task Run(string? fixture)
    {
        var dir=Directory.CreateTempSubdirectory("PrismLink-Direct-");
        try
        {
            var path=Path.Combine(dir.FullName,"Script.js");
            var backup=Path.Combine(dir.FullName,"backups");
            void Expect(DirectState state)
            {
                if(ClashDirect.Inspect(path)!=state) throw new Exception("Expected "+state);
            }
            Expect(DirectState.Missing);
            const string original="\uFEFF// custom\r\nfunction main(config, profileName) {\r\n  config.mark = profileName;\r\n  return config;\r\n}";
            File.WriteAllText(path,original);
            Expect(DirectState.Available);
            ClashDirect.Change(path,backup,true);
            Expect(DirectState.Installed);
            var installed=File.ReadAllText(path);
            if(fixture!=null) File.WriteAllText(fixture,installed);
            if(File.ReadAllText(Directory.GetFiles(backup).Single())!=original[1..]) throw new Exception("backup");
            try { ClashDirect.Change(path,backup,true); throw new Exception("duplicate"); } catch(IOException) {}
            ClashDirect.Change(path,backup,false);
            if(!File.ReadAllBytes(path).SequenceEqual(System.Text.Encoding.UTF8.GetBytes(original))) throw new Exception("restore");
            File.WriteAllText(path,installed+"// edited");
            Expect(DirectState.Conflict);
            try { ClashDirect.Change(path,backup,false); throw new Exception("overwrite"); } catch(IOException) {}
            File.WriteAllText(path,"const main = x=>x;");
            Expect(DirectState.Conflict);
            File.WriteAllText(path,"function main(c){return addPrismLinkDirect(c);}");
            Expect(DirectState.External);
            if(OperatingSystem.IsMacOS() && fixture!=null && Environment.GetEnvironmentVariable("GITHUB_ACTIONS")=="true")
            {
                if(!await ClashDirect.RestartIfRunning()) throw new Exception("Clash restart check");
            }
            Console.WriteLine("PASS Clash Verge backup, duplicate protection, exact restore, conflicts and external rules");
        }
        finally { dir.Delete(true); }
    }
}
