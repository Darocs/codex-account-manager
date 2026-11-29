using System.Runtime.InteropServices;
using System.Windows.Interop;
namespace AccountManager.Desktop;

internal sealed class Integration(HwndSource source, Action reveal) : IDisposable
{
    private int id=0x4341;
    private string hotkey="Off";
    [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr hwnd,int id,uint mods,uint key);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr hwnd,int id);
    public void Initialize() => source.AddHook(Handle);
    private IntPtr Handle(IntPtr hwnd,int msg,IntPtr w,IntPtr l,ref bool handled)
    {
        if(msg==0x0312 && w.ToInt32()==id){reveal();handled=true;}
        return IntPtr.Zero;
    }
    public void SetHotkey(string next)
    {
        if(hotkey==next)return;
        int newId = id == 0x4341 ? 0x4342 : 0x4341;
        if (next != "Off")
        {
            if (!ManagerHotkey.TryParse(next, out var key)) throw new InvalidDataException("HOTKEY_INVALID");
            if (!RegisterHotKey(source.Handle, newId, key.Modifiers | 0x4000, key.VirtualKey))
                throw new InvalidOperationException("HOTKEY_BUSY");
        }
        if (hotkey != "Off") UnregisterHotKey(source.Handle, id);
        id = newId;
        hotkey = next;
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
