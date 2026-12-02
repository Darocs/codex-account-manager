using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json;

namespace AccountManager.Windows;

internal sealed record Conversation(Guid Id,string Title,string Cwd,long Created,long Updated,bool Archived,string? Path,string? Originator,string? ProjectId=null);
internal sealed record ChatLine(string Role,string Text);
internal sealed record ChatTurn(string Id,long? Started,long? Ended,List<ChatLine> Lines,bool Complete);

public sealed partial class CodexChatReader
{
    internal async Task<List<Conversation>> Conversations(CancellationToken ct)
    {
        var conversations=new Dictionary<Guid,Conversation>();
        foreach(bool archived in new[]{false,true}){
            string? cursor=null;
            var pages=new HashSet<string>();
            do{
                var result=await Request("thread/list",new {limit=100,currentAccountOnly=true,archived,cursor},ct);
                foreach(var row in result.GetProperty("data").EnumerateArray()){
                    var id=Guid.Parse(row.GetProperty("id").GetString()!);
                    var name=StringValue(row,"name");
                    if(string.IsNullOrWhiteSpace(name))name=StringValue(row,"preview");
                    if(string.IsNullOrWhiteSpace(name))name=id.ToString();
                    name=name.ReplaceLineEndings(" ").Trim();
                    conversations[id]=new(id,name.Length>200?name[..200]:name,StringValue(row,"cwd")??"",row.GetProperty("createdAt").GetInt64(),
                        row.GetProperty("updatedAt").GetInt64(),archived,StringValue(row,"path"),StringValue(row,"originator"),StringValue(row,"projectId"));
                }
                cursor=StringValue(result,"nextCursor");
                if(cursor!=null && !pages.Add(cursor))throw new InvalidDataException("HISTORY_PAGE");
            }while(cursor!=null);
        }
        return conversations.Values.ToList();
    }

    internal async IAsyncEnumerable<ChatTurn> Transcript(Guid id,[EnumeratorCancellation]CancellationToken ct)
    {
        string? cursor=null;
        var pages=new HashSet<string>();
        do{
            var result=await Request("thread/turns/list",new {threadId=id.ToString(),itemsView="full",sortDirection="asc",limit=3,cursor},ct);
            foreach(var row in result.GetProperty("data").EnumerateArray()){
                List<ChatLine> lines=[];
                foreach(var item in row.GetProperty("items").EnumerateArray()){
                    switch(StringValue(item,"type")){
                        case "userMessage":
                            var parts=item.GetProperty("content").EnumerateArray().Select(p=>StringValue(p,"type")=="text"?StringValue(p,"text"):"[Attachment]");
                            var user=string.Join("\n",parts);
                            if(!string.IsNullOrWhiteSpace(user))lines.Add(new("user",user));
                            break;
                        case "agentMessage":
                            if(StringValue(item,"text") is {Length:>0} reply)lines.Add(new("assistant",reply));
                            break;
                    }
                }
                if(lines.Count!=0)yield return new(row.GetProperty("id").GetString()!,Time(row,"startedAt"),Time(row,"completedAt"),lines,StringValue(row,"status") is "completed" or "interrupted" or "failed");
            }
            cursor=StringValue(result,"nextCursor");
            if(cursor!=null && !pages.Add(cursor))throw new InvalidDataException("HISTORY_PAGE");
        }while(cursor!=null);
    }
    internal async Task<string> VisibleDigest(Guid id,CancellationToken ct)
    {
        using var hash=System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
        await foreach(var turn in Transcript(id,ct))foreach(var line in turn.Lines)
            hash.AppendData(JsonSerializer.SerializeToUtf8Bytes(line));
        return Convert.ToHexString(hash.GetHashAndReset());
    }
    internal Task ArchiveConversation(Guid id,CancellationToken ct)=>Request("thread/archive",new {threadId=id.ToString()},ct);
    private static long? Time(JsonElement row,string key)=>
        row.TryGetProperty(key,out var v) && v.ValueKind==JsonValueKind.Number && v.TryGetInt64(out var n)?n:null;
    internal async Task NameConversation(Guid id,string name,CancellationToken token,bool archived=false)
    {
        var reference=new {threadId=id.ToString()};
        if(archived)await Request("thread/unarchive",reference,token);
        try{await Request("thread/name/set",new {threadId=id.ToString(),name},token);}
        finally{if(archived)await ArchiveConversation(id,CancellationToken.None);}
    }
}
