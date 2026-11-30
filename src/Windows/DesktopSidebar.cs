using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using static AccountManager.Windows.ConversationCopies;

namespace AccountManager.Windows;

internal sealed record NativeProject(string Id,string Name,string[] Roots);
public sealed partial class CodexChatReader
{
    private static NativeProject ParseProject(JsonElement row)=>new(row.GetProperty("id").GetString()!,
        row.GetProperty("name").GetString()!,row.GetProperty("roots").EnumerateArray().Select(r=>r.GetProperty("path").GetString()!).ToArray());
    internal async Task<List<NativeProject>> Projects(CancellationToken ct)
    {
        var projects=new List<NativeProject>();var pages=new HashSet<string>();string? cursor=null;
        do{
            var response=await Request("project/list",new {limit=100,cursor},ct);
            projects.AddRange(response.GetProperty("data").EnumerateArray().Select(ParseProject));
            cursor=StringValue(response,"nextCursor");
            if(cursor!=null && !pages.Add(cursor))throw new InvalidDataException("HISTORY_PAGE");
        }while(cursor!=null);
        return projects;
    }
    internal async Task<NativeProject> CreateProject(string key,NativeProject source,CancellationToken ct)
    {
        var response=await Request("project/create",new {idempotencyKey=key,name=source.Name,roots=source.Roots.Select(path=>new {path})},ct);
        return ParseProject(response.GetProperty("project"));
    }
    internal async Task AssignProject(Guid threadId,string projectId,CancellationToken ct)
    {
        var result=await Request("thread/metadata/update",new {threadId=threadId.ToString(),projectId},ct);
        if(StringValue(result.GetProperty("thread"),"projectId")!=projectId)throw new InvalidOperationException("HISTORY_PROJECT");
    }
}

internal static class DesktopSidebar
{
    private static string Normalize(string path)
    {
        if(path.StartsWith(@"\\?\",StringComparison.Ordinal))path=path[4..];
        return Path.TrimEndingDirectorySeparator(path);
    }
    private static bool SameProject(NativeProject a,NativeProject b)=>a.Name==b.Name &&
        a.Roots.Select(Normalize).ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(b.Roots.Select(Normalize));

    // Older Desktop versions recorded explicit membership here, before project IDs became part of thread metadata.
    private static JsonNode? Legacy(string home)
    {
        string path=Path.Combine(home,".codex-global-state.json");
        if(!File.Exists(path) || File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))return null;
        return JsonNode.Parse(File.ReadAllBytes(path));
    }
    private static NativeProject? Assigned(Conversation chat,List<NativeProject> projects,JsonNode? old,string home)
    {
        if(chat.ProjectId!=null)return projects.Find(p=>p.Id==chat.ProjectId);
        string id=chat.Id.ToString();
        if(old?["projectless-thread-ids"] is JsonArray ungrouped && ungrouped.Any(n=>n?.GetValue<string>()==id))return null;
        if(old?["thread-project-assignments"]?[id] is {} membership && membership["projectKind"]?.GetValue<string>()=="local" &&
            membership["projectId"]?.GetValue<string>() is {} prior){
            string? server=old["app-server-project-id-by-legacy-project-id-by-host"]?["local:"+home]?[prior]?.GetValue<string>();
            var match=projects.Find(p=>p.Id==(server??prior));
            if(match!=null)return match;
            string? name=old["local-projects"]?[prior]?["name"]?.GetValue<string>();
            if(name!=null && projects.Count(p=>p.Name==name)==1)return projects.Find(p=>p.Name==name);
        }
        var cwd=Normalize(chat.Cwd);
        return projects.SelectMany(p=>p.Roots.Select(root=>(project:p,path:Normalize(root))))
            .Where(m=>cwd.Equals(m.path,StringComparison.OrdinalIgnoreCase) || cwd.StartsWith(Path.TrimEndingDirectorySeparator(m.path)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(m=>m.path.Length).Select(m=>m.project).FirstOrDefault();
    }

    internal static async Task<bool> Sync(string from,string home,string receiverHome,Func<bool> receiverRunning,CodexChatReader source,CodexChatReader receiver,Dictionary<Guid,Conversation> originals,
        IEnumerable<Receipt> copies,CancellationToken ct)
    {
        var incoming=await source.Projects(ct);
        if(incoming.Count==0)return true;
        var existing=await receiver.Projects(ct);
        var matched=new Dictionary<string,string>();
        foreach(var project in incoming){
            NativeProject? other=existing.Find(p=>SameProject(p,project));
            if(other==null){
                other=await receiver.CreateProject($"cam/{from}/{project.Id}",project,ct);
                existing.Add(other);
            }
            matched[project.Id]=other.Id;
        }
        var old=(JsonNode?)SidebarSettings.Read(home)??Legacy(home);
        var recipientView=SidebarSettings.Read(receiverHome);
        var viewAssignments=new Dictionary<Guid,string?>();
        var chats=(await receiver.Conversations(ct)).ToDictionary(c=>c.Id);
        var expected=new Dictionary<Guid,string>();
        foreach(var copy in copies){
            if(!originals.TryGetValue(copy.Source,out var chat) || !chats.TryGetValue(copy.Copy,out var recipient))continue;
            string thread=recipient.Id.ToString();
            var group=Assigned(chat,incoming,old,home);
            string? displayGroup=group==null?recipient.ProjectId:matched[group.Id];
            viewAssignments[recipient.Id]=displayGroup;
            if(displayGroup==null || recipient.ProjectId==displayGroup)continue;
            if(recipient.ProjectId!=null && (recipientView==null || recipientView["thread-project-assignments"]?[thread]!=null ||
                recipientView["projectless-thread-ids"] is JsonArray flat && flat.Any(v=>v?.GetValue<string>()==thread)))continue;
            string project=displayGroup;
            await receiver.AssignProject(recipient.Id,project,ct);expected[recipient.Id]=project;
        }
        if(expected.Count>0){
            var actual=(await receiver.Conversations(ct)).ToDictionary(c=>c.Id);
            if(expected.Any(p=>!actual.TryGetValue(p.Key,out var chat) || chat.ProjectId!=p.Value))throw new IOException("HISTORY_PROJECT");
        }
        var visibleGroups=existing.Where(p=>matched.ContainsValue(p.Id)).ToList();
        return SidebarSettings.Publish(receiverHome,visibleGroups,viewAssignments,receiverRunning);
    }
}
