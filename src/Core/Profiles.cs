using System.Text.Json;
using System.Text.RegularExpressions;

namespace AccountManager.Core;

public sealed record Profile(string Sid, string Name, string Color, string Avatar, Guid? CodexId = null);
public sealed record Appearance(string Theme = "System", string Language = "ru");
public sealed record Preferences
{
    public Appearance Appearance { get; init; } = new();
    public bool StartWithWindows { get; init; }
    public bool StartHidden { get; init; }
    public bool CloseToTray { get; init; } = true;
    public bool OpenOnArrival { get; init; }
    public bool ConfirmSwitch { get; init; } = true;
    public bool WarnTasks { get; init; } = true;
    public string Hotkey { get; init; } = "Off";
    public string SwitchHotkey { get; init; } = "Off";
    public bool LogErrors { get; init; } = true;
    public Guid? SelectedCodexId { get; init; }
    public bool ClosePreviousCodex { get; init; } = true;
    public SharedPair? NativeHistory { get; init; }
    public string? HistoryPath { get; init; }
}
public sealed record SharedPair(Guid? First, Guid? Second,string? FirstLogin=null,string? SecondLogin=null)
{
    public bool Includes(Guid? id) => id == First || id == Second;
}
public sealed record Catalog(int Schema, List<Profile> Profiles, Preferences Preferences)
{
    public static Catalog Empty => new(1, [], new());
    public void Validate()
    {
        if (Schema != 1 || Profiles is null || Preferences is null ||
            Profiles.Any(p => p is null || !ValidSid(p.Sid) || string.IsNullOrWhiteSpace(p.Name) ||
                p.Name.Length > 64 || p.Name.Any(char.IsControl) || p.Avatar is null || p.Avatar.Length is < 1 or > 8 ||
                p.Avatar.Any(char.IsControl) || p.Color is null || !Regex.IsMatch(p.Color, "^#[0-9a-fA-F]{6}$")) ||
            Profiles.Any(p => p.CodexId == Guid.Empty) ||
            Profiles.Select(p => (p.Sid,p.CodexId)).Distinct().Count() != Profiles.Count ||
            (Preferences.SelectedCodexId is Guid selected && !Profiles.Any(p => p.CodexId == selected)) ||
            (Preferences.Hotkey != "Off" && !ManagerHotkey.TryParse(Preferences.Hotkey, out _)))
            throw new InvalidDataException("Invalid catalog");
        if(Preferences.NativeHistory is {} pair && (pair.First==pair.Second || pair.First==Guid.Empty || pair.Second==Guid.Empty))
            throw new InvalidDataException("Invalid shared history pair");
        if(Preferences.SwitchHotkey!="Off"){
            if(!ManagerHotkey.TryParse(Preferences.SwitchHotkey,out var cycle))throw new InvalidDataException("HOTKEY_INVALID");
            if(ManagerHotkey.TryParse(Preferences.Hotkey,out var show) && show==cycle)throw new InvalidOperationException("HOTKEY_DUPLICATE");
        }
        ValidateAppearance(Preferences.Appearance);
    }
    public static bool ValidSid(string? sid) =>
        sid is not null && Regex.IsMatch(sid, @"^S-1-(?:\d{1,12}-){1,15}\d{1,10}$");
    public static void ValidateAppearance(Appearance appearance)
    {
        if (appearance is null || appearance.Theme is not ("System" or "Light" or "Dark") ||
            appearance.Language is not ("ru" or "en")) throw new InvalidDataException("Invalid appearance");
    }
}

public sealed class CatalogStore(string folder)
{
    public string Folder => folder;
    private string Current => Path.Combine(folder, "settings.json");
    private string Backup => Path.Combine(folder, "previous.json");
    public bool HasBackup => File.Exists(Backup);
    public Catalog Read()
    {
        try { return ReadFile(Current); }
        catch (FileNotFoundException) { return Catalog.Empty; }
        catch (DirectoryNotFoundException) { return Catalog.Empty; }
    }
    public Catalog ReadBackup() => ReadFile(Backup);
    private static Catalog ReadFile(string path)
    {
        using var input = File.OpenRead(path);
        var value = JsonSerializer.Deserialize<Catalog>(input) ?? throw new InvalidDataException();
        value.Validate();
        return value;
    }
    public void Save(Catalog value)
    {
        value.Validate();
        Directory.CreateDirectory(folder);
        var temp = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(output, value);
                output.Flush(true);
            }
            if (File.Exists(Current)) File.Replace(temp, Current, Backup);
            else File.Move(temp, Current);
        }
        finally { File.Delete(temp); }
    }
}

public interface IDesktop
{
    string CurrentSid { get; }
    bool ExistsUser(string sid);
    Task OpenAccountAsync(Guid? id,CancellationToken token=default);
    void RequestUserSelection();
}
public enum Transition { Opened, CurrentSession, AwaitingWindowsSignIn }
public sealed class ProfileSwitcher(IDesktop desktop)
{
    public async Task<Transition> SwitchAsync(Profile profile, bool openCurrent)
    {
        if (!desktop.ExistsUser(profile.Sid)) throw new InvalidOperationException("USER_UNAVAILABLE");
        if (profile.Sid != desktop.CurrentSid)
        {
            desktop.RequestUserSelection();
            return Transition.AwaitingWindowsSignIn;
        }
        if (!openCurrent) return Transition.CurrentSession;
        await desktop.OpenAccountAsync(profile.CodexId);
        return Transition.Opened;
    }
}
