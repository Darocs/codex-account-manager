using System.Text.Json;
using System.Text.RegularExpressions;
using Tomlyn;
using Tomlyn.Model;

namespace AccountManager.Core;

public sealed record TransferItem(string Kind,string Name,HistoryEntry? Chat=null,Dictionary<string,byte[]>? Files=null,string? Endpoint=null,string? TokenVariable=null);
public sealed record ExportChoice(string Kind,string Name,Func<TransferItem> Read);
public static class TransferBundle
{
    private const int FileLimit=1024*1024, SkillLimit=4*1024*1024;
    private static readonly Regex Identifier=new(@"^[A-Za-z0-9_][A-Za-z0-9_.-]{0,99}$");
    private static readonly HashSet<string> Extensions=new(StringComparer.OrdinalIgnoreCase){".md",".txt",".rst",".yaml",".yml",".json",".toml",".py",".ps1",".sh",".js",".ts",".css",".html",".svg",".png",".jpg",".csv"};
    private static bool Normal(string s)=>!string.IsNullOrWhiteSpace(s) && Identifier.IsMatch(s) && !s.EndsWith('.') && !Regex.IsMatch(s,@"^(CON|NUL|PRN|AUX|COM[0-9]|LPT[0-9])(?:\.|$)",RegexOptions.IgnoreCase);
    private static bool Relative(string s)=>s.Length<=220 && s.Split('/').All(part=>Normal(part) && !Regex.IsMatch(part,@"^(?:auth|credentials?|secrets?|settings\.local)(?:\.|$)",RegexOptions.IgnoreCase)) && Extensions.Contains(Path.GetExtension(s));
    private static bool Address(string? s)=>s!=null && s.Length<=1024 && Uri.TryCreate(s,UriKind.Absolute,out var u) && u.Scheme=="https" && string.IsNullOrEmpty(u.UserInfo+u.Query+u.Fragment) && !s.Any(char.IsControl);
    public static void CheckPath(string path)
    {
        for(FileSystemInfo? node=Directory.Exists(path)?new DirectoryInfo(path):new FileInfo(path); node!=null;node=node is DirectoryInfo d?d.Parent:((FileInfo)node).Directory)
            if((node.Exists || node.LinkTarget!=null) && node.Attributes.HasFlag(FileAttributes.ReparsePoint))throw new InvalidDataException("LINK");
    }
    public static List<ExportChoice> Discover(string home,IEnumerable<string> roots,IEnumerable<HistoryEntry> chats)
    {
        var items=chats.Select(c=>new ExportChoice("chat",c.Title,()=>new("chat",c.Title,Chat:c))).ToList();
        var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(string root in roots){
            CheckPath(root);
            if(!Directory.Exists(root))continue;
            foreach(var dir in new DirectoryInfo(root).EnumerateDirectories().OrderBy(d=>d.Name)){
                if(!Normal(dir.Name) || dir.Attributes.HasFlag(FileAttributes.ReparsePoint) || !File.Exists(Path.Combine(dir.FullName,"SKILL.md")) || !seen.Add(dir.Name))continue;
                items.Add(new("skill",dir.Name,()=>ReadSkill(dir)));
            }
        }
        var file=Path.Combine(home,"config.toml");CheckPath(file);
        if(!File.Exists(file))return items;
        var tables=Toml.ToModel(File.ReadAllText(file));
        if(tables.TryGetValue("plugins",out var plugins) && plugins is TomlTable p)
            foreach(var (name,value) in p)
                if(PluginId(name) && value is TomlTable settings && settings.TryGetValue("enabled",out var enabled) && enabled is true)
                    items.Add(new("plugin",name,()=>new("plugin",name)));
        if(tables.TryGetValue("mcp_servers",out var servers) && servers is TomlTable m)
            foreach(var (name,value) in m){
                if(!Normal(name)||value is not TomlTable fields)continue;
                string? url=fields.TryGetValue("url",out var address)?address as string:null;
                string? variable=fields.TryGetValue("bearer_token_env_var",out var env)?env as string:null;
                bool portable=Address(url) && fields.Keys.All(k=>k is "url" or "enabled" or "bearer_token_env_var" or "startup_timeout_sec" or "tool_timeout_sec") && (!fields.TryGetValue("enabled",out var enabled)||enabled is true);
                string kind=portable?"mcp":"mcp-manual";
                items.Add(new(kind,name,()=>new(kind,name,Endpoint:portable?url:null,TokenVariable:portable?variable:null)));
            }
        return items;
    }
    private static bool PluginId(string s)=>s.Split('@') is [var plugin,var market] && Normal(plugin) && Normal(market);
    private static TransferItem ReadSkill(DirectoryInfo dir)
    {
        CheckPath(dir.FullName);var files=new Dictionary<string,byte[]>(StringComparer.OrdinalIgnoreCase);long total=0;
        var pending=new Stack<DirectoryInfo>();pending.Push(dir);
        while(pending.TryPop(out var folder)){
            foreach(var entry in folder.EnumerateFileSystemInfos()){
                if(entry.Name.StartsWith('.') || entry.Name is "__pycache__" or "node_modules" || entry.Attributes.HasFlag(FileAttributes.ReparsePoint))continue;
                if(entry is DirectoryInfo sub){if(Normal(sub.Name))pending.Push(sub);continue;}
                string name=Path.GetRelativePath(dir.FullName,entry.FullName).Replace('\\','/');
                if(!Relative(name))continue;
                long size=((FileInfo)entry).Length;
                if(size>FileLimit || (total+=size)>SkillLimit || files.Count>=150)throw new InvalidDataException("SKILL_SIZE");
                files.Add(name,File.ReadAllBytes(entry.FullName));
            }
        }
        var item=new TransferItem("skill",dir.Name,Files:files);Validate(item);return item;
    }
    private static void Validate(TransferItem i)
    {
        bool valid=i.Kind switch{
            "chat"=>i.Chat is {Id:var id,Title:{Length:>0 and <=120},Body:{Length:>0 and <=SharedHistory.MaxText}} && id!=Guid.Empty && i.Name==i.Chat.Title,
            "skill"=>Normal(i.Name) && i.Files is {Count:>0 and <=150} f && f.ContainsKey("SKILL.md") && f.Keys.Distinct(StringComparer.OrdinalIgnoreCase).Count()==f.Count && f.All(k=>Relative(k.Key) && k.Value is {Length:<=FileLimit}) && f.Sum(k=>(long)k.Value.Length)<=SkillLimit,
            "mcp"=>Normal(i.Name) && Address(i.Endpoint) && (i.TokenVariable==null || Regex.IsMatch(i.TokenVariable,"^[A-Za-z_][A-Za-z0-9_]{0,99}$")),
            "mcp-manual"=>Normal(i.Name),
            "plugin"=>PluginId(i.Name),
            _=>false};
        if(!valid)throw new InvalidDataException("BUNDLE_ITEM");
    }
    public static void Save(string path,string phrase,IEnumerable<ExportChoice> selected)
    {
        var entries=new List<HistoryEntry>();long total=0;
        foreach(var source in selected){var item=source.Read();Validate(item);var json=JsonSerializer.Serialize(item);
            if((total+=System.Text.Encoding.UTF8.GetByteCount(json))>12*1024*1024 || entries.Count>=512)throw new InvalidDataException("BUNDLE_SIZE");
            entries.Add(new(Guid.NewGuid(),DateTimeOffset.UtcNow,"CAM transfer 1",json));}
        if(entries.Count==0)throw new InvalidDataException("EMPTY");
        string temp=Path.Combine(Path.GetDirectoryName(path)!,Guid.NewGuid().ToString("N")+".camtransfer");
        try{using(var encrypted=SharedHistory.Open(temp,phrase,true,".camtransfer"))encrypted.SetBundle(entries);File.Move(temp,path,false);}
        finally{File.Delete(temp);}
    }
    public static List<TransferItem> Load(string path,string phrase)
    {
        using var package=SharedHistory.Open(path,phrase,false,".camtransfer");
        return package.Read().Select(e=>{if(e.Title!="CAM transfer 1")throw new InvalidDataException();var i=JsonSerializer.Deserialize<TransferItem>(e.Body)??throw new InvalidDataException();Validate(i);return i;}).ToList();
    }
    public static bool InstallSkill(string root,TransferItem item)
    {
        Validate(item);if(item.Kind!="skill")throw new InvalidDataException();
        CheckPath(root);Directory.CreateDirectory(root);
        string target=Path.Combine(root,item.Name);CheckPath(target);
        if(Directory.Exists(target))return false;
        string work=Path.Combine(root,".cam-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(work);
        try{
            foreach(var (name,data) in item.Files!){
                string file=Path.Combine(work,name);Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                using var output=new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None);output.Write(data);
            }
            Directory.Move(work,target);return true;
        }finally{if(Directory.Exists(work))Directory.Delete(work,true);}
    }
    public static bool Configured(string home,TransferItem item)
    {
        string path=Path.Combine(home,"config.toml");CheckPath(path);if(!File.Exists(path))return false;
        return Toml.ToModel(File.ReadAllText(path)).TryGetValue(item.Kind=="plugin"?"plugins":"mcp_servers",out var table) && table is TomlTable t && t.ContainsKey(item.Name);
    }
}
