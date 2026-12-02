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
            async Task<(List<Conversation> A,List<Conversation> B,HistorySyncResult R)> Sync(Func<string,bool>? running=null){
                using var readerA=new CodexChatReader(a,true);using var readerB=new CodexChatReader(b,true);
                await Task.WhenAll(readerA.Initialize(ct),readerB.Initialize(ct));
                var result=await NativeHistorySync.Sync(manager,a,b,readerA,readerB,ct,running);
                var left=await readerA.Conversations(ct);var right=await readerB.Conversations(ct);
                Console.WriteLine($"result {result.Written}/{result.Unchanged}/{result.Failed}, lists {left.Count}/{right.Count}");
                return (left,right,result);
            }
            using(var settings=SidebarSettings.Open(b,Microsoft.Data.Sqlite.SqliteOpenMode.ReadWriteCreate)){
                using var cmd=settings.CreateCommand();
                cmd.CommandText="CREATE TABLE settings(scope TEXT NOT NULL,key TEXT NOT NULL,value TEXT NOT NULL,PRIMARY KEY(scope,key)); INSERT INTO settings VALUES('global','local-projects','{}'),('user','local-projects','{}'),('global','untouched','42')";
                cmd.ExecuteNonQuery();
            }
            File.WriteAllText(Path.Combine(a,"AGENTS.md"),"Private A\r\n");
            File.WriteAllText(Path.Combine(b,"AGENTS.override.md"),"Private B\n");
            SharedInstructions.Document[] Rules()=>[SharedInstructions.Read(a),SharedInstructions.Read(b)];
            SharedInstructions.Save(Rules(),"Shared fixture");
            var rules=Rules();
            Check(rules.All(d=>d.Rules=="Shared fixture") && rules[0].Original.StartsWith("Private A\r\n") &&
                rules[1].Original.StartsWith("Private B\n"),"shared instructions persist alongside private rules in both effective files");
            File.AppendAllText(rules[1].Path,"Concurrent edit");
            try{SharedInstructions.Save(rules,"Different");throw new Exception("Stale settings overwritten");}catch(IOException){}
            Check(Rules().All(d=>d.Rules=="Shared fixture"),"stale rule editor preserves concurrent edits on both sides");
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
            var originalId=Guid.Parse(sourceId);
            using(var names=new CodexChatReader(b,true)){
                await names.Initialize(ct);await names.NameConversation(copy.Id,"Renamed on receiver",ct);
            }
            var renamed=await Sync();
            Check(renamed.A.Single(c=>c.Id==originalId).Title=="Renamed on receiver" && renamed.A.Count==3,"recipient rename reaches original ID");
            using(var names=new CodexChatReader(a,true)){
                await names.Initialize(ct);await names.NameConversation(originalId,"Renamed on sender",ct);
            }
            var renamedBack=await Sync();
            Check(renamedBack.B.Single(c=>c.Id==copy.Id).Title=="Renamed on sender","sender rename reaches existing receiver ID");
            byte[] originalBytes=File.ReadAllBytes(source);
            AddTurn(copy.Path!,"Receiver continuation");
            var waiting=await Sync(home=>home==a);
            Check(waiting.R.Pending==1 && File.ReadAllBytes(source).SequenceEqual(originalBytes) && waiting.A.Count==3,
                "open receiver defers an edit without a new ID or file change");
            var returned=await Sync();
            Check(returned.R is {Failed:0,Pending:0} && returned.A.Count==3 && returned.B.Count==3 &&
                File.ReadAllBytes(source).AsSpan().StartsWith(originalBytes) && File.ReadAllText(source).Contains("Receiver continuation"),
                "recipient continuation returns to original ID with original rollout intact");
            AddTurn(copy.Path!,"Recipient branch");AddTurn(source,"Original branch");var fork=await Sync();
            Check(fork.R.Failed==0 && File.ReadAllText(copy.Path!).Contains("Recipient branch") && fork.A.Count==4 && fork.B.Count==4,"divergent conversations survive on both sides");
            var final=await Sync();Check(final.R is {Written:0,Failed:0} && final.A.Count==4 && final.B.Count==4,"repeated branch sync is stable");
            var indexed=Directory.CreateDirectory(Path.Combine(root,"indexed")).FullName;
            var legacy=Directory.CreateDirectory(Path.Combine(root,"legacy")).FullName;
            var liveSource=Make(legacy,"Indexed fixture");
            var pairFolder=Path.Combine(root,"indexed-manager");
            async Task<(HistorySyncResult Result,Conversation Copy)> IndexedSync(){
                using var sender=new CodexChatReader(legacy,true);using var receiver=new CodexChatReader(indexed,true,true);
                await Task.WhenAll(sender.Initialize(ct),receiver.Initialize(ct));
                var result=await NativeHistorySync.Sync(pairFolder,legacy,indexed,sender,receiver,ct);
                return (result,(await receiver.Conversations(ct)).Single());
            }
            var seeded=await IndexedSync();
            // The desktop migrates rollouts at startup. Wait for a real turn index on the receiver.
            for(int i=0;i<30 && PaginatedHistory.Position(indexed,seeded.Copy.Id)==null;i++){await IndexedSync();await Task.Delay(150);}
            Check(PaginatedHistory.Position(indexed,seeded.Copy.Id)!=null,"installed Desktop built a paginated conversation index");
            AddTurn(liveSource,"Indexed continuation");
            var indexedEdit=await IndexedSync();
            Check(indexedEdit.Result is {Written:1,Pending:0,Failed:0} && indexedEdit.Copy.Id==seeded.Copy.Id,"paged receiver indexes the appended turn under its existing ID");
            var indexedRepeat=await IndexedSync();
            Check(indexedRepeat.Result is {Written:0,Pending:0,Failed:0},"paged receiver retry is idempotent");
        }finally{
            await PaginatedHistory.RemoveTemp(root,"cam-native-");
        }
    }
}
