namespace AccountManager.Desktop;

internal sealed class ShellViewModel(CatalogStore store, Catalog catalog, string currentSid) : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    public Catalog State { get; private set; } = catalog;
    public string CurrentSid { get; } = currentSid;
    public Profile? Current => State.Profiles.FirstOrDefault(p => p.Sid == CurrentSid && p.CodexId == State.Preferences.SelectedCodexId);
    public string T(string ru, string en) => State.Preferences.Appearance.Language == "en" ? en : ru;
    public void Apply(Catalog next)
    {
        store.Save(next);
        State = next;
        PropertyChanged?.Invoke(this,new(nameof(State)));
        PropertyChanged?.Invoke(this,new(nameof(Current)));
    }
    public void Put(Profile profile, bool edit)
    {
        if (!edit && State.Profiles.Any(p => p.Sid == profile.Sid && p.CodexId == profile.CodexId)) throw new InvalidOperationException("DUPLICATE");
        var next = edit ? State.Profiles.Select(p => p.Sid == profile.Sid && p.CodexId == profile.CodexId ? profile : p).ToList() : [.. State.Profiles, profile];
        if (!edit && profile.CodexId.HasValue && !next.Any(p => p.Sid == CurrentSid && p.CodexId == null))
            next.Insert(0,new Profile(CurrentSid,T("Основной Codex","Default Codex"),"#28634F","C"));
        Apply(State with { Profiles = next });
    }
    public Profile? NextLocal()
    {
        var local=State.Profiles.Where(p=>p.Sid==CurrentSid).ToList();
        if(local.Count<2)return null;
        int current=local.FindIndex(p=>p==Current);
        return local[(current+1)%local.Count];
    }
    public void Select(Profile profile)
    {
        if (profile.Sid == CurrentSid && Current != profile)
            Apply(State with { Preferences = State.Preferences with {SelectedCodexId=profile.CodexId} });
    }
    public void Remove(Profile profile) => Apply(State with {
        Profiles = State.Profiles.Where(p => p != profile).ToList(),
        Preferences = State.Preferences with { SelectedCodexId = profile == Current ? null : State.Preferences.SelectedCodexId,
            NativeHistory = profile.Sid==CurrentSid && State.Preferences.NativeHistory?.Includes(profile.CodexId)==true ? null : State.Preferences.NativeHistory } });
}
