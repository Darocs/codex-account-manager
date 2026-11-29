using System.IO;
using System.Security.Cryptography;
using AccountManager.Core;
using AccountManager.Desktop;

internal static class TransferChecks
{
    internal static async Task GitHubRelease()
    {
        var asset=await ReleaseFeed.Online("msi","0.0.0",CancellationToken.None)??throw new Exception("Expected a published Windows MSI");
        var target=Path.Combine(Path.GetTempPath(),"cam-qa-"+Guid.NewGuid().ToString("N")+".msi");
        try{await ReleaseFeed.Fetch(asset,target,CancellationToken.None);Console.WriteLine("PASS verified private GitHub release download "+asset.Version);}
        finally{File.Delete(target);}
    }
    internal static async Task Run(string root,bool live)
    {
        void Check(bool ok,string name){if(!ok)throw new Exception(name);Console.WriteLine("PASS "+name);}
        string source=Path.Combine(root,"sender"),dest=Path.Combine(root,"receiver");
        Directory.CreateDirectory(dest);
        string skill=Path.Combine(source,"skills","sample");Directory.CreateDirectory(skill);
        File.WriteAllText(Path.Combine(skill,"SKILL.md"),"---\nname: sample\ndescription: A synthetic skill\n---\nReview a document.");
        File.WriteAllText(Path.Combine(skill,".env"),"synthetic private setting");
        File.WriteAllText(Path.Combine(source,"config.toml"),"""
            [plugins."sample@local-qa"]
            enabled = true
            [mcp_servers.docs]
            url = "https://127.0.0.1:1/mcp"
            bearer_token_env_var = "CAM_QA_KEY"
            [mcp_servers.private]
            command = "ignored"
            env = { SAMPLE = "synthetic private setting" }
            """);
        var chat=new HistoryEntry(Guid.NewGuid(),DateTimeOffset.UtcNow,"Synthetic","A note for the next device.");
        var choices=TransferBundle.Discover(source,[Path.Combine(source,"skills")],[chat]);
        const string phrase="synthetic transfer phrase";var package=Path.Combine(root,"sample.camtransfer");
        TransferBundle.Save(package,phrase,choices);
        Check(!System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(package)).Contains(chat.Body),"encrypted transfer contents");
        var loaded=TransferBundle.Load(package,phrase);
        Check(loaded.Count==5 && loaded.Single(i=>i.Kind=="mcp-manual").Endpoint==null && loaded.Single(i=>i.Kind=="mcp").TokenVariable=="CAM_QA_KEY","selected chat, skill, MCP, manual MCP and marketplace reference survive transfer");
        var files=loaded.Single(i=>i.Kind=="skill");Check(files.Files!.Keys.SequenceEqual(["SKILL.md"]),"hidden skill secrets excluded");
        string skills=Path.Combine(dest,"skills");
        Check(TransferBundle.InstallSkill(skills,files) && !TransferBundle.InstallSkill(skills,files),"skill installation preserves existing copy on retry");
        try{TransferBundle.InstallSkill(skills,files with {Files=new(){["SKILL.md"]=[],["../outside.md"]=[]}});throw new Exception("Traversal accepted");}catch(InvalidDataException){Check(true,"escaping path rejected");}
        using(var history=SharedHistory.Open(Path.Combine(dest,"target.camhistory"),phrase,true))
            Check(history.Merge([chat])==1 && history.Merge([chat])==0 && history.Read().Single()==chat,"chat ID and text preserved on repeated transfer");
        try{TransferBundle.Load(package,"incorrect");throw new Exception("Incorrect phrase accepted");}catch(CryptographicException){Check(true,"incorrect transfer passphrase rejected");}
        Check(ManagerHotkey.TryParse("Ctrl+Shift+F11",out var shortcut) && shortcut.VirtualKey==122 && shortcut.Modifiers==6 && !ManagerHotkey.TryParse("Shift+A",out _),"custom global shortcut parsing and validation");
        const string name="CodexAccountManager-0.1.0-rc.10-win-x64.exe";
        var payload=Path.Combine(source,name);File.WriteAllText(payload,"synthetic update");
        string hash=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(payload)));File.WriteAllText(Path.Combine(source,"SHA256SUMS.txt"),hash+"  "+name);
        var update=ReleaseFeed.Folder(source,"exe","0.1.0-rc.4")??throw new Exception("No RC update");
        Check(ReleaseFeed.Folder(source,"exe","0.1.0")==null && ReleaseFeed.Newer("0.1.0","0.1.0-rc.10"),"stable and numeric RC ordering");
        var copy=Path.Combine(dest,name);await ReleaseFeed.Fetch(update,copy,CancellationToken.None);
        File.WriteAllText(payload,"tampered");try{await ReleaseFeed.Fetch(update,copy,CancellationToken.None);throw new Exception("Bad hash accepted");}
        catch(InvalidDataException){Check(File.ReadAllText(copy)=="synthetic update","verified update copied and subsequent corrupt update rejected");}
        if(!live)return;
        var previous=Environment.GetEnvironmentVariable("CODEX_HOME");
        try{
            Environment.SetEnvironmentVariable("CODEX_HOME",dest);
            var endpoint=loaded.Single(i=>i.Kind=="mcp");
            await Shell.RegisterExtension(endpoint,CancellationToken.None);
            Check(TransferBundle.Configured(dest,endpoint),"installed Codex CLI registers HTTPS MCP in isolated recipient home");
            var marketplace=Path.Combine(root,"local-marketplace");var meta=Path.Combine(marketplace,".agents","plugins");Directory.CreateDirectory(meta);
            string manifest=Path.Combine(marketplace,"plugins","sample",".codex-plugin");Directory.CreateDirectory(manifest);
            File.WriteAllText(Path.Combine(manifest,"plugin.json"),"""{"name":"sample","version":"0.1.0","description":"Local QA"}""");
            File.WriteAllText(Path.Combine(meta,"marketplace.json"),"""{"name":"local-qa","interface":{"displayName":"QA"},"plugins":[{"name":"sample","source":{"source":"local","path":"./plugins/sample"},"policy":{"installation":"AVAILABLE","authentication":"ON_INSTALL"},"category":"Productivity"}]}""");
            var exe=Path.Combine(Path.GetDirectoryName(AccountManager.Windows.WindowsDesktop.Find()!.Exe)!,"resources","codex.exe");
            var cmd=new System.Diagnostics.ProcessStartInfo(exe){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
            foreach(var a in new[]{"plugin","marketplace","add",marketplace})cmd.ArgumentList.Add(a);
            using var p=System.Diagnostics.Process.Start(cmd)!;await Task.WhenAll(p.WaitForExitAsync(),p.StandardOutput.BaseStream.CopyToAsync(Stream.Null),p.StandardError.BaseStream.CopyToAsync(Stream.Null));
            Check(p.ExitCode==0,"installed Codex CLI accepts local test marketplace");
            var plugin=loaded.Single(i=>i.Kind=="plugin");await Shell.RegisterExtension(plugin,CancellationToken.None);
            Check(TransferBundle.Configured(dest,plugin),"installed Codex CLI installs selected plugin from recipient marketplace");
        }finally{Environment.SetEnvironmentVariable("CODEX_HOME",previous);}
    }
}
