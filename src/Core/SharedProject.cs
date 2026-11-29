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
        string dir=Directory.CreateDirectory(Path.Combine(root,".codex")).FullName;
        for(DirectoryInfo? node=new(dir);node!=null;node=node.Parent)
            if(node.Attributes.HasFlag(FileAttributes.ReparsePoint))throw new IOException("LINKED_DIRECTORY");
        // CreateNew refuses existing configuration, including a file containing secrets.
        using var file=new FileStream(Path.Combine(dir,"config.toml"),FileMode.CreateNew,FileAccess.Write,FileShare.None);
        using var writer=new StreamWriter(file);
        writer.WriteLine($"model_reasoning_effort = \"{level}\"");
    }
}
