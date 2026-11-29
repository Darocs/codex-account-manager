namespace AccountManager.Core;

public static class SharedProject
{
    public static void Write(string root, string level)
    {
        if(level is not ("low" or "medium" or "high"))throw new InvalidDataException();
        root=Path.GetFullPath(root);
        var git=Path.Combine(root,".git");
        if(!File.Exists(git) && !Directory.Exists(git))throw new InvalidOperationException("REPOSITORY_REQUIRED");
        if(string.Equals(Path.TrimEndingDirectorySeparator(root),Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("REPOSITORY_REQUIRED");
        string dir=Path.Combine(root,".codex");
        for(DirectoryInfo? node=new(root);node!=null;node=node.Parent)
            if(node.Attributes.HasFlag(FileAttributes.ReparsePoint))throw new IOException("LINKED_DIRECTORY");
        if(Directory.CreateDirectory(dir).Attributes.HasFlag(FileAttributes.ReparsePoint))throw new IOException("LINKED_DIRECTORY");
        string temporary=Path.Combine(dir,Guid.NewGuid().ToString("N")+".tmp");
        using(var file=new FileStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.None))
        using(var writer=new StreamWriter(file))writer.WriteLine($"model_reasoning_effort = \"{level}\"");
        try { File.Move(temporary,Path.Combine(dir,"config.toml")); }
        finally { File.Delete(temporary); }
    }
}
