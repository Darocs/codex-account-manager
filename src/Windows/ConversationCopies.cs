using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace AccountManager.Windows;

// Each copy contains only visible chat messages. Both the source and any locally edited copy remain independently usable.
internal static class ConversationCopies
{
    internal const string Originator="codex_account_manager";
    internal sealed record Receipt(string From,Guid Source,string To,Guid Copy,string Relative,string SourceStamp,string Digest,string Transcript,bool Named=true,string? TitleHash=null);
    internal sealed record Material(string Temp,string Digest,string Transcript);
    internal static string Stamp(Conversation c)
    {
        long length=-1,ticks=0;
        if(c.Path is {} path && File.Exists(path)){var f=new FileInfo(path);length=f.Length;ticks=f.LastWriteTimeUtc.Ticks;}
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{c.Updated}/{length}/{ticks}/{c.Archived}/{c.Title}")));
    }

    internal static Guid CopyId(string from,Guid original,string to,Guid? after=null)=>
        new(SHA256.HashData(Encoding.UTF8.GetBytes($"cam-native-v1/{from}/{original:D}/{to}/{after}")).AsSpan(0,16));

    internal static string Relative(Conversation source,Guid id)
    {
        var utc=DateTimeOffset.FromUnixTimeSeconds(source.Created).UtcDateTime;
        string name=$"rollout-{utc:yyyy-MM-ddTHH-mm-ss}-{id:D}.jsonl";
        return source.Archived?Path.Combine("archived_sessions",name):Path.Combine("sessions",utc.ToString("yyyy/MM/dd",System.Globalization.CultureInfo.InvariantCulture),name);
    }

    internal static string CopyPath(string home,string relative,Guid id)
    {
        if(Path.IsPathRooted(relative) || !Path.GetFileName(relative).EndsWith("-"+id.ToString("D")+".jsonl",StringComparison.Ordinal))throw new InvalidDataException("HISTORY_PATH");
        string full=Path.GetFullPath(Path.Combine(home,relative));
        bool inside=new[]{"sessions","archived_sessions"}.Any(name=>full.StartsWith(Path.Combine(home,name)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase));
        if(!inside)throw new InvalidDataException("HISTORY_PATH");
        // Never follow a redirected history directory or a replaced rollout file.
        for(var dir=new DirectoryInfo(Path.GetDirectoryName(full)!);dir!=null;dir=dir.Parent)
            if(dir.Exists && dir.Attributes.HasFlag(FileAttributes.ReparsePoint))throw new IOException("HISTORY_PATH");
        if(File.Exists(full) && File.GetAttributes(full).HasFlag(FileAttributes.ReparsePoint))throw new IOException("HISTORY_PATH");
        return full;
    }

