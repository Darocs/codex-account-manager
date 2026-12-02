using System.Windows.Automation;
using static AccountManager.Desktop.Widgets;

namespace AccountManager.Desktop;

internal sealed partial class Shell
{
    private readonly System.Windows.Threading.DispatcherTimer focusTimer=new(){Interval=TimeSpan.FromMilliseconds(650)};
    private int lastForeground;
    private bool readingFocus;
    private async Task TrackForeground()
    {
        if(busy || readingFocus || closing.IsCancellationRequested)return;
        int pid=WindowsDesktop.ForegroundPid();
        if(pid==lastForeground)return;
        lastForeground=pid;readingFocus=true;
        try{
            var local=vm.State.Profiles.Where(p=>p.Sid==vm.CurrentSid).ToArray();
            var found=await Task.Run(()=>WindowsDesktop.ForegroundProfile(pid,local));
            if(found!=null && !busy && !closing.IsCancellationRequested && WindowsDesktop.ForegroundPid()==pid && vm.State.Profiles.Contains(found))
                vm.Select(found);
        }finally{readingFocus=false;}
    }
    private readonly Dictionary<Guid,(CodexLogin Login,DateTime Checked)> logins=new();
    private readonly Dictionary<Guid,Task<CodexLogin>> checking=new();
    private readonly Dictionary<Guid,TextBlock> loginLabels=new();
    private readonly SemaphoreSlim loginReaders=new(2);
    private readonly Dictionary<Guid,Forms.ToolStripItem> trayProfiles=new();

    private string LoginLabel(CodexLogin? login)=>login?.Kind switch{
        null=>T("Проверяю вход…","Checking sign-in…"),
        "chatgpt"=>login.Email??T("Аккаунт ChatGPT · почта недоступна","ChatGPT account · email unavailable"),
        "signedOut"=>T("Требуется вход в Codex","Sign in to Codex"),
        "apiKey"=>T("Вход по API-ключу","API key"),
        "amazonBedrock"=>"Amazon Bedrock","gcp"=>"Google Cloud",
        _=>T("Не удалось проверить вход","Could not check sign-in")};

    private CodexLogin? Known(Profile p)=>logins.TryGetValue(p.CodexId??Guid.Empty,out var state)?state.Login:null;
    private readonly HashSet<Guid> openWindows=new();
    private async Task RefreshOpenWindows()
    {
        var local=vm.State.Profiles.Where(p=>p.Sid==vm.CurrentSid).ToArray();
        try{
            var open=await Task.Run(()=>local.Where(p=>WindowsDesktop.ProfileWindowOpen(p.CodexId)).Select(p=>p.CodexId??Guid.Empty).ToArray());
            if(closing.IsCancellationRequested)return;
            openWindows.Clear();openWindows.UnionWith(open);
            foreach(var p in local)if(trayProfiles.TryGetValue(p.CodexId??Guid.Empty,out var item))item.Text=TrayProfile(p);
        }catch(Exception ex) when(ex is InvalidOperationException or System.ComponentModel.Win32Exception or UnauthorizedAccessException){}
    }
    private string TrayProfile(Profile p)
    {
        string label=(p==vm.Current?"✓  ":"")+p.Name;
        if(p.Sid==vm.CurrentSid)label+=" · "+LoginLabel(Known(p));
        if(p.Sid==vm.CurrentSid && openWindows.Contains(p.CodexId??Guid.Empty))label+=T(" · окно открыто"," · window open");
        return label.Replace("&","&&");
    }
    private Task<CodexLogin> CheckLogin(Profile p,bool force=false)
    {
        Guid key=p.CodexId??Guid.Empty;
        if(checking.TryGetValue(key,out var pending))return pending;
        if(!force && logins.TryGetValue(key,out var old) && DateTime.UtcNow-old.Checked<TimeSpan.FromSeconds(45))return Task.FromResult(old.Login);
        return checking[key]=Fetch();
        async Task<CodexLogin> Fetch()
        {
            await Task.Yield();
            CodexLogin info;
            try{
                await loginReaders.WaitAsync(closing.Token);
                try{
                    info=await Task.Run(async ()=>{
                        if(!Directory.Exists(WindowsDesktop.AccountHome(p.CodexId)))return new CodexLogin("signedOut",null);
                        using var reader=new CodexChatReader(p.CodexId);
                        await reader.Initialize(closing.Token);
                        return await reader.Login(closing.Token);
                    },closing.Token);
                }finally{loginReaders.Release();}
            }catch(Exception ex) when(ex is IOException or InvalidOperationException or UnauthorizedAccessException or JsonException or System.ComponentModel.Win32Exception or OperationCanceledException or KeyNotFoundException){
                info=new("unknown",null);
            }finally{checking.Remove(key);}
            if(closing.IsCancellationRequested)return info;
            logins[key]=(info,DateTime.UtcNow);
            if(loginLabels.TryGetValue(key,out var label)){
                label.Text=LoginLabel(info);label.ToolTip=label.Text+" · "+DateTime.Now.ToShortTimeString();
            }
            var actual=vm.State.Profiles.FirstOrDefault(x=>x.Sid==vm.CurrentSid && x.CodexId==p.CodexId);
            if(actual!=null && trayProfiles.TryGetValue(key,out var item))item.Text=TrayProfile(actual);
            return info;
        }
    }
    private void RefreshLogins(bool force=false)
    {
        if(closing.IsCancellationRequested)return;
        foreach(var p in vm.State.Profiles.Where(p=>p.Sid==vm.CurrentSid))_=CheckLogin(p,force);
    }

    private TextBlock ProfileLogin(Profile p,double size)
    {
        var label=Text(p.Sid==vm.CurrentSid?LoginLabel(Known(p)):T("Другой пользователь Windows","Another Windows user"),size,"Quiet");
        label.TextWrapping=TextWrapping.NoWrap;label.TextTrimming=TextTrimming.CharacterEllipsis;
        AutomationProperties.SetAutomationId(label,"Login-"+(p.CodexId?.ToString("N")??p.Sid));
        if(p.Sid==vm.CurrentSid)loginLabels[p.CodexId??Guid.Empty]=label;
        return label;
    }
}
