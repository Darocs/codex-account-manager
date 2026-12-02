using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using AccountManager.Core;

namespace AccountManager.Windows;

public sealed record LocalChat(string Id,string Title);
public sealed record ChatPage(List<LocalChat> Chats,string? Next);

public sealed partial class CodexChatReader : IDisposable
{
    private readonly Process server;
    private int sequence;
    private static readonly UTF8Encoding Utf8=new(false);

    public CodexChatReader(Guid? account):this(WindowsDesktop.AccountHome(account),account.HasValue) { }

    internal CodexChatReader(string home,bool isolated,bool indexHistory=false)
    {
        var package=WindowsDesktop.Find()??throw new InvalidOperationException("MISSING_CODEX");
        if(!Directory.Exists(home))throw new InvalidOperationException("CHAT_HOME");
        var start=new ProcessStartInfo(Path.Combine(Path.GetDirectoryName(package.Exe)!,"resources","codex.exe")){
            UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=home,
            RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,
            StandardInputEncoding=Utf8,StandardOutputEncoding=Utf8 };
        start.ArgumentList.Add("app-server");
        if(indexHistory){
            foreach(string option in new[]{"features.background_paginated_rollout_migration=true","features.plugins=false","features.remote_plugin=false"}){
                start.ArgumentList.Add("-c");start.ArgumentList.Add(option);
            }
            start.Environment["GIT_ALLOW_PROTOCOL"]="file";
        }
        start.Environment["CODEX_HOME"]=home;
        if(isolated)
            foreach(var key in new[]{"OPENAI_API_KEY","CODEX_API_KEY","CODEX_ACCESS_TOKEN","CHATGPT_ACCESS_TOKEN"})start.Environment.Remove(key);
        server=Process.Start(start)??throw new IOException();
        server.BeginErrorReadLine();
    }

    public async Task Initialize(CancellationToken token)
    {
        await Request("initialize",new {clientInfo=new {name="cam_history",title="Codex Account Manager",version="0.1"},capabilities=new {experimentalApi=true}},token);
        await server.StandardInput.WriteLineAsync("{\"method\":\"initialized\"}".AsMemory(),token);
    }

    private async Task<JsonElement> Request(string method,object parameters,CancellationToken ct)
    {
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(30));
        int id=++sequence;
        try
        {
            await server.StandardInput.WriteLineAsync(JsonSerializer.Serialize(new {id,method,@params=parameters}).AsMemory(),deadline.Token);
            while(await server.StandardOutput.ReadLineAsync(deadline.Token) is string line)
            {
                using var json=JsonDocument.Parse(line);
                var message=json.RootElement;
                if(!message.TryGetProperty("id",out var response) || response.ValueKind!=JsonValueKind.Number || response.GetInt32()!=id)continue;
                if(message.TryGetProperty("result",out var result))return result.Clone();
                throw new InvalidOperationException("CHAT_READ");
            }
            throw new IOException("CHAT_READ");
        }
        catch(OperationCanceledException) when (!ct.IsCancellationRequested){throw new IOException("CHAT_READ");}
    }

    public async Task<ChatPage> List(string? cursor,CancellationToken ct)
    {
        var result=await Request("thread/list",new {limit=30,currentAccountOnly=true,cursor},ct);
        List<LocalChat> chats=[];
        foreach(var item in result.GetProperty("data").EnumerateArray())
        {
            string? title=StringValue(item,"name");
            if(string.IsNullOrWhiteSpace(title))title=StringValue(item,"preview");
            string id=item.GetProperty("id").GetString()!;
            string label=string.IsNullOrWhiteSpace(title)?id:title.Trim().ReplaceLineEndings(" ");
            chats.Add(new(id,label[..Math.Min(label.Length,120)]));
        }
        return new(chats,StringValue(result,"nextCursor"));
    }

    public async Task<string> Read(LocalChat chat,CancellationToken token)
    {
        var text=new StringBuilder();
        string? cursor=null;
        var seen=new HashSet<string>();
        do
        {
            var result=await Request("thread/turns/list",new {threadId=chat.Id,limit=4,sortDirection="asc",itemsView="full",cursor},token);
            foreach(var turn in result.GetProperty("data").EnumerateArray())
            foreach(var item in turn.GetProperty("items").EnumerateArray())
            {
                switch(StringValue(item,"type"))
                {
                    case "userMessage":
                        var parts=item.GetProperty("content").EnumerateArray().Where(p=>StringValue(p,"type")=="text").Select(p=>StringValue(p,"text"));
                        Append("User",string.Join("\n",parts));break;
                    case "agentMessage" when StringValue(item,"phase")!="commentary":
                        Append("Assistant",StringValue(item,"text"));break;
                }
            }
            cursor=StringValue(result,"nextCursor");
            if(cursor!=null && !seen.Add(cursor))throw new IOException("CHAT_READ");
        }while(cursor!=null);
        if(text.Length==0)throw new InvalidOperationException("CHAT_EMPTY");
        return text.ToString();
        void Append(string speaker,string? value)
        {
            if(string.IsNullOrWhiteSpace(value))return;
            if((long)text.Length+speaker.Length+value.Length+5>SharedHistory.MaxText)throw new InvalidOperationException("CHAT_SIZE");
            if(text.Length>0)text.Append("\n\n");
            text.Append(speaker).Append(":\n").Append(value);
        }
    }

    private static string? StringValue(JsonElement value,string name)=>
        value.TryGetProperty(name,out var field) && field.ValueKind==JsonValueKind.String?field.GetString():null;

    public void Dispose()
    {
        try{server.StandardInput.Close();if(!server.HasExited && !server.WaitForExit(500)){server.Kill(true);server.WaitForExit(3000);}}
        catch(InvalidOperationException){ }
        finally{server.Dispose();}
    }
}
