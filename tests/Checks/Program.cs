using AccountManager.Core;
using AccountManager.Windows;

var win = new WindowsDesktop();
if(args.Contains("--native-history")){await NativeChecks.Run();return;}
if(args.Contains("--local-chat-check"))
{
    using var reader=new CodexChatReader(null);
    using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(45));
    await reader.Initialize(deadline.Token);
    var chats=await reader.List(null,deadline.Token);
    Console.WriteLine("PASS official app-server listed account-scoped chat metadata, rows: "+chats.Chats.Count);
    if(Array.IndexOf(args,"--fixture-id") is int idx && idx>=0){
        var body=await reader.Read(new LocalChat(args[idx+1],"Fixture"),deadline.Token);
        if(!body.Contains("qa user message") || !body.Contains("qa assistant reply") || body.Contains("private tool output"))
            throw new Exception("Unexpected transcript content");
        Console.WriteLine("PASS loaded fixture user and assistant messages without tool output");
    }
    return;
}
if(Array.IndexOf(args,"--open-local-account") is int accountIndex && accountIndex>=0)
{
    await win.OpenAccountAsync(Guid.Parse(args[accountIndex+1]));
    Console.WriteLine("PASS selected isolated Desktop window");
    return;
}
if (args.Contains("--probe") || args.Contains("--open-current"))
{
    var pkg = WindowsDesktop.Find();
    Console.WriteLine($"AppX: {pkg?.Version ?? "absent"}, processes in this session: {(pkg is null ? 0 : WindowsDesktop.Count(pkg))}");
    Console.WriteLine($"Current Windows identity resolves: {win.ExistsUser(win.CurrentSid)}");
    if (args.Contains("--open-current"))
    {
        await win.OpenAsync();
        Console.WriteLine("Registered Desktop activation verified in current Windows session");
    }
    return;
}
string root = Path.Combine(Path.GetTempPath(), "cam-test-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
var a = new Profile("S-1-5-21-1-2-3-1001", "A", "#186754", "A");
var b = a with { Sid = "S-1-5-21-1-2-3-1002", Name = "B" };
var desktop = new FakeDesktop(a.Sid);
var service = new ProfileSwitcher(desktop);
void Check(string name, bool ok)
{
    if (!ok) throw new Exception(name);
    Console.WriteLine("PASS " + name);
}
try
{
    var store = new CatalogStore(root);
    var one = Catalog.Empty with { Profiles = [a] };
    store.Save(one);
    Check("first profile", store.Read().Profiles.SequenceEqual([a]));
    store.Save(one with { Profiles = [a,b] });
    Check("second profile and application restart", new CatalogStore(root).Read().Profiles.SequenceEqual([a,b]));
    Check("previous catalog backup", store.ReadBackup().Profiles.SequenceEqual([a]));
    try { store.Save(one with { Profiles = [a,a] }); throw new Exception("duplicate accepted"); }
    catch (InvalidDataException) { Check("invalid edit leaves previous catalog intact", store.Read().Profiles.Count == 2); }
    Check("switch waits for secure Windows sign-in", await service.SwitchAsync(b,true) == Transition.AwaitingWindowsSignIn && desktop.Locks == 1 && desktop.Opens == 0);
    Check("current session optional launch", await service.SwitchAsync(a,false) == Transition.CurrentSession);
    Check("current session launch", await service.SwitchAsync(a,true) == Transition.Opened && desktop.Opens == 1);
    var secondAccount=a with {CodexId=Guid.NewGuid(),Name="Second Codex"};
    var localCatalog=Catalog.Empty with {Profiles=[a,secondAccount],Preferences=new(){SelectedCodexId=secondAccount.CodexId}};
    localCatalog.Validate();
    int locks=desktop.Locks;
    Check("same-session account routes by profile ID without locking Windows",
        await service.SwitchAsync(secondAccount,true)==Transition.Opened && desktop.LastAccount==secondAccount.CodexId && desktop.Locks==locks);
    desktop.Fail = true;
    try { await service.SwitchAsync(b,true); throw new Exception("lock succeeded"); }
    catch (InvalidOperationException) { Check("switch error preserves current profile", desktop.CurrentSid == a.Sid && store.Read().Profiles.Count == 2); }
    try { await service.SwitchAsync(a,true); throw new Exception("Codex missing"); }
    catch (FileNotFoundException) { Check("missing Codex leaves catalog intact", store.Read().Profiles.Count == 2); }
    desktop.Exists = false;
    try { await service.SwitchAsync(b,true); throw new Exception("unknown user accepted"); }
    catch (InvalidOperationException ex) when (ex.Message == "USER_UNAVAILABLE") { Check("missing Windows identity", true); }
    string project = Path.Combine(root,"example-repository.txt");
    File.WriteAllText(project,"keep");
    store.Save(one);
    Check("remove association preserves project", File.ReadAllText(project) == "keep");
    var occupied = new CatalogStore(project);
    try { occupied.Save(one); throw new Exception("write succeeded"); }
    catch (IOException) { Check("unavailable settings path", File.ReadAllText(project) == "keep"); }
    File.WriteAllText(Path.Combine(root,"settings.json"),"{bad");
    try { store.Read(); throw new Exception("bad JSON accepted"); }
    catch (System.Text.Json.JsonException) { Check("damaged catalog retains valid backup",store.ReadBackup().Profiles.Count == 2); }
    store.Save(store.ReadBackup());
    Check("restore validated backup",store.Read().Profiles.SequenceEqual([a,b]));
    var repository=Path.Combine(root,"shared-project");
    Directory.CreateDirectory(Path.Combine(repository,".git"));
    SharedProject.Write(repository,"medium");
    var config=Path.Combine(repository,".codex","config.toml");
    Check("shared config contains only approved setting",File.ReadAllText(config).Trim()=="model_reasoning_effort = \"medium\"");
    try { SharedProject.Write(repository,"low"); throw new Exception("existing config overwritten"); }
    catch(IOException){Check("existing project config preserved",File.ReadAllText(config).Contains("medium"));}
    try { SharedProject.Write(repository,"unexpected"); throw new Exception("unexpected setting accepted"); }
    catch(InvalidDataException){Check("unlisted config value rejected",true);}
    const string demoPhrase="sample local acceptance phrase";
    var archiveFile=Path.Combine(root,"project.camhistory");
    using var first=SharedHistory.Open(archiveFile,demoPhrase,true);
    first.Add("First title","Transcript from profile A");
    using var second=SharedHistory.Open(archiveFile,demoPhrase,false);
    Check("second client reads explicitly shared transcript",second.Read().Single().Body=="Transcript from profile A");
    second.Add("Next step","Continue in B");
    first.Add("Return","Back in A");
    Check("stale clients append without losing entries",second.Read().Count==3);
    Check("title and transcript absent from plaintext file",!System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(archiveFile)).Contains("Transcript from profile A") && !System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(archiveFile)).Contains("First title"));
    try { using var wrong=SharedHistory.Open(archiveFile,"incorrect sample passphrase",false); throw new Exception("wrong phrase accepted"); }
    catch(System.Security.Cryptography.CryptographicException){Check("wrong phrase rejected",true);}
    try {using var duplicate=SharedHistory.Open(archiveFile,demoPhrase,true);throw new Exception("archive overwritten");}
    catch(IOException){Check("existing archive preserved",first.Read().Count==3);}
    var damaged=File.ReadAllBytes(archiveFile);damaged[^1]^=1;File.WriteAllBytes(archiveFile,damaged);
    try { first.Add("New","text");throw new Exception("invalid archive accepted");}
    catch(System.Security.Cryptography.CryptographicException){Check("tampered archive rejected before overwrite",File.ReadAllBytes(archiveFile).SequenceEqual(damaged));}
    second.Dispose();
    try{second.Read();throw new Exception("unlocked after dispose");}
    catch(ObjectDisposedException){Check("locked archive cannot be read",true);}
}
finally { Directory.Delete(root,true); }

sealed class FakeDesktop(string sid) : IDesktop
{
    public string CurrentSid => sid;
    public bool Fail, Exists = true;
    public int Locks, Opens;
    public bool ExistsUser(string id) => Exists;
    public Guid? LastAccount;
    public Task OpenAccountAsync(Guid? id,CancellationToken token=default) {LastAccount=id; if (Fail) throw new FileNotFoundException(); Opens++; return Task.CompletedTask; }
    public void RequestUserSelection() { if (Fail) throw new InvalidOperationException(); Locks++; }
}
