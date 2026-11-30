using static AccountManager.Desktop.Widgets;

namespace AccountManager.Desktop;

internal sealed partial class Shell
{
    private string historyStatus="";
    private void HistoryPair()
    {
        var local=vm.State.Profiles.Where(p=>p.Sid==vm.CurrentSid).ToList();
        var group=Group(T("Все чаты в Codex","All chats in Codex"));
        var pair=Options.NativeHistory;
        var first=pair==null?vm.Current:local.Find(p=>p.CodexId==pair.First);
        if(pair==null)first??=local.FirstOrDefault();
        var other=local.Where(p=>p!=first).ToList();
        Profile? partner=pair!=null?local.Find(p=>p.CodexId==pair.Second):other.FirstOrDefault();
        if(pair==null && other.Count>1){
            var chooser=new ComboBox{ItemsSource=other,DisplayMemberPath=nameof(Profile.Name),SelectedIndex=0};
            chooser.SelectionChanged+=(_,_)=>partner=chooser.SelectedItem as Profile;
            SettingRow(group,T("Второй аккаунт","Second account"),chooser);
        }
        group.Children.Add(Text(pair==null?T("Личная история включена. Можно объединить локальные переписки двух профилей.","History is private. You can share the local chats of two profiles."):
            string.Join("  ↔  ",first?.Name,partner?.Name),14,"Quiet"));
        var buttons=new WrapPanel();group.Children.Add(buttons);
        if(pair==null){
            var enable=Button(T("Включить общую историю…","Enable shared history…"),()=>Run(async()=>{
                if(first==null || partner==null)return;
                var logins=await Task.WhenAll(CheckLogin(first,true),CheckLogin(partner,true));
                var selection=new SharedPair(first.CodexId,partner.CodexId,NativeHistorySync.Identity(logins[0]),NativeHistorySync.Identity(logins[1]));
                if(selection.FirstLogin==selection.SecondLogin)throw new InvalidOperationException("HISTORY_ACCOUNT");
                string names=first.Name+" ("+logins[0].Email+") ↔ "+partner.Name+" ("+logins[1].Email+")";
                if(!Ask(names+"\n\n"+T("Скопировать все локальные чаты этих двух аккаунтов в обе стороны? Текст переписок появится в Codex на этом компьютере. При отключении копии сохранятся.","Copy all local chats between these accounts in both directions? Conversation text will be available in Codex on this PC. Copies remain when sharing is disabled.")))return;
                vm.Apply(vm.State with {Preferences=Options with {NativeHistory=selection}});
                await SyncPair();
            }),true);
            enable.IsEnabled=other.Count>0;buttons.Children.Add(enable);
            if(other.Count==0)group.Children.Add(Text(T("Добавьте и откройте второй аккаунт в этом сеансе Windows.","Add and sign in to a second account in this Windows session."),12,"Quiet"));
        }else{
            buttons.Children.Add(Button(T("Синхронизировать сейчас","Sync now"),()=>Run(async()=>{await SyncPair();})));
            buttons.Children.Add(Button(T("Отключить","Disable"),()=>Run(()=>{
                historyStatus="";vm.Apply(vm.State with {Preferences=Options with {NativeHistory=null}});return Task.CompletedTask;})));
        }
        if(historyStatus.Length>0)group.Children.Add(Text(historyStatus,13,"Quiet"));
    }
    private async Task SyncPair()
    {
        if(Options.NativeHistory is not {} pair)return;
        foreach(var id in new[]{pair.First,pair.Second})
            if(!vm.State.Profiles.Any(p=>p.Sid==vm.CurrentSid && p.CodexId==id))throw new InvalidOperationException("HISTORY_ACCOUNT");
        status.Text=T("Синхронизирую локальные чаты обоих аккаунтов…","Syncing local chats from both accounts…");
        var result=await Task.Run(()=>NativeHistorySync.Run(pair,store.Folder,closing.Token),closing.Token);
        historyStatus=T($"Записано: {result.Written}. Без изменений: {result.Unchanged}. Ошибок проверки: {result.Failed}.",
            $"Written: {result.Written}. Unchanged: {result.Unchanged}. Verification errors: {result.Failed}.");
        if(result.SidebarPending)historyStatus+=T(" Группы обновятся при следующем запуске закрытого профиля через CAM."," Project groups will update when CAM next starts the closed profile.");
        status.Text=historyStatus;if(tab==3)Render();
    }

    private async Task<string> SyncBeforeSwitch(Profile target)
    {
        if(Options.NativeHistory?.Includes(target.CodexId)!=true)return "";
        using var slow=CancellationTokenSource.CreateLinkedTokenSource(closing.Token);
        async Task NotifyIfSlow(){
            try{await Task.Delay(2500,slow.Token);
                if(!IsActive)tray.ShowBalloonTip(2000,Title,T("Обновляю историю перед переходом в ","Updating chats before switching to ")+target.Name,Forms.ToolTipIcon.Info);
            }catch(OperationCanceledException){}
        }
        _=NotifyIfSlow();
        try{await SyncPair();return " "+historyStatus;}
        catch(Exception ex) when(ex is IOException or InvalidOperationException or UnauthorizedAccessException or JsonException or Microsoft.Data.Sqlite.SqliteException){
            historyStatus=T("История не синхронизирована. Проверьте вход обоих аккаунтов в разделе «История».","History did not sync. Check both sign-ins on the History page.");
            return " "+historyStatus;
        }finally{slow.Cancel();}
    }
    private async Task<string> SelectOpened(Profile target,Profile? previous)
    {
        var login=await CheckLogin(target,true);
        vm.Select(target);
        string message=target.Name+" · "+LoginLabel(login);
        if(previous!=null && previous.CodexId!=target.CodexId && Options.ClosePreviousCodex && login.SignedIn){
            var active=await Task.Run(()=>WindowsDesktop.ForegroundProfile(WindowsDesktop.ForegroundPid(),[target]));
            if(active==null)return message;
            bool closed=await WindowsDesktop.CloseProfileWindow(previous.CodexId);
            if(closed && Options.NativeHistory?.Includes(previous.CodexId)==true)closed=await WindowsDesktop.FinishBackgroundExit(previous.CodexId);
            if(!closed)message+=T(". Предыдущее окно ожидает закрытия.",". The previous window is waiting to close.");
        }
        return message;
    }
}
