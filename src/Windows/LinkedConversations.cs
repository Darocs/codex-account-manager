using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using static AccountManager.Windows.ConversationCopies;

namespace AccountManager.Windows;

public static partial class NativeHistorySync
{
    private enum Merge { Unchanged, Updated, Pending, Conflict, Diverged }
    private sealed record TurnSummary(List<string> Turns,string Digest,bool Complete,bool ContainsBase);

    private static async Task<TurnSummary> Summarize(CodexChatReader reader,Guid id,string baseline,CancellationToken ct)
    {
        using var all=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var turns=new List<string>();
        bool complete=true,containsBase=Convert.ToHexString(all.GetCurrentHash())==baseline;
        await foreach(var turn in reader.Transcript(id,ct)){
            using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            foreach(var line in turn.Lines){
                byte[] bytes=JsonSerializer.SerializeToUtf8Bytes(line);
                hash.AppendData(bytes);all.AppendData(bytes);
            }
            turns.Add(Convert.ToHexString(hash.GetHashAndReset()));
            complete &= turn.Complete;
            containsBase |= Convert.ToHexString(all.GetCurrentHash())==baseline;
        }
        return new(turns,Convert.ToHexString(all.GetHashAndReset()),complete,containsBase);
    }

    private static string TitleHash(string value)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    private sealed record NameChange(string Name,DateTimeOffset At);
    private static List<NameChange> NameHistory(string home,Guid id)
    {
        string path=Path.Combine(home,"session_index.jsonl");
        var history=new List<NameChange>();
        if(!File.Exists(path) || File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))return history;
        foreach(var line in File.ReadLines(path)){
            if(!line.Contains(id.ToString(),StringComparison.OrdinalIgnoreCase))continue;
            using var row=JsonDocument.Parse(line);var data=row.RootElement;
            if(!data.TryGetProperty("id",out var thread) || thread.ValueKind!=JsonValueKind.String || !thread.TryGetGuid(out var found) ||
                found!=id || !data.TryGetProperty("thread_name",out var name) || name.ValueKind!=JsonValueKind.String ||
                name.GetString() is not {} title || !data.TryGetProperty("updated_at",out var time) || time.ValueKind!=JsonValueKind.String || !time.TryGetDateTimeOffset(out var at))continue;
            history.Add(new(title,at));
        }
        return history;
    }

    private static bool RenamedAfter(List<NameChange> changed,List<NameChange> stationary,string oldName,string newName)
    {
        if(changed.Count<2 || stationary.Count==0 || stationary.Any(c=>c.Name!=oldName))return false;
        var ordered=changed.OrderBy(c=>c.At).ToList();
        return ordered[^1].Name==newName && ordered[^1].At>stationary.Max(c=>c.At) && ordered.Any(c=>c.Name==oldName);
    }

    private static async Task<(Merge Result,Receipt State)> Reconcile(Side left,Side right,Conversation original,
        Conversation copy,Receipt receipt,Func<string,bool>? running,CancellationToken ct)
    {
        string leftPath=Located(left,original.Id,Path.GetRelativePath(left.Home,original.Path!));
        string rightPath=Located(right,copy.Id,receipt.Relative);
        string before=Stamp(original),rightBefore=Stamp(copy),digest=Digest(rightPath);
        bool changed=false;
        string transcript=receipt.Transcript;
        if(before!=receipt.SourceStamp || digest!=receipt.Digest){
            var snapshots=await Task.WhenAll(Summarize(left.Reader,original.Id,receipt.Transcript,ct),Summarize(right.Reader,copy.Id,receipt.Transcript,ct));
            var a=snapshots[0];var b=snapshots[1];
            if(a.Digest!=b.Digest){
                if(!a.Complete || !b.Complete)return (Merge.Pending,receipt);
                bool toOriginal=a.Turns.Count<b.Turns.Count;
                var shorter=toOriginal?a:b;
                var longer=toOriginal?b:a;
                bool extension=shorter.ContainsBase && longer.Turns.Count>shorter.Turns.Count &&
                    longer.Turns.Take(shorter.Turns.Count).SequenceEqual(shorter.Turns);
                bool refreshProjection=!extension && b.Digest==receipt.Transcript && ProjectionOnly(rightPath,copy.Id);
                if(refreshProjection)toOriginal=false;
                else if(!extension)return (a.ContainsBase && b.ContainsBase && a.Digest!=receipt.Transcript && b.Digest!=receipt.Transcript ?Merge.Diverged:Merge.Conflict,receipt);
                var target=toOriginal?left:right;
                var donor=toOriginal?right:left;
                var targetChat=toOriginal?original:copy;
                var donorChat=toOriginal?copy:original;
                string path=toOriginal?leftPath:rightPath;
                if(running?.Invoke(target.Home)==true)return (Merge.Pending,receipt);
                string expected=toOriginal?Digest(leftPath):digest;
                if(before!=Stamp(original) || rightBefore!=Stamp(copy))return (Merge.Pending,receipt);
                var cursor=PaginatedHistory.Position(target.Home,targetChat.Id);
                if(refreshProjection && cursor!=null)return (Merge.Conflict,receipt);
                var material=await Prepare(Path.GetDirectoryName(path)!,donor.Reader,donorChat,targetChat.Id,ct,refreshProjection?0:shorter.Turns.Count,refreshProjection || cursor!=null?null:path);
                try{
                    bool Running()=>running?.Invoke(target.Home)==true;
                    if(before!=Stamp(original) || rightBefore!=Stamp(copy) || Running())return (Merge.Pending,receipt);
                    bool installed=cursor!=null?await PaginatedHistory.Append(target.Home,path,targetChat.Id,cursor,material,expected,
                        longer.Turns.Count-shorter.Turns.Count,Running,ct):Install(material,path,expected);
                    if(!installed)return (Merge.Pending,receipt);
                }finally{File.Delete(material.Temp);}
                string resultDigest=toOriginal?b.Digest:a.Digest;
                if(await target.Reader.VisibleDigest(targetChat.Id,ct)!=resultDigest)throw new IOException("HISTORY_VERIFY");
                if(toOriginal)before=Stamp(original);
                else {rightBefore=Stamp(copy);digest=cursor==null?material.Digest:Digest(path);}
                transcript=resultDigest;changed=true;
            }else transcript=a.Digest;
        }
        if(before!=Stamp(original) || rightBefore!=Stamp(copy))return (Merge.Pending,receipt);
        string title=original.Title;
        if(original.Title!=copy.Title){
            string? baseline=receipt.TitleHash;
            bool originalUnchanged=baseline!=null?baseline==TitleHash(original.Title):before==receipt.SourceStamp;
            bool copyUnchanged=baseline!=null?baseline==TitleHash(copy.Title):Stamp(original with {Title=copy.Title})==receipt.SourceStamp;
            if(baseline==null && !originalUnchanged && !copyUnchanged && receipt.Named){
                var originNames=NameHistory(left.Home,original.Id);var copyNames=NameHistory(right.Home,copy.Id);
                copyUnchanged=RenamedAfter(originNames,copyNames,copy.Title,original.Title);
                originalUnchanged=RenamedAfter(copyNames,originNames,original.Title,copy.Title);
            }
            if(originalUnchanged && receipt.Named){
                title=copy.Title;
                await left.Reader.NameConversation(original.Id,title,ct,original.Archived);
            }else if(copyUnchanged || !receipt.Named){
                await right.Reader.NameConversation(copy.Id,title,ct,copy.Archived);
            }else return (Merge.Conflict,receipt);
            changed=true;
        }
        return (changed?Merge.Updated:Merge.Unchanged,receipt with {SourceStamp=before,
            Relative=Path.GetRelativePath(right.Home,rightPath),Digest=digest,Transcript=transcript,Named=true,TitleHash=TitleHash(title)});
    }
}
