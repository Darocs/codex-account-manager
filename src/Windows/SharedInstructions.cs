using System.IO;
using System.Security.Cryptography;
using System.Text;
using AccountManager.Core;

namespace AccountManager.Windows;

public static class SharedInstructions
{
    private const string Begin="<!-- CAM shared instructions -->",End="<!-- /CAM shared instructions -->";
    private static readonly UTF8Encoding Utf8=new(false,true);
    public sealed record Document(string Path,string Original,string Rules,string? Digest);

    public static Document[] Read(SharedPair pair)=>new[]{pair.First,pair.Second}
        .Select(id=>Read(WindowsDesktop.AccountHome(id))).ToArray();

    internal static Document Read(string home)
    {
        string path=Path.Combine(home,"AGENTS.override.md");
        CheckPath(path);
        if(!File.Exists(path) || new FileInfo(path).Length==0)path=Path.Combine(home,"AGENTS.md");
        CheckPath(path);
        bool exists=File.Exists(path);
        byte[] bytes=exists?File.ReadAllBytes(path):[];
        string original=Utf8.GetString(bytes);
        var (start,end)=Range(original);
        string rules=start<0?"":original[(start+Begin.Length)..end].Trim('\r','\n');
        return new(path,original,rules,exists?Convert.ToHexString(SHA256.HashData(bytes)):null);
    }

    private static void CheckPath(string path)
    {
        for(var dir=new DirectoryInfo(Path.GetDirectoryName(path)!);dir!=null;dir=dir.Parent)
            if(dir.Exists && dir.Attributes.HasFlag(FileAttributes.ReparsePoint))throw new IOException("RULES_PATH");
        if(File.Exists(path) && File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))throw new IOException("RULES_PATH");
    }

    private static (int,int) Range(string text)
    {
        int start=text.IndexOf(Begin,StringComparison.Ordinal),end=text.IndexOf(End,StringComparison.Ordinal);
        if(start<0 && end<0)return (-1,-1);
        if(start<0 || end<start || start!=text.LastIndexOf(Begin,StringComparison.Ordinal) || end!=text.LastIndexOf(End,StringComparison.Ordinal))
            throw new InvalidDataException("RULES_MARKERS");
        return (start,end);
    }

    public static void Save(Document[] docs,string rules)
    {
        rules=rules.Trim().ReplaceLineEndings("\n");
        if(rules.Length>8000 || rules.Contains(Begin) || rules.Contains(End))throw new InvalidDataException("RULES_MARKERS");
        foreach(var doc in docs){
            var live=Read(Path.GetDirectoryName(doc.Path)!);
            if(live.Path!=doc.Path || (live.Digest!=doc.Digest && live.Rules.ReplaceLineEndings("\n")!=rules))throw new IOException("RULES_CHANGED");
        }
        foreach(var doc in docs){
            if(doc.Rules.ReplaceLineEndings("\n")==rules)continue;
            var (start,end)=Range(doc.Original);
            string block=rules.Length==0?"":Begin+"\n"+rules+"\n"+End;
            string result=start<0?doc.Original+(doc.Original.Length==0?"":"\n\n")+block+"\n":doc.Original[..start]+block+doc.Original[(end+End.Length)..];
            if(Utf8.GetByteCount(result)>32768)throw new IOException("RULES_SIZE");
            string folder=Path.GetDirectoryName(doc.Path)!;
            Directory.CreateDirectory(folder);
            string temp=Path.Combine(folder,Guid.NewGuid().ToString("N")+".tmp");
            try{
                File.WriteAllText(temp,result,Utf8);
                var material=new ConversationCopies.Material(temp,ConversationCopies.Digest(temp),"");
                if(!ConversationCopies.Install(material,doc.Path,doc.Digest))throw new IOException("RULES_CHANGED");
            }finally{File.Delete(temp);}
        }
        if(docs.Any(doc=>Read(Path.GetDirectoryName(doc.Path)!).Rules.ReplaceLineEndings("\n")!=rules))throw new IOException("RULES_CHANGED");
    }
}
