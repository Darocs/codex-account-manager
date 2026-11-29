using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace AccountManager.Desktop;

internal sealed record UpdateAsset(string Version,string Name,string Hash,string? Directory);
internal static class ReleaseFeed
{
    internal const string Repository="Darocs/codex-account-manager";
    internal const string ReleasePage="https://github.com/Darocs/codex-account-manager/releases";
    private static readonly Regex Filename=new(@"^CodexAccountManager-(\d+\.\d+\.\d+(?:-rc\.[1-9]\d*)?)-win-x64\.(exe|msi)$");
    private static (Version Core,int Stage)? Order(string s)
    {
        var parts=s.Split("-rc.",StringSplitOptions.None);
        if(!Version.TryParse(parts[0],out var v)||v.Build<0||v.Revision>=0)return null;
        if(parts.Length==1)return(v,int.MaxValue);
        return parts.Length==2 && int.TryParse(parts[1],out int n) && n>0?(v,n):null;
    }
    internal static bool Newer(string offered,string current)=>Order(offered) is {} a && Order(current) is {} b && a.CompareTo(b)>0;
    private static UpdateAsset? Parse(string name,string hash,string ext,string? dir)
    {
        var m=Filename.Match(name);
        return m.Success && m.Groups[2].Value==ext && Regex.IsMatch(hash,"^[a-fA-F0-9]{64}$")?new(m.Groups[1].Value,name,hash,dir):null;
    }
    internal static UpdateAsset? Folder(string dir,string ext,string current)
    {
        var manifest=new FileInfo(Path.Combine(dir,"SHA256SUMS.txt"));
        if(!manifest.Exists || manifest.Length>65536)throw new InvalidDataException("MANIFEST");
        var entries=new List<UpdateAsset>();
        foreach(string line in File.ReadLines(manifest.FullName))
        {
            var fields=line.Split(' ',StringSplitOptions.RemoveEmptyEntries);
            if(fields.Length!=2)continue;
            var asset=Parse(fields[1],fields[0],ext,dir);
            if(asset!=null && File.Exists(Path.Combine(dir,asset.Name)))entries.Add(asset);
        }
        if(entries.Count==0)throw new InvalidDataException("MANIFEST");
        return entries.Where(a=>Newer(a.Version,current)).MaxBy(a=>Order(a.Version));
    }
    private static async Task<string> GitHub(CancellationToken token,params string[] args)
    {
        var exe=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"GitHub CLI","gh.exe");
        if(!File.Exists(exe))throw new FileNotFoundException("GH");
        var info=new ProcessStartInfo(exe){UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true,CreateNoWindow=true};
        info.Environment["GH_PROMPT_DISABLED"]="1";
        foreach(string arg in args)info.ArgumentList.Add(arg);
        using var process=Process.Start(info)??throw new IOException();
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);timeout.CancelAfter(TimeSpan.FromMinutes(5));
        using var registration=timeout.Token.Register(()=>{try{if(!process.HasExited)process.Kill(true);}catch(InvalidOperationException){}});
        var output=process.StandardOutput.ReadToEndAsync();var errors=process.StandardError.ReadToEndAsync();
        await Task.WhenAll(output,errors,process.WaitForExitAsync(timeout.Token));
        if(process.ExitCode!=0)throw new IOException("GH_ACCESS");
        return await output;
    }
    internal static async Task<UpdateAsset?> Online(string ext,string current,CancellationToken token)
    {
        var tags=new List<string>();
        using(var list=JsonDocument.Parse(await GitHub(token,"api","--paginate","--slurp","repos/"+Repository+"/releases?per_page=100")))
        foreach(var page in list.RootElement.EnumerateArray())
        foreach(var release in page.EnumerateArray())
        {
            var tag=release.GetProperty("tag_name").GetString();
            if(tag?.StartsWith('v')==true && !release.GetProperty("draft").GetBoolean() && Newer(tag[1..],current))tags.Add(tag[1..]);
        }
        var latest=tags.MaxBy(Order);if(latest==null)return null;
        using var json=JsonDocument.Parse(await GitHub(token,"api","repos/"+Repository+"/releases/tags/v"+latest));
        foreach(var a in json.RootElement.GetProperty("assets").EnumerateArray()){
            string name=a.GetProperty("name").GetString()??"";
            if(name!=$"CodexAccountManager-{latest}-win-x64.{ext}")continue;
            string? hash=a.TryGetProperty("digest",out var digest)?digest.GetString():null;
            if(hash?.StartsWith("sha256:")==true && Parse(name,hash[7..],ext,null) is {} asset)return asset;
        }
        throw new InvalidDataException("MANIFEST");
    }
    internal static async Task Fetch(UpdateAsset asset,string target,CancellationToken ct)
    {
        string temp=Path.Combine(Path.GetDirectoryName(target)!,Guid.NewGuid().ToString("N")+".part");
        try{
            if(asset.Directory!=null){
                using var input=File.OpenRead(Path.Combine(asset.Directory,asset.Name));
                using var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None,81920,true);
                await input.CopyToAsync(output,ct);
            }else await GitHub(ct,"release","download","v"+asset.Version,"--repo",Repository,"--pattern",asset.Name,"--output",temp);
            using(var stream=File.OpenRead(temp))
                if(!Convert.ToHexString(await SHA256.HashDataAsync(stream,ct)).Equals(asset.Hash,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("HASH");
            File.Move(temp,target,true);
        }finally{File.Delete(temp);}
    }
}