    internal static async Task<Material> Prepare(string folder,CodexChatReader reader,Conversation source,Guid id,CancellationToken token,int skipTurns=0,string? prefixPath=null)
    {
        string tmp=Path.Combine(folder,Guid.NewGuid().ToString("N")+".tmp");
        try{
            using var content=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            using(var file=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            using(var writer=new StreamWriter(file,new UTF8Encoding(false))){
                string when=Iso(source.Created);
                void Event(string type,object payload)=>writer.WriteLine(JsonSerializer.Serialize(new {timestamp=when,type,payload}));
                if(prefixPath!=null){
                    using var original=File.OpenRead(prefixPath);
                    original.CopyTo(file);
                    if(file.Length>0)file.WriteByte((byte)'\n');
                }else Event("session_meta",new {id=id.ToString(),timestamp=when,cwd=source.Cwd,originator=Originator,cli_version="0.1",source="cli",model_provider="openai"});
                await foreach(var turn in reader.Transcript(source.Id,token)){
                    if(skipTurns>0){skipTurns--;continue;}
                    if(!turn.Complete)throw new InvalidOperationException("HISTORY_ACTIVE");
                    var turnId=turn.Id;
                    when=Iso(turn.Started??source.Created);
                    Event("event_msg",new {type="task_started",turn_id=turnId,started_at=turn.Started??source.Created});
                    foreach(var line in turn.Lines){
                        bool user=line.Role=="user";
                        content.AppendData(JsonSerializer.SerializeToUtf8Bytes(line));
                        Event("response_item",new {type="message",role=line.Role,content=new[]{new {type=user?"input_text":"output_text",text=line.Text}}});
                        if(user)Event("event_msg",new {type="user_message",message=line.Text,images=Array.Empty<string>(),local_images=Array.Empty<string>(),text_elements=Array.Empty<string>()});
                        else Event("event_msg",new {type="agent_message",message=line.Text,phase="final_answer"});
                    }
                    when=Iso(turn.Ended??turn.Started??source.Created);
                    Event("event_msg",new {type="task_complete",turn_id=turnId});
                }
                writer.Flush();file.Flush(true);
            }
            using var input=File.OpenRead(tmp);
            return new(tmp,Convert.ToHexString(SHA256.HashData(input)),Convert.ToHexString(content.GetHashAndReset()));
        }catch{File.Delete(tmp);throw;}
    }
    private static string Iso(long seconds)=>DateTimeOffset.FromUnixTimeSeconds(seconds).UtcDateTime.ToString("O");
    internal static string Digest(string path)
    {
        using var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
        return Convert.ToHexString(SHA256.HashData(file));
    }
    internal static bool ProjectionOnly(string path,Guid id)
    {
        // Desktop may rewrite a CAM rollout to add its own rendering of the same messages.
        // A tool call, an active turn or any other record makes the destination an independent branch.
        bool header=false,complete=false;
        foreach(string line in File.ReadLines(path)){
            if(string.IsNullOrWhiteSpace(line))continue;
            using var doc=JsonDocument.Parse(line);var row=doc.RootElement;
            var payload=row.GetProperty("payload");
            string? Field(string key)=>payload.TryGetProperty(key,out var field) && field.ValueKind==JsonValueKind.String?field.GetString():null;
            switch(row.GetProperty("type").GetString()){
                case "session_meta":
                    if(header || Field("originator")!=Originator || Field("id")!=id.ToString())return false;
                    header=true;break;
                case "response_item" when Field("type")=="message" && Field("role") is "user" or "assistant":break;
                case "event_msg":
                    switch(Field("type")){
                        case "task_started":complete=false;break;
                        case "task_complete":complete=true;break;
                        case "user_message":case "agent_message":break;
                        case "item_completed" when payload.TryGetProperty("item",out var item) && item.TryGetProperty("type",out var kind) && kind.GetString() is "AgentMessage" or "UserMessage":break;
                        default:return false;
                    }
                    break;
                default:return false;
            }
        }
        return header && complete;
    }
    // Windows permits replacing an open destination with the POSIX rename flag (Windows 10+).
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    private static extern SafeFileHandle CreateFileW(string name,uint access,uint share,IntPtr security,uint creation,uint flags,IntPtr template);
    [DllImport("kernel32.dll",SetLastError=true)]
    private static extern bool SetFileInformationByHandle(SafeFileHandle file,int kind,IntPtr info,int bytes);
    private static void ReplaceWhileOpen(string source,string destination)
    {
        using var handle=CreateFileW(source,0x10000,7,IntPtr.Zero,3,0,IntPtr.Zero);
        if(handle.IsInvalid)throw new IOException("HISTORY_REPLACE",Marshal.GetExceptionForHR(Marshal.GetHRForLastWin32Error()));
        byte[] name=Encoding.Unicode.GetBytes(Path.GetFullPath(destination));
        int rootOffset=IntPtr.Size, lengthOffset=rootOffset+IntPtr.Size, nameOffset=lengthOffset+4;
        int bytes=nameOffset+name.Length+2;
        IntPtr info=Marshal.AllocHGlobal(bytes);
        try{
            Marshal.Copy(new byte[bytes],0,info,bytes);
            Marshal.WriteInt32(info,3); // FILE_RENAME_REPLACE_IF_EXISTS | FILE_RENAME_POSIX_SEMANTICS
            Marshal.WriteIntPtr(info,rootOffset,IntPtr.Zero);
            Marshal.WriteInt32(info,lengthOffset,name.Length);Marshal.Copy(name,0,info+nameOffset,name.Length);
            if(!SetFileInformationByHandle(handle,22,info,bytes))throw new IOException("HISTORY_REPLACE",Marshal.GetExceptionForHR(Marshal.GetHRForLastWin32Error()));
        }finally{Marshal.FreeHGlobal(info);}
    }
    // Hold a handle denying writes throughout the comparison and atomic replacement.
    internal static bool Install(Material material,string path,string? expected)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if(!File.Exists(path)){if(expected!=null)return false;File.Move(material.Temp,path);return true;}
        using var guard=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete);
        string current=Convert.ToHexString(SHA256.HashData(guard));
        if(current==material.Digest)return true;
        if(expected==null || current!=expected)return false;
        ReplaceWhileOpen(material.Temp,path);return true;
    }
}
