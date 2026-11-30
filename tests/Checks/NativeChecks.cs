using System.Text.Json;
using AccountManager.Windows;

internal static class NativeChecks
{
    private static void Check(bool ok,string reason){if(!ok)throw new Exception(reason);Console.WriteLine("PASS "+reason);}
    public static async Task Run()
    {
        string root=Path.Combine(Path.GetTempPath(),"cam-native-"+Guid.NewGuid().ToString("N"));
        var a=Directory.CreateDirectory(Path.Combine(root,"a")).FullName;
        var b=Directory.CreateDirectory(Path.Combine(root,"b")).FullName;
        var manager=Path.Combine(root,"cam");
        using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(3));var ct=timeout.Token;
        string Make(string home,string text,bool archive=false){
            var id=Guid.NewGuid();long when=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var c=new Conversation(id,text,root,when,when,archive,null,null);
            var path=ConversationCopies.CopyPath(home,ConversationCopies.Relative(c,id),id);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            Log(path,"session_meta",new {id,timestamp=DateTime.UtcNow,cwd=root,source="cli",originator="codex_cli_rs",model_provider="openai",cli_version="0.1"});
            AddTurn(path,text);
            return path;
        }
        static void Log(string path,string type,object payload)=>
            File.AppendAllText(path,JsonSerializer.Serialize(new {timestamp=DateTime.UtcNow,type,payload})+"\n");
        static void AddTurn(string path,string text){
            var turn=Guid.NewGuid();
            Log(path,"event_msg",new {type="task_started",turn_id=turn,started_at=DateTimeOffset.UtcNow.ToUnixTimeSeconds()});
            Log(path,"response_item",new {type="message",role="user",content=new[]{new {type="input_text",text}}});
            Log(path,"event_msg",new {type="user_message",message=text,images=Array.Empty<string>(),local_images=Array.Empty<string>(),text_elements=Array.Empty<string>()});
            Log(path,"event_msg",new {type="agent_message",message="Ответ 🚀",phase="final_answer"});
            Log(path,"event_msg",new {type="task_complete",turn_id=turn});
        }
        try{
            var source=Make(a,"Fixture Alpha");Make(b,"Fixture Beta");Make(a,"Fixture Archive",true);
            string sourceId=Path.GetFileNameWithoutExtension(source).Substring("rollout-yyyy-MM-ddTHH-mm-ss-".Length);
            using(var setup=new CodexChatReader(a,true)){
                await setup.Initialize(ct);await setup.Conversations(ct);
                var project=await setup.CreateProject("fixture-alpha",new("source","Fixture project",[root]),ct);
                await setup.AssignProject(Guid.Parse(sourceId),project.Id,ct);
                await setup.CreateProject("fixture-empty",new("empty","Empty project",[]),ct);
            }
            async Task<(List<Conversation> A,List<Conversation> B,HistorySyncResult R)> Sync(){
                using var readerA=new CodexChatReader(a,true);using var readerB=new CodexChatReader(b,true);
                await Task.WhenAll(readerA.Initialize(ct),readerB.Initialize(ct));
                var result=await NativeHistorySync.Sync(manager,a,b,readerA,readerB,ct);
                var left=await readerA.Conversations(ct);var right=await readerB.Conversations(ct);
                Console.WriteLine($"result {result.Written}/{result.Unchanged}/{result.Failed}, lists {left.Count}/{right.Count}");
                return (left,right,result);
            }
            using(var settings=SidebarSettings.Open(b,Microsoft.Data.Sqlite.SqliteOpenMode.ReadWriteCreate)){
                using var cmd=settings.CreateCommand();
                cmd.CommandText="CREATE TABLE settings(scope TEXT NOT NULL,key TEXT NOT NULL,value TEXT NOT NULL,PRIMARY KEY(scope,key)); INSERT INTO settings VALUES('global','local-projects','{}'),('user','local-projects','{}'),('global','untouched','42')";
                cmd.ExecuteNonQuery();
            }
            Check(!SidebarSettings.Publish(b,[new NativeProject("fixture","Preview",[root])],new(),()=>true) &&
                SidebarSettings.Read(b)!["local-projects"]!.AsObject().Count==0,"running Desktop keeps its cached project list until a closed-window sync");
            var initial=await Sync();
            Check(initial.R.Failed==0 && initial.R.Written==3 && initial.A.Count==3 && initial.B.Count==3 && initial.B.Count(c=>c.Archived)==1,"native active and archived chats travel in both directions");
            var copy=initial.B.Single(c=>c.Title=="Fixture Alpha");
            var sidebar=SidebarSettings.Read(b)!;
            Check(sidebar["local-projects"]!.AsObject().Count==2 && sidebar["thread-project-assignments"]![copy.Id.ToString()]?["projectId"]?.GetValue<string>()==copy.ProjectId,
                "Desktop settings expose all project groups and copied chat membership");
            using(var settings=SidebarSettings.Open(b,Microsoft.Data.Sqlite.SqliteOpenMode.ReadOnly)){
                using var cmd=settings.CreateCommand();cmd.CommandText="SELECT COUNT(*) FROM settings WHERE (scope='user' AND key='local-projects' AND value='{}') OR (key='untouched' AND value='42')";
                Check(Convert.ToInt32(cmd.ExecuteScalar())==2,"unrelated settings and account scope preserved");
            }
            using(var cold=new CodexChatReader(b,true)){
                await cold.Initialize(ct);
                var projects=await cold.Projects(ct);
                Check(projects.Count==2 && projects.Single(p=>p.Name=="Fixture project").Id==copy.ProjectId &&
                    projects.Any(p=>p.Name=="Empty project"),"official Desktop project groups include empty projects and native chat assignments");
                var text=await cold.Read(new LocalChat(copy.Id.ToString(),copy.Title),ct);
                Check(text.Contains("Fixture Alpha") && text.Contains("Ответ 🚀"),"native transcript survives cold restart");
            }
            var repeat=await Sync();
            Check(repeat.R is {Written:0,Failed:0} && repeat.B.Count==3,"repeat sync creates no duplicates");
            File.WriteAllText(copy.Path!," "+File.ReadAllText(copy.Path!)); // Desktop can reserialize an otherwise unchanged rollout.
            AddTurn(source,"Source continuation");var changed=await Sync();
            Check(changed.R.Failed==0 && changed.B.Count==3 && File.ReadAllText(copy.Path!).Contains("Source continuation"),"source edits refresh the existing native copy");
            AddTurn(copy.Path!,"Recipient branch");AddTurn(source,"Original branch");var fork=await Sync();
            Check(fork.R.Failed==0 && File.ReadAllText(copy.Path!).Contains("Recipient branch") && fork.A.Count==4 && fork.B.Count==4,"divergent conversations survive on both sides");
            var final=await Sync();Check(final.R is {Written:0,Failed:0} && final.A.Count==4 && final.B.Count==4,"repeated branch sync is stable");
        }finally{
            for(int i=0;;i++)try{Directory.Delete(root,true);break;}catch(IOException) when(i<15){await Task.Delay(200);}
        }
    }
}
