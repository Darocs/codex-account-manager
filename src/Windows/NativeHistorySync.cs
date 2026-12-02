using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AccountManager.Core;
using static AccountManager.Windows.ConversationCopies;

namespace AccountManager.Windows;

public sealed record HistorySyncResult(int Written,int Unchanged,int Failed,bool SidebarPending=false,int Pending=0,int Conflicts=0);

public static partial class NativeHistorySync
{
    private sealed record Side(string Key,string Home,CodexChatReader Reader,Dictionary<Guid,Conversation> Chats);

    public static async Task<HistorySyncResult> Run(SharedPair pair,string folder,CancellationToken ct)
    {
        string first=WindowsDesktop.AccountHome(pair.First),second=WindowsDesktop.AccountHome(pair.Second);
        using var a=new CodexChatReader(pair.First);
        using var b=new CodexChatReader(pair.Second);
        await Task.WhenAll(a.Initialize(ct),b.Initialize(ct));
        var logins=await Task.WhenAll(a.Login(ct),b.Login(ct));
        if(pair.FirstLogin!=Identity(logins[0]) || pair.SecondLogin!=Identity(logins[1]))throw new InvalidOperationException("HISTORY_ACCOUNT");
        return await Sync(folder,first,second,a,b,ct,home=>WindowsDesktop.ProfileRunning(home==first?pair.First:pair.Second));
    }

