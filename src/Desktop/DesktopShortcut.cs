using System.Runtime.InteropServices;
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
        try { return EnsurePortable(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),exe); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or COMException or ArgumentException or System.Security.SecurityException) { return false; }

#else
        return true;
#endif
    }

    internal static bool EnsurePortable(string desktop,string exe)
    {
        if (!Path.IsPathFullyQualified(desktop) || !Directory.Exists(desktop)) return false;
        string path = Path.Combine(desktop, PortableName + ".lnk");
        Type type = Type.GetTypeFromProgID("WScript.Shell", true)!;
        dynamic shell = Activator.CreateInstance(type)!;
        string temporary = Path.Combine(desktop, Guid.NewGuid().ToString("N") + ".lnk");
        try
        {
            bool replace = File.Exists(path);
            if (replace)
            {
                dynamic previous = shell.CreateShortcut(path);
                try
                {
                    if (string.Equals((string)previous.TargetPath,exe,StringComparison.OrdinalIgnoreCase)) return true;
                    if ((string)previous.Description != PortableName || (string)previous.Arguments != "") return false;
                }
                finally { Marshal.FinalReleaseComObject(previous); }
            }
            dynamic link = shell.CreateShortcut(temporary);
            try
            {
                link.TargetPath = exe;
                link.WorkingDirectory = Path.GetDirectoryName(exe);
                link.IconLocation = exe + ",0";
                link.Description = PortableName;
                link.Save();
            }
            finally { Marshal.FinalReleaseComObject(link); }
            File.Move(temporary,path,replace);
            return true;
        }
        finally { Marshal.FinalReleaseComObject(shell); if(File.Exists(temporary)) File.Delete(temporary); }
    }
}
