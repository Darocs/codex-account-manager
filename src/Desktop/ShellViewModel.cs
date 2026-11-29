namespace AccountManager.Desktop;

internal sealed class ShellViewModel(CatalogStore store, Catalog catalog, string currentSid) : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    public Catalog State { get; private set; } = catalog;
    public string CurrentSid { get; } = currentSid;
    public Profile? Current => State.Profiles.FirstOrDefault(p => p.Sid == CurrentSid);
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
        if (!edit && State.Profiles.Any(p => p.Sid == profile.Sid)) throw new InvalidOperationException("DUPLICATE");
        var next = edit ? State.Profiles.Select(p => p.Sid == profile.Sid ? profile : p).ToList() : [.. State.Profiles, profile];
        Apply(State with { Profiles = next });
    }
    public void Remove(Profile profile) => Apply(State with { Profiles = State.Profiles.Where(p => p.Sid != profile.Sid).ToList() });
}