    public static string Identity(CodexLogin who)
    {
        if(who.Kind!="chatgpt" || string.IsNullOrWhiteSpace(who.Email))throw new InvalidOperationException("HISTORY_ACCOUNT");
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(who.Email.Trim().ToUpperInvariant())));
    }

    internal static async Task<HistorySyncResult> Sync(string folder,string homeA,string homeB,CodexChatReader a,CodexChatReader b,CancellationToken ct,Func<string,bool>? running=null)
    {
        static string Key(string home)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(home).TrimEnd(Path.DirectorySeparatorChar).ToUpperInvariant())));
        if(Key(homeA)==Key(homeB))throw new InvalidDataException("SHARED_HOME");
        Directory.CreateDirectory(folder);
        using var guard=new FileStream(Path.Combine(folder,"native-history.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
        string index=Path.Combine(folder,"native-history-index.json");
        var receipts=File.Exists(index)?JsonSerializer.Deserialize<List<Receipt>>(File.ReadAllBytes(index))??throw new InvalidDataException():new List<Receipt>();
        void Save(){
            string temp=index+"."+Guid.NewGuid().ToString("N")+".tmp";
            try{
                using(var f=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){JsonSerializer.Serialize(f,receipts);f.Flush(true);}
                File.Move(temp,index,true);
            }finally{File.Delete(temp);}
        }
        var lists=await Task.WhenAll(a.Conversations(ct),b.Conversations(ct));
        var first=new Side(Key(homeA),homeA,a,lists[0].ToDictionary(c=>c.Id));
        var second=new Side(Key(homeB),homeB,b,lists[1].ToDictionary(c=>c.Id));
        int written=0,unchanged=0,failed=0,deferred=0,conflicts=0;
        var handled=new HashSet<(string,Guid)>();
        foreach(var prior in receipts.GroupBy(r=>(r.From,r.Source,r.To)).Select(g=>g.Last()).ToArray()){
            var source=prior.From==first.Key?first:second;
            var dest=source==first?second:first;
            if(source.Key!=prior.From || dest.Key!=prior.To || !source.Chats.TryGetValue(prior.Source,out var original) ||
                !dest.Chats.TryGetValue(prior.Copy,out var copy) || original.Path==null || copy.Path==null)continue;
            try{
                var (result,state)=await Reconcile(source,dest,original,copy,prior,running,ct);
                if(result==Merge.Diverged)continue;
                if(result==Merge.Conflict)conflicts++;
                else if(result==Merge.Pending)deferred++;
                else if(result==Merge.Updated)written++;
                else unchanged++;
                if(state!=prior){receipts[receipts.IndexOf(prior)]=state;Save();}
            }catch(Exception ex) when(ex is IOException or InvalidOperationException or UnauthorizedAccessException or JsonException or KeyNotFoundException or Microsoft.Data.Sqlite.SqliteException){failed++;}
            handled.Add((source.Key,original.Id));handled.Add((dest.Key,copy.Id));
        }
        foreach(var (source,dest) in new[]{(first,second),(second,first)}){
            var verify=new List<Guid>();
            foreach(var chat in source.Chats.Values){
                ct.ThrowIfCancellationRequested();
                try{
                    if(handled.Contains((source.Key,chat.Id)))continue;
                    string stamp=Stamp(chat);
                    var incoming=receipts.LastOrDefault(r=>r.To==source.Key && r.Copy==chat.Id);
                    if(incoming!=null){
                        var local=Located(source,chat.Id,incoming.Relative);
                        if(File.Exists(local) && Digest(local)==incoming.Digest)continue;
                        // Desktop can append bookkeeping on opening a copy. Only actual message edits travel back.
                        if(await source.Reader.VisibleDigest(chat.Id,ct)==incoming.Transcript)continue;
                    }else if(chat.Originator==Originator)continue;

                    var prior=receipts.LastOrDefault(r=>r.From==source.Key && r.Source==chat.Id && r.To==dest.Key);
                    Guid next=prior?.Copy??CopyId(source.Key,chat.Id,dest.Key);
                    for(int attempt=0;;attempt++){
                        if(attempt>16)throw new IOException("HISTORY_CONFLICT");
                        string relative=prior?.Relative??Relative(chat,next);
                        string path=Located(dest,next,relative);
                        relative=Path.GetRelativePath(dest.Home,path);
                        if(prior!=null && prior.SourceStamp==stamp && File.Exists(path)){
                            if(!prior.Named){
                                await dest.Reader.NameConversation(next,chat.Title,ct,chat.Archived);
                                receipts[receipts.IndexOf(prior)]=prior with {Named=true};Save();
                            }
                            verify.Add(next);unchanged++;break;
                        }
                        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                        var material=await Prepare(Path.GetDirectoryName(path)!,source.Reader,chat,next,ct);
                        try{
                            string? expected=prior?.Digest;
                            if(prior!=null && File.Exists(path)){
                                string actual=Digest(path);
                                if(actual!=expected && ProjectionOnly(path,next) && await dest.Reader.VisibleDigest(next,ct)==prior.Transcript)expected=actual;
                            }
                            if(!Install(material,path,expected)){
                                // The recipient continued working in their copy. Preserve it as a separate branch.
                                next=CopyId(source.Key,chat.Id,dest.Key,next);prior=null;continue;
                            }
                            var receipt=new Receipt(source.Key,chat.Id,dest.Key,next,relative,stamp,material.Digest,material.Transcript,false,TitleHash(chat.Title));
                            if(prior!=null)receipts.Remove(prior);
                            receipts.Add(receipt);Save();
                            await dest.Reader.NameConversation(next,chat.Title,ct,chat.Archived);
                            receipts[receipts.IndexOf(receipt)]=receipt with {Named=true};Save();
                            verify.Add(next);written++;break;
                        }finally{File.Delete(material.Temp);}
                    }
                }catch(InvalidOperationException ex) when(ex.Message=="HISTORY_ACTIVE"){deferred++;}
                catch(Exception ex) when(ex is IOException or InvalidOperationException or UnauthorizedAccessException or JsonException or KeyNotFoundException or ArgumentOutOfRangeException){failed++;}
            }
            if(verify.Count>0){
                var visible=(await dest.Reader.Conversations(ct)).Select(c=>c.Id).ToHashSet();
                failed+=verify.Count(id=>!visible.Contains(id));
            }
        }

        bool pending=false;
        foreach(var (source,dest) in new[]{(first,second),(second,first)}){
            var applicable=receipts.Where(r=>r.From==source.Key && r.To==dest.Key && source.Chats.ContainsKey(r.Source) &&
                File.Exists(Located(dest,r.Copy,r.Relative)));
            if(!await DesktopSidebar.Sync(source.Key,source.Home,dest.Home,()=>running?.Invoke(dest.Home)==true,source.Reader,dest.Reader,source.Chats,applicable,ct))pending=true;
        }
        return new(written,unchanged,failed,pending,deferred,conflicts);
    }

    private static string Located(Side side,Guid id,string relative)
    {
        if(side.Chats.TryGetValue(id,out var existing) && existing.Path is {} path)relative=Path.GetRelativePath(side.Home,path);
        return CopyPath(side.Home,relative,id);
    }
}
