using System.IO;
using Microsoft.Data.Sqlite;
using static AccountManager.Windows.ConversationCopies;

namespace AccountManager.Windows;

// Desktop can serve a migrated thread from SQLite even when its rollout has grown.
// The installed app-server generates the incremental rows from new messages in a temporary home.
internal static class PaginatedHistory
{
    private const string Database="thread_history_1.sqlite";
    internal sealed record Cursor(long Bytes,long Ordinal);

    internal static Cursor? Position(string home,Guid id)
    {
        string path=Path.Combine(home,Database);
        if(Directory.EnumerateFiles(home,"thread_history_*.sqlite").Any(p=>!string.Equals(p,path,StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("HISTORY_SCHEMA");
        if(!File.Exists(path))return null;
        using var db=SidebarSettings.OpenDatabase(path,SqliteOpenMode.ReadOnly);
        return Position(db,null,id);
    }

    private static Cursor? Position(SqliteConnection db,SqliteTransaction? tx,Guid id)
    {
        using var cmd=db.CreateCommand();cmd.Transaction=tx;
        cmd.CommandText="SELECT next_rollout_byte_offset,next_rollout_ordinal FROM thread_history_projection_state WHERE thread_id=$id";
        cmd.Parameters.AddWithValue("$id",id.ToString());using var row=cmd.ExecuteReader();
        return row.Read()?new(row.GetInt64(0),row.GetInt64(1)):null;
    }

    internal static async Task RemoveTemp(string folder,string prefix)
    {
        var dir=new DirectoryInfo(folder);
        if(!string.Equals(dir.Parent?.FullName,Path.TrimEndingDirectorySeparator(Path.GetTempPath()),StringComparison.OrdinalIgnoreCase) ||
            !dir.Name.StartsWith(prefix,StringComparison.Ordinal) || dir.Attributes.HasFlag(FileAttributes.ReparsePoint))throw new IOException("HISTORY_PATH");
        for(int i=0;;i++){
            try{
                var options=new EnumerationOptions{RecurseSubdirectories=true,AttributesToSkip=FileAttributes.ReparsePoint,IgnoreInaccessible=false};
                foreach(var file in dir.EnumerateFiles("*",options))
                    if(file.Attributes.HasFlag(FileAttributes.ReadOnly))file.Attributes &= ~FileAttributes.ReadOnly;
                dir.Delete(true);return;
            }catch(Exception ex) when(i<100 && ex is IOException or UnauthorizedAccessException){await Task.Delay(250);}
        }
    }

    private sealed record Journal(Cursor Cursor,string Prefix,string Before,string After);

    private static bool CommitDelta(string home,string path,Guid id,Cursor position,Material material,string expected,
        string staged,string folder,Cursor next,int turns,Func<bool> running)
    {
        string candidate=material.Temp+".paged",journal=path+".cam-append.json",tempJournal=candidate+".json";
        try{
            using var delta=File.OpenRead(staged);
            int nextByte;
            do{nextByte=delta.ReadByte();}while(nextByte>=0 && nextByte!=10);
            if(nextByte<0 || delta.Position>=next.Bytes)return false;
            long bytesShift=position.Bytes-delta.Position,ordinalShift=position.Ordinal-1;
            using(var output=File.Create(candidate)){
                using var original=File.OpenRead(path);
                if(original.Length<position.Bytes)return false;
                byte[] buffer=new byte[81920];long remaining=position.Bytes;
                while(remaining>0){
                    int n=original.Read(buffer,0,(int)Math.Min(remaining,buffer.Length));
                    if(n==0)throw new EndOfStreamException();
                    output.Write(buffer,0,n);remaining-=n;
                }
            }
            string prefix=Digest(candidate);
            if(prefix!=expected){
                if(!File.Exists(journal) || File.GetAttributes(journal).HasFlag(FileAttributes.ReparsePoint))return false;
                var old=System.Text.Json.JsonSerializer.Deserialize<Journal>(File.ReadAllBytes(journal));
                if(old?.Cursor!=position || old.Prefix!=prefix || (expected!=old.After && expected!=old.Before))return false;
            }
            using(var output=new FileStream(candidate,FileMode.Append,FileAccess.Write,FileShare.None)){delta.CopyTo(output);output.Flush(true);}
            var full=new Material(candidate,Digest(candidate),material.Transcript);
            using var db=SidebarSettings.OpenDatabase(Path.Combine(home,Database),SqliteOpenMode.ReadWrite);
            using(var attach=db.CreateCommand()){
                attach.CommandText="ATTACH DATABASE $path AS candidate";attach.Parameters.AddWithValue("$path",Path.Combine(folder,Database));attach.ExecuteNonQuery();
            }
            using var tx=db.BeginTransaction(deferred:false);
            if(running() || Position(db,tx,id)!=position || Digest(path)!=expected)return false;
            int Execute(string sql){
                using var cmd=db.CreateCommand();cmd.Transaction=tx;cmd.CommandText=sql;
                cmd.Parameters.AddWithValue("$id",id.ToString());cmd.Parameters.AddWithValue("$b",bytesShift);
                cmd.Parameters.AddWithValue("$o",ordinalShift);cmd.Parameters.AddWithValue("$bytes",next.Bytes+bytesShift);
                cmd.Parameters.AddWithValue("$ordinal",next.Ordinal+ordinalShift);return cmd.ExecuteNonQuery();
            }
            foreach(var (table,columns) in new[]{
                ("thread_turns","thread_id,turn_id,rollout_ordinal,status,error_json,started_at,completed_at,duration_ms,first_user_item_id,final_agent_item_id,rollout_byte_offset,rollout_end_ordinal,rollout_end_byte_offset,root_turn_id"),
                ("thread_items","thread_id,turn_id,item_id,rollout_ordinal,created_at_ms,item_json,item_type,updated_at_ordinal,started_at_ms,completed_at_ms")
            }){
                using var shape=db.CreateCommand();shape.Transaction=tx;
                shape.CommandText=$"SELECT (SELECT group_concat(name) FROM pragma_table_info('{table}','main')) = $columns AND (SELECT group_concat(name) FROM pragma_table_info('{table}','candidate')) = $columns";
                shape.Parameters.AddWithValue("$columns",columns);
                if(Convert.ToInt32(shape.ExecuteScalar())!=1)return false;
            }
            Execute("UPDATE candidate.thread_turns SET rollout_ordinal=rollout_ordinal+$o,rollout_end_ordinal=rollout_end_ordinal+$o,rollout_byte_offset=rollout_byte_offset+$b,rollout_end_byte_offset=rollout_end_byte_offset+$b WHERE thread_id=$id");
            Execute("UPDATE candidate.thread_items SET rollout_ordinal=rollout_ordinal+$o,updated_at_ordinal=updated_at_ordinal+$o WHERE thread_id=$id");
            if(Execute("INSERT INTO main.thread_turns SELECT * FROM candidate.thread_turns WHERE thread_id=$id")!=turns)return false;
            Execute("INSERT INTO main.thread_items SELECT * FROM candidate.thread_items WHERE thread_id=$id");
            if(Execute("UPDATE main.thread_history_projection_state SET next_rollout_byte_offset=$bytes,next_rollout_ordinal=$ordinal WHERE thread_id=$id")!=1)return false;
            if(running())return false;
            using(var output=File.Create(tempJournal)){System.Text.Json.JsonSerializer.Serialize(output,new Journal(position,prefix,expected,full.Digest));output.Flush(true);}
            File.Move(tempJournal,journal,true);
            if(!Install(full,path,expected))return false;
            tx.Commit();File.Delete(journal);return true;
        }finally{File.Delete(candidate);File.Delete(tempJournal);}
    }

    internal static async Task<bool> Append(string home,string path,Guid id,Cursor position,Material material,string expected,
        int newTurns,Func<bool> running,CancellationToken ct)
    {
        if(running())return false;
        string folder=Directory.CreateTempSubdirectory("cam-projection-").FullName;
        try{
            string staged=CopyPath(folder,Path.GetRelativePath(home,path),id);
            Directory.CreateDirectory(Path.GetDirectoryName(staged)!);File.Copy(material.Temp,staged);
            Cursor? next=null;
            using(var builder=new CodexChatReader(folder,true,true)){
                await builder.Initialize(ct);
                for(int attempt=0;attempt<24;attempt++){
                    await builder.Conversations(ct);next=Position(folder,id);
                    if(next?.Bytes==new FileInfo(staged).Length)break;
                    await Task.Delay(150,ct);
                }
                if(next==null || next.Bytes!=new FileInfo(staged).Length || await builder.VisibleDigest(id,ct)!=material.Transcript)return false;
            }
            return CommitDelta(home,path,id,position,material,expected,staged,folder,next,newTurns,running);
        }finally{
            // The folder is private to this operation and contains a single temporary native conversation.
            await RemoveTemp(folder,"cam-projection-");
        }
    }
}
