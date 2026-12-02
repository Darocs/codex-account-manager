using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace AccountManager.Windows;

public sealed partial class WindowsDesktop
{
    private static string AccountRoot(Guid id) => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "CodexAccountManager","Accounts",id.ToString("N"));

    public static string AccountHome(Guid? id)
    {
        EnsurePrivateHome();
        if (id == null) {
            string? configured=Environment.GetEnvironmentVariable("CODEX_HOME");
            return string.IsNullOrWhiteSpace(configured)?Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".codex"):configured;
        }
        string root=AccountRoot(id.Value);
        CheckDirectories(root);
        string path=Path.Combine(root,"codex");
        CheckDirectories(path);
        return path;
    }

    private static void CheckDirectories(string path)
    {
        for (DirectoryInfo? directory = new(path); directory != null; directory=directory.Parent)
            if (directory.Exists && directory.Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new InvalidOperationException("SHARED_HOME");
    }

    public async Task OpenAccountAsync(Guid? id,CancellationToken token=default)
    {
        var package=GetLaunchPackage();
        int pid=await AccountWindowAsync(package,id,null,token);
        using var process=Process.GetProcessById(pid);
        var window=process.MainWindowHandle;
        if (IsIconic(window)) ShowWindowAsync(window,9);
        SetForegroundWindow(window);
        if(await ForegroundReached(pid,token))return;
        pid=await AccountWindowAsync(package,id,null,token,activateExisting:true);
        if(!await ForegroundReached(pid,token,48))throw new InvalidOperationException("PROFILE_IN_BACKGROUND");
    }

    private static async Task<bool> ForegroundReached(int pid,CancellationToken token,int attempts=12)
    {
        for(int attempt=0;attempt<attempts;attempt++){
            GetWindowThreadProcessId(GetForegroundWindow(),out int active);
            if(active==pid)return true;
            await Task.Delay(125,token);
        }
        return false;
    }

    private async Task<int> AccountWindowAsync(DesktopPackage package,Guid? id,string? marker,CancellationToken token,bool activateExisting=false)
    {
        var data=id is Guid guid ? Path.Combine(AccountRoot(guid),"desktop") : null;
        int? existing=await Task.Run(()=>FindWindow(package,data),token);
        if (!activateExisting && marker==null && existing.HasValue) return existing.Value;
        string? uri=marker==null?null:"codex://threads/new?prompt="+marker;
        if (id is Guid account)
        {
            string home=AccountHome(account);
            CheckDirectories(data!);
            Directory.CreateDirectory(home);Directory.CreateDirectory(data!);
            // A new account signs in using its own file-backed Codex credential store.
            string config=Path.Combine(home,"config.toml");
            if(!File.Exists(config))
            {
                try { using var file=new FileStream(config,FileMode.CreateNew,FileAccess.Write,FileShare.None);
                    file.Write("cli_auth_credentials_store = \"file\"\n"u8); }
                catch(IOException) when(File.Exists(config)) { }
            }
            var start=new ProcessStartInfo(package.Exe){UseShellExecute=false,WorkingDirectory=home};
            start.Environment["CODEX_HOME"]=home;
            start.Environment["CODEX_ELECTRON_USER_DATA_PATH"]=data;
            foreach (var env in new[]{"OPENAI_API_KEY","CODEX_API_KEY","CODEX_ACCESS_TOKEN","CHATGPT_ACCESS_TOKEN"})
                start.Environment.Remove(env);
            start.ArgumentList.Add("--user-data-dir="+data);
            if(uri!=null){start.ArgumentList.Add("--single-argument");start.ArgumentList.Add(uri);}
            try { using var launched=Process.Start(start); }
            catch(Win32Exception){throw new InvalidOperationException("PROFILE_LAUNCH");}
        }
        else await ActivateAsync(package,uri==null?null:"--single-argument "+uri);
        var timer=Stopwatch.StartNew();
        while(timer.Elapsed<TimeSpan.FromSeconds(60))
        {
            token.ThrowIfCancellationRequested();
            var pid=await Task.Run(()=>FindWindow(package,data),token);
            if(pid.HasValue)return pid.Value;
            await Task.Delay(300,token);
        }
        throw new InvalidOperationException("PROFILE_LAUNCH");
    }

    private static int? FindWindow(DesktopPackage package,string? expectedDirectory)
    {
        var processes=Running(package);
        try
        {
            foreach(var p in processes)
            {
                try
                {
                    if(p.MainWindowHandle==IntPtr.Zero)continue;
                    if(MatchesWindow(p.Id,expectedDirectory))return p.Id;
                }
                catch(InvalidOperationException) when(p.HasExited) { }
            }
            return null;
        }
        finally { foreach(var p in processes)p.Dispose(); }
    }

    // Inspect only window-owning processes of the verified Store executable in this session.
    private static bool MatchesWindow(int pid,string? directory)
    {
        try
        {
            using var process=new System.Management.ManagementObject($"Win32_Process.Handle='{pid}'");
            return process["CommandLine"] is string command && MatchesArguments(command,directory);
        }
        catch(System.Management.ManagementException ex) when(ex.ErrorCode==System.Management.ManagementStatus.NotFound) {return false;}
    }

    private static bool MatchesArguments(string command,string? directory)
    {
        var argv=CommandLineToArgvW(command,out int count);
        if(argv==IntPtr.Zero)return false;
        try
        {
            for(int i=1;i<count;i++)
            {
                string arg=Marshal.PtrToStringUni(Marshal.ReadIntPtr(argv,i*IntPtr.Size))!;
                const string key="--user-data-dir";
                string? value=null;
                if(arg.StartsWith(key+"=",StringComparison.OrdinalIgnoreCase))value=arg[(key.Length+1)..];
                else if(arg.Equals(key,StringComparison.OrdinalIgnoreCase) && i+1<count)
                    value=Marshal.PtrToStringUni(Marshal.ReadIntPtr(argv,(i+1)*IntPtr.Size));
                if(value!=null)return directory!=null && string.Equals(value,directory,StringComparison.OrdinalIgnoreCase);
            }
            return directory==null;
        }
        finally { LocalFree(argv); }
    }

    public static int ForegroundPid(){
        GetWindowThreadProcessId(GetForegroundWindow(),out int pid);return pid;
    }

    public static AccountManager.Core.Profile? ForegroundProfile(int pid,AccountManager.Core.Profile[] local)
    {
        if(pid<=0 || local.Length==0)return null;
        try{
            using var process=Process.GetProcessById(pid);
            using var manager=Process.GetCurrentProcess();
            if(process.SessionId!=manager.SessionId || process.MainWindowHandle==IntPtr.Zero)return null;
            var pkg=Find();
            if(pkg==null || !process.ProcessName.Equals(Path.GetFileNameWithoutExtension(pkg.Exe),StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(process.MainModule?.FileName,pkg.Exe,StringComparison.OrdinalIgnoreCase))return null;
            return local.FirstOrDefault(p=>MatchesWindow(pid,p.CodexId is Guid id?Path.Combine(AccountRoot(id),"desktop"):null));
        }catch(Exception ex) when(ex is ArgumentException or InvalidOperationException or Win32Exception or System.Management.ManagementException){return null;}
    }

    public static bool ProfileWindowOpen(Guid? account)
    {
        var pkg=Find();
        return pkg!=null && FindWindow(pkg,account is Guid id?Path.Combine(AccountRoot(id),"desktop"):null)!=null;
    }

    public static bool ProfileRunning(Guid? account)
    {
        var pkg=GetLaunchPackage();
        string? folder=account.HasValue?Path.Combine(AccountRoot(account.Value),"desktop"):null;
        var processes=Running(pkg);
        try{
            return processes.Any(p=>MatchesMainProcess(p.Id,folder));
        }finally{foreach(var p in processes)p.Dispose();}
    }
    public static async Task<bool> FinishBackgroundExit(Guid? account)
    {
        var pkg=GetLaunchPackage();
        string? folder=account.HasValue?Path.Combine(AccountRoot(account.Value),"desktop"):null;
        return await Task.Run(()=>{
            var processes=Running(pkg);
            try{
                foreach(var p in processes){
                    if(!MatchesMainProcess(p.Id,folder))continue;
                    p.Refresh();if(p.MainWindowHandle!=IntPtr.Zero)return false;
                    if(!GracefulExit.Request(p) && !p.HasExited)return false;
                }
                return !ProfileRunning(account);
            }finally{foreach(var p in processes)p.Dispose();}
        });
    }
    private static bool MatchesMainProcess(int pid,string? directory)
    {
        try{
            using var process=new System.Management.ManagementObject($"Win32_Process.Handle='{pid}'");
            return process["CommandLine"] is string command && !command.Contains(" --type=",StringComparison.OrdinalIgnoreCase) && MatchesArguments(command,directory);
        }catch(System.Management.ManagementException ex) when(ex.ErrorCode==System.Management.ManagementStatus.NotFound){return false;}
    }

    public static async Task<bool> CloseProfileWindow(Guid? id)
    {
        var package=GetLaunchPackage();
        string? directory=id is Guid account?Path.Combine(AccountRoot(account),"desktop"):null;
        var pid=await Task.Run(()=>FindWindow(package,directory));
        if(pid==null)return true;
        try
        {
            using var process=Process.GetProcessById(pid.Value);
            if(!process.CloseMainWindow())return process.HasExited;
            for(int i=0;i<12;i++){
                await Task.Delay(125);process.Refresh();
                if(process.HasExited || process.MainWindowHandle==IntPtr.Zero)return true;
            }
            return false;
        }
        catch(ArgumentException){return true;}
    }

    public async Task RestartAccountAsync(Guid? id)
    {
        var pkg=GetLaunchPackage();
        var folder=id.HasValue?Path.Combine(AccountRoot(id.Value),"desktop"):null;
        var pid=await Task.Run(()=>FindWindow(pkg,folder));
        if(pid.HasValue)
        {
            using var p=Process.GetProcessById(pid.Value);
            p.CloseMainWindow();
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(10));
            try {await p.WaitForExitAsync(timeout.Token);}
            catch(OperationCanceledException){throw new InvalidOperationException("CLOSE_PENDING");}
        }
        await OpenAccountAsync(id);
    }

    [DllImport("shell32.dll",CharSet=CharSet.Unicode)]private static extern IntPtr CommandLineToArgvW(string command,out int count);
    [DllImport("kernel32.dll")]private static extern IntPtr LocalFree(IntPtr memory);
    [DllImport("user32.dll")]private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]private static extern uint GetWindowThreadProcessId(IntPtr hwnd,out int pid);
    [DllImport("user32.dll")]private static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")]private static extern bool ShowWindowAsync(IntPtr hwnd,int command);
    [DllImport("user32.dll")]private static extern bool SetForegroundWindow(IntPtr hwnd);
}
