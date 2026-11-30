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
    private static readonly System.Net.Http.HttpClient Client=CreateClient();
    private static System.Net.Http.HttpClient CreateClient()
    {
        var client=new System.Net.Http.HttpClient{Timeout=TimeSpan.FromMinutes(5)};
        client.DefaultRequestHeaders.UserAgent.ParseAdd("CodexAccountManager/0.1");
        return client;
    }
    internal static async Task<UpdateAsset?> Online(string ext,string current,CancellationToken token)
    {
        UpdateAsset? latest=null;
        for(int page=1;;page++){
            using var response=await Client.GetAsync($"https://api.github.com/repos/{Repository}/releases?per_page=100&page={page}",token);
            response.EnsureSuccessStatusCode();
            using var data=JsonDocument.Parse(await response.Content.ReadAsStreamAsync(token));
            foreach(var release in data.RootElement.EnumerateArray()){
                string? tag=release.GetProperty("tag_name").GetString();
                if(release.GetProperty("draft").GetBoolean() || tag?.StartsWith('v')!=true || !Newer(tag[1..],latest?.Version??current))continue;
                foreach(var item in release.GetProperty("assets").EnumerateArray()){
                    string name=item.GetProperty("name").GetString()??"";
                    if(name!=$"CodexAccountManager-{tag[1..]}-win-x64.{ext}")continue;
                    string? digest=item.TryGetProperty("digest",out var hash)?hash.GetString():null;
                    if(digest?.StartsWith("sha256:")!=true || Parse(name,digest[7..],ext,null) is not {} asset)throw new InvalidDataException("MANIFEST");
                    latest=asset;break;
                }
            }
            if(data.RootElement.GetArrayLength()<100)return latest;
        }
    }
    internal static async Task Fetch(UpdateAsset asset,string target,CancellationToken ct)
    {
        string temp=Path.Combine(Path.GetDirectoryName(target)!,Guid.NewGuid().ToString("N")+".part");
        try{
            if(asset.Directory!=null){
                using var input=File.OpenRead(Path.Combine(asset.Directory,asset.Name));
                using var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None,81920,true);
                await input.CopyToAsync(output,ct);
            }else{
                var address=$"https://github.com/{Repository}/releases/download/v{asset.Version}/{asset.Name}";
                using var response=await Client.GetAsync(address,System.Net.Http.HttpCompletionOption.ResponseHeadersRead,ct);
                response.EnsureSuccessStatusCode();
                using var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None,81920,true);
                await response.Content.CopyToAsync(output,ct);
            }
            using(var stream=File.OpenRead(temp))
                if(!Convert.ToHexString(await SHA256.HashDataAsync(stream,ct)).Equals(asset.Hash,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("HASH");
            File.Move(temp,target,true);
        }finally{File.Delete(temp);}
    }
}
