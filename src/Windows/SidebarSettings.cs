using System.IO;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;

namespace AccountManager.Windows;

// The Desktop sidebar has its own catalog, separate from project/list.
internal static class SidebarSettings
{
    private static readonly string[] Keys=["local-projects","project-order","thread-project-assignments","thread-project-membership-host-ids","projectless-thread-ids","app-server-project-id-by-legacy-project-id-by-host"];
    private static readonly Lazy<bool> Provider=new(()=>{SQLitePCL.raw.SetProvider(new SQLitePCL.SQLite3Provider_winsqlite3());return true;});
    internal static SqliteConnection Open(string home,SqliteOpenMode mode)
        =>OpenDatabase(Path.Combine(home,".codex-global-state.sqlite"),mode);
    internal static SqliteConnection OpenDatabase(string path,SqliteOpenMode mode)
    {
        _=Provider.Value;
        foreach(string suffix in new[]{"","-wal","-shm","-journal"})
            if(File.Exists(path+suffix) && File.GetAttributes(path+suffix).HasFlag(FileAttributes.ReparsePoint))throw new IOException("HISTORY_PATH");
        var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=path,Mode=mode,Pooling=false,DefaultTimeout=3}.ToString());
        try{db.Open();return db;}catch{db.Dispose();throw;}
    }
    private static JsonObject Read(SqliteConnection db,SqliteTransaction tx)
    {
        var state=new JsonObject();
        using var cmd=db.CreateCommand();cmd.Transaction=tx;
        cmd.CommandText="SELECT value FROM settings WHERE scope='global' AND key=$key";
        var key=cmd.Parameters.Add("$key",SqliteType.Text);
        foreach(string name in Keys){key.Value=name;if(cmd.ExecuteScalar() is string json)state[name]=JsonNode.Parse(json);}
        return state;
    }
    internal static JsonObject? Read(string home)
    {
        if(!File.Exists(Path.Combine(home,".codex-global-state.sqlite")))return null;
        using var db=Open(home,SqliteOpenMode.ReadOnly);using var tx=db.BeginTransaction(deferred:true);
        var state=Read(db,tx);tx.Commit();return state;
    }
    private static void Merge(JsonObject state,string home,List<NativeProject> groups,Dictionary<Guid,string?> assignments)
    {
        JsonObject Map(string key)=>(state[key]??=new JsonObject()).AsObject();
        var local=Map("local-projects");var ordered=(state["project-order"]??=new JsonArray()).AsArray();
        var catalog=Map("app-server-project-id-by-legacy-project-id-by-host");
        var mapping=(catalog["local:"+home]??=new JsonObject()).AsObject();
        var localIds=new Dictionary<string,string>();
        foreach(var group in groups){
            string id=mapping.FirstOrDefault(p=>p.Value?.GetValue<string>()==group.Id).Key??group.Id;localIds[group.Id]=id;
            if(local[id]!=null)continue;
            long now=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            local[id]=new JsonObject{["id"]=id,["name"]=group.Name,["rootPaths"]=new JsonArray(group.Roots.Select(p=>(JsonNode?)JsonValue.Create(p)).ToArray()),["createdAt"]=now,["updatedAt"]=now};
            if(!ordered.Any(n=>n?.GetValue<string>()==id))ordered.Add(id);
            mapping[id]=group.Id;
        }
        var membership=Map("thread-project-assignments");var hosts=Map("thread-project-membership-host-ids");
        var ungrouped=(state["projectless-thread-ids"]??=new JsonArray()).AsArray();
        var outside=ungrouped.Select(n=>n?.GetValue<string>()).ToHashSet();
        foreach(var (thread,project) in assignments){
            string id=thread.ToString();if(membership.ContainsKey(id) || outside.Contains(id))continue;
            if(project==null){ungrouped.Add(id);outside.Add(id);}
            else if(localIds.TryGetValue(project,out string? group)){
                membership[id]=new JsonObject{["projectKind"]="local",["projectId"]=group};hosts[id]="local";
            }
        }
    }

    internal static bool Publish(string home,List<NativeProject> groups,Dictionary<Guid,string?> assignments,Func<bool> running)
    {
        if(groups.Count==0)return true;
        var before=Read(home);if(before==null)return true;
        var preview=(JsonObject)before.DeepClone();Merge(preview,home,groups,assignments);
        if(JsonNode.DeepEquals(before,preview))return true;
        if(running())return false; // Desktop can overwrite its cached settings on exit.
        using var db=Open(home,SqliteOpenMode.ReadWrite);using var tx=db.BeginTransaction(deferred:false);
        var live=Read(db,tx);var next=(JsonObject)live.DeepClone();Merge(next,home,groups,assignments);
        using var cmd=db.CreateCommand();cmd.Transaction=tx;
        cmd.CommandText="INSERT INTO settings(scope,key,value) VALUES('global',$key,$value) ON CONFLICT(scope,key) DO UPDATE SET value=excluded.value";
        var key=cmd.Parameters.Add("$key",SqliteType.Text);var value=cmd.Parameters.Add("$value",SqliteType.Text);
        foreach(string name in Keys){
            if(JsonNode.DeepEquals(live[name],next[name]))continue;
            key.Value=name;value.Value=next[name]!.ToJsonString();cmd.ExecuteNonQuery();
        }
        if(running()){tx.Rollback();return false;}
        if(!JsonNode.DeepEquals(Read(db,tx),next))throw new IOException("HISTORY_PROJECT");
        tx.Commit();return true;
    }
}
