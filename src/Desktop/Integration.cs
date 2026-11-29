using System.Runtime.InteropServices;
using System.Windows.Interop;
namespace AccountManager.Desktop;

internal sealed class Integration(HwndSource source, Action reveal) : IDisposable
{
    private const int Id=0x4341;
    private string hotkey="Off";
    [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr hwnd,int id,uint mods,uint key);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr hwnd,int id);
    public void Initialize() => source.AddHook(Handle);
    private IntPtr Handle(IntPtr hwnd,int msg,IntPtr w,IntPtr l,ref bool handled)
    {
        if(msg==0x0312 && w.ToInt32()==Id){reveal();handled=true;}
        return IntPtr.Zero;
    }
    public void SetHotkey(string next)
    {
        if(hotkey==next)return;
        string before=hotkey;
        if(before!="Off") UnregisterHotKey(source.Handle,Id);
        hotkey="Off";
        if(next=="Off")return;
        if(RegisterHotKey(source.Handle,Id,0x4003,next.EndsWith('A')?65u:77u)){hotkey=next;return;}
        if(before!="Off" && RegisterHotKey(source.Handle,Id,0x4003,before.EndsWith('A')?65u:77u))hotkey=before;
        throw new InvalidOperationException("HOTKEY_BUSY");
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
