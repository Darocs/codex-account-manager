using System.Runtime.InteropServices;
using System.Windows.Interop;
namespace AccountManager.Desktop;

internal sealed class Integration(HwndSource source, Action reveal, Action? nextAccount=null) : IDisposable
{
    private Dictionary<ManagerHotkey,int> registered=new();
    private Dictionary<int,Action> actions=new();
    [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr hwnd,int id,uint mods,uint key);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr hwnd,int id);
    public void Initialize() => source.AddHook(Handle);
    private IntPtr Handle(IntPtr hwnd,int msg,IntPtr w,IntPtr l,ref bool handled)
    {
        if(msg==0x0312 && actions.TryGetValue(w.ToInt32(),out var run)){handled=true;run();}
        return IntPtr.Zero;
    }
    public void SetHotkey(string open,string cycle="Off")
    {
        var desired=new Dictionary<ManagerHotkey,Action>();
        void Add(string value,Action callback){
            if(value=="Off")return;
            if(!ManagerHotkey.TryParse(value,out var key))throw new InvalidDataException("HOTKEY_INVALID");
            if(!desired.TryAdd(key,callback))throw new InvalidOperationException("HOTKEY_DUPLICATE");
        }
        Add(open,reveal);if(nextAccount!=null)Add(cycle,nextAccount);
        var incoming=new Dictionary<ManagerHotkey,int>();
        try{
            foreach(var key in desired.Keys.Except(registered.Keys)){
                int id=Enumerable.Range(0x4341,4).First(id=>!registered.ContainsValue(id) && !incoming.ContainsValue(id));
                if(!RegisterHotKey(source.Handle,id,key.Modifiers|0x4000,key.VirtualKey))throw new InvalidOperationException("HOTKEY_BUSY");
                incoming.Add(key,id);
            }
        }catch{foreach(int id in incoming.Values)UnregisterHotKey(source.Handle,id);throw;}
        foreach(var removed in registered.Keys.Except(desired.Keys))UnregisterHotKey(source.Handle,registered[removed]);
        registered=desired.Keys.ToDictionary(k=>k,k=>registered.TryGetValue(k,out int id)?id:incoming[k]);
        actions=desired.ToDictionary(pair=>registered[pair.Key],pair=>pair.Value);
    }
    private const string RunKey=@"Software\Microsoft\Windows\CurrentVersion\Run";
    private static string StartupCommand=>"\""+Environment.ProcessPath+"\" --login";
    public static void ForgetOwnedStartup()
    {
        using var key=Registry.CurrentUser.OpenSubKey(RunKey,true);
        if(string.Equals(key?.GetValue("CodexAccountManager") as string,StartupCommand,StringComparison.OrdinalIgnoreCase))
            key!.DeleteValue("CodexAccountManager",false);
    }
    public static void Startup(bool enabled)
    {
        using var key=Registry.CurrentUser.CreateSubKey(RunKey,true);
        if(enabled)key.SetValue("CodexAccountManager",StartupCommand);
        else key.DeleteValue("CodexAccountManager",false);
    }
    public void Dispose(){SetHotkey("Off");source.RemoveHook(Handle);}
}
