using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Xml.Linq;
using AccountManager.Core;
using Microsoft.Win32;

namespace AccountManager.Windows;

public sealed record DesktopPackage(string Version, string Exe, string AppId);
public sealed class WindowsDesktop : IDesktop
{
    private const string Family = "OpenAI.Codex_2p2nqsd0c76g0";
    public string CurrentSid => WindowsIdentity.GetCurrent().User!.Value;
    public static string ResolveUser(string name)
    {
        // Restrict this catalogue to local machine users and qualified domain identities.
        string account = name.Trim();
        if (account.StartsWith(@".\")) account = Environment.MachineName + account[1..];
        if (!account.Contains('\\')) account = Environment.MachineName + @"\" + account;
        var sid=(SecurityIdentifier)new NTAccount(account).Translate(typeof(SecurityIdentifier));
        if (!IsUser(sid)) throw new IdentityNotMappedException();
        return sid.Value;
    }
    public bool ExistsUser(string sid)
    {
        return IsUser(new SecurityIdentifier(sid));
    }
    private static bool IsUser(SecurityIdentifier sid)
    {
        var data=new byte[sid.BinaryLength];
        sid.GetBinaryForm(data,0);
        uint nameSize=0, domainSize=0;
        LookupAccountSid(null,data,null,ref nameSize,null,ref domainSize,out _);
        if (nameSize==0) return false;
        return LookupAccountSid(null,data,new StringBuilder((int)nameSize),ref nameSize,
            new StringBuilder((int)domainSize),ref domainSize,out int kind) && kind==1;
    }
    [DllImport("advapi32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    private static extern bool LookupAccountSid(string? system,byte[] sid,StringBuilder? name,
        ref uint nameSize,StringBuilder? domain,ref uint domainSize,out int kind);
    public static DesktopPackage? Find()
    {
        uint count = 0, chars = 0;
        int status = GetPackagesByPackageFamily(Family, ref count, IntPtr.Zero, ref chars, IntPtr.Zero);
        if (status == 0 && count == 0) return null;
        if (status != 122) throw new InvalidOperationException("PACKAGE_QUERY");
        var pointers = Marshal.AllocHGlobal(checked((int)count * IntPtr.Size));
        var buffer = Marshal.AllocHGlobal(checked((int)chars * sizeof(char)));
        try
        {
            if (GetPackagesByPackageFamily(Family, ref count, pointers, ref chars, buffer) != 0)
                throw new InvalidOperationException("PACKAGE_CHANGED");
            var found = new List<DesktopPackage>();
            for (int i = 0; i < count; i++)
            {
                var full = Marshal.PtrToStringUni(Marshal.ReadIntPtr(pointers, i * IntPtr.Size))!;
                uint length = 0;
                if (GetPackagePathByFullName(full, ref length, null) != 122) continue;
                var path = new StringBuilder((int)length);
                if (GetPackagePathByFullName(full, ref length, path) != 0) continue;
                var xml = XDocument.Load(Path.Combine(path.ToString(), "AppxManifest.xml"));
                var app = xml.Descendants().FirstOrDefault(x => x.Name.LocalName == "Application" && (string?)x.Attribute("Id") == "App");
                if ((string?)app?.Attribute("Executable") is not string exe) continue;
                string file = Path.GetFullPath(Path.Combine(path.ToString(), exe));
                if (!File.Exists(file)) continue;
                string version = (string?)xml.Root?.Elements().FirstOrDefault(x => x.Name.LocalName == "Identity")?.Attribute("Version") ?? "0.0";
                found.Add(new(version, file, Family + "!App"));
            }
            return found.OrderByDescending(p => Version.Parse(p.Version)).FirstOrDefault();
        }
        finally { Marshal.FreeHGlobal(buffer); Marshal.FreeHGlobal(pointers); }
    }

    public static List<Process> Running(DesktopPackage package)
    {
        using var self = Process.GetCurrentProcess();
        var result = new List<Process>();
        foreach (var process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(package.Exe)))
        {
            try
            {
                if (process.SessionId == self.SessionId &&
                    string.Equals(process.MainModule?.FileName, package.Exe, StringComparison.OrdinalIgnoreCase))
                { result.Add(process); continue; }
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { }
            process.Dispose();
        }
        return result;
    }

    public static int Count(DesktopPackage package)
    {
        var processes = Running(package);
        foreach (var process in processes) process.Dispose();
        return processes.Count;
    }
    public Task OpenAsync() => ActivateAsync(GetLaunchPackage(), null);

    public async Task OpenDraftAsync(string text, CancellationToken cancellation)
    {
        var package = GetLaunchPackage();
        // Keep archive content out of process arguments and URI handlers.
        string marker = "CAM-" + Guid.NewGuid().ToString("N");
        await ActivateAsync(package, "--single-argument codex://threads/new?prompt=" + marker);
        await Task.Run(() => DraftEditor.Fill(package, marker, text, cancellation), cancellation);
    }

    private static DesktopPackage GetLaunchPackage()
    {
        EnsurePrivateHome();
        return Find() ?? throw new InvalidOperationException("MISSING_CODEX");
    }

    private static async Task ActivateAsync(DesktopPackage package, string? arguments)
    {
        var activator = (IActivationManager)new ActivationManager();
        try { Marshal.ThrowExceptionForHR(activator.ActivateApplication(package.AppId, arguments, 0, out _)); }
        finally { Marshal.FinalReleaseComObject(activator); }
        for (int attempt = 0; attempt < 30; attempt++)
        {
            if (Count(package) > 0) return;
            await Task.Delay(250);
        }
        throw new InvalidOperationException("LAUNCH_UNVERIFIED");
    }
    public async Task RestartAsync()
    {
        EnsurePrivateHome();
        var package = Find() ?? throw new InvalidOperationException("MISSING_CODEX");
        var processes = Running(package);
        try
        {
            foreach (var p in processes.Where(p => p.MainWindowHandle != IntPtr.Zero)) p.CloseMainWindow();
            for (int attempt = 0; attempt < 40 && Count(package) > 0; attempt++) await Task.Delay(250);
            if (Count(package) != 0) throw new InvalidOperationException("CLOSE_PENDING");
        }
        finally { foreach (var p in processes) p.Dispose(); }
        await OpenAsync();
    }
    private static void EnsurePrivateHome()
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        foreach (string key in new[] { "CODEX_HOME", "CODEX_ELECTRON_USER_DATA_PATH" })
        {
            string? configured = Environment.GetEnvironmentVariable(key);
            if (string.IsNullOrWhiteSpace(configured)) continue;
            if (!Path.IsPathFullyQualified(configured)) throw new InvalidOperationException("SHARED_HOME");
            string path = Path.GetFullPath(configured);
            if (!path.StartsWith(Path.TrimEndingDirectorySeparator(home) + Path.DirectorySeparatorChar,
                StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("SHARED_HOME");
            for (DirectoryInfo? dir = new(path); dir != null && !string.Equals(dir.FullName,home,StringComparison.OrdinalIgnoreCase); dir = dir.Parent)
                if (dir.Exists && dir.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw new InvalidOperationException("SHARED_HOME");
        }
    }

    public void RequestUserSelection()
    {
        if (SystemInformationLocked() || !LockWorkStation()) throw new InvalidOperationException("SWITCH_UNAVAILABLE");
    }
    private static bool SystemInformationLocked() =>
        Equals(Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System","HideFastUserSwitching",0), 1);

    [DllImport("user32.dll", SetLastError=true)] private static extern bool LockWorkStation();
    [DllImport("kernel32.dll", CharSet=CharSet.Unicode, ExactSpelling=true)]
    private static extern int GetPackagesByPackageFamily(string family, ref uint count, IntPtr names, ref uint length, IntPtr buffer);
    [DllImport("kernel32.dll", CharSet=CharSet.Unicode, ExactSpelling=true)]
    private static extern int GetPackagePathByFullName(string name, ref uint length, StringBuilder? path);

    [ComImport, Guid("45BA127D-10A8-46EA-8AB7-56EA9078943C")] private class ActivationManager { }
    [ComImport, Guid("2E941141-7F97-4756-BA1D-9DECDE894A3D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IActivationManager
    {
        [PreserveSig] int ActivateApplication([MarshalAs(UnmanagedType.LPWStr)] string id,
            [MarshalAs(UnmanagedType.LPWStr)] string? args, uint options, out uint pid);
    }
}
