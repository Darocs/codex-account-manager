using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
namespace AccountManager.Desktop;

internal static class DesktopShortcut
{
    private const string PortableName = "Codex Account Manager (portable)";
    internal static bool IsInstalled(string? exe) => string.Equals(exe,
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Programs", "Codex Account Manager", "CodexAccountManager.exe"), StringComparison.OrdinalIgnoreCase);

    internal static bool EnsureForLaunch(string[] args)
    {
#if CAM_SINGLE_FILE
        string? exe = Environment.ProcessPath;
        if (args.Length != 0 || exe == null || IsInstalled(exe)) return true;
        try { string desktop=Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            return EnsurePortable(desktop,exe) && EnsurePortable(desktop,exe,true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or COMException or ArgumentException or System.Security.SecurityException) { return false; }

#else
        return true;
#endif
    }

    internal static bool EnsurePortable(string desktop,string exe,bool selected=false)
    {
        if (!Path.IsPathFullyQualified(desktop) || !Directory.Exists(desktop)) return false;
        string label=selected?"ChatGPT (CAM portable)":PortableName;
        string arguments=selected?"--open-selected":"";
        string path = Path.Combine(desktop, label + ".lnk");
        string temporary = Path.Combine(desktop, Guid.NewGuid().ToString("N") + ".lnk");
        var link = (IShellLinkW)new ShellLink();
        try
        {
            var file = (IPersistFile)link;
            bool replace = File.Exists(path);
            if (replace)
            {
                file.Load(path, 0);
                var value = new StringBuilder(32768);
                link.GetPath(value, value.Capacity, IntPtr.Zero, 4); // SLGP_RAWPATH
                bool same=string.Equals(value.ToString(),exe,StringComparison.OrdinalIgnoreCase);
                link.GetArguments(value,value.Capacity);
                if(same && value.ToString()==arguments)return true;
                link.GetDescription(value, value.Capacity);
                if (value.ToString() != label) return false;
                link.GetArguments(value, value.Capacity);
                if (value.ToString() != arguments) return false;
            }
            link.SetPath(exe);
            link.SetWorkingDirectory(Path.GetDirectoryName(exe)!);
            link.SetIconLocation(exe, 0);
            link.SetDescription(label);
            link.SetArguments(arguments);
            file.Save(temporary, false);
            File.Move(temporary, path, replace);
            return true;
        }
        finally
        {
            Marshal.FinalReleaseComObject(link);
            File.Delete(temporary);
        }
    }

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLink { }

    // IShellLinkW methods appear in their native vtable order through SetPath.
    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int length, IntPtr findData, uint flags);
        void GetIDList(out IntPtr list);
        void SetIDList(IntPtr list);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder text, int length);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string text);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder directory, int length);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string directory);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder args, int length);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string args);
        void GetHotkey(out ushort hotkey);
        void SetHotkey(ushort hotkey);
        void GetShowCmd(out int command);
        void SetShowCmd(int command);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int length, out int index);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path, int index);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path, uint reserved);
        void Resolve(IntPtr owner, uint flags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string path);
    }
}
