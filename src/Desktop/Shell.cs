using System.Windows.Interop;
using System.Windows.Threading;
using static AccountManager.Desktop.Widgets;
namespace AccountManager.Desktop;

internal sealed partial class Shell : Window, IDisposable
{
    private readonly CatalogStore store;
    private readonly ShellViewModel vm;
    private readonly WindowsDesktop desktop;
    private readonly ProfileSwitcher switcher;
    private readonly Forms.NotifyIcon tray;
    private readonly Integration integration;
    private readonly StackPanel page=new(), nav=new();
    private readonly DockPanel footer=new(){LastChildFill=false};
    private readonly TextBlock status=Text("",13,"Quiet");
    private readonly Queue<string> errors=new();
    private bool busy,quitting;
    private int tab;
    private DateTime lastArrival;
    private string T(string ru,string en)=>vm.T(ru,en);
    private Preferences Options=>vm.State.Preferences;
    public Shell(CatalogStore store,Catalog state,WindowsDesktop desktop)
    {
        this.store=store; this.desktop=desktop;
        vm=new(store,state,desktop.CurrentSid); switcher=new(desktop); DataContext=vm;
        Application.Current.Resources.MergedDictionaries.Add(new ResourceDictionary { Source=new Uri("/CodexAccountManager;component/Styles.xaml",UriKind.Relative) });
        Theme(Options.Appearance.Theme);
        Title="Codex Account Manager"; Width=1000; Height=720; MinWidth=730; MinHeight=480;
        FontFamily=new FontFamily(new Uri("pack://application:,,,/CodexAccountManager;component/"),"./Fonts/#Inter"); FontSize=14; WindowStartupLocation=WindowStartupLocation.CenterScreen;
        SetResourceReference(BackgroundProperty,"Paper");
        BuildLayout();
        var hwnd=new WindowInteropHelper(this).EnsureHandle();
        integration=new(HwndSource.FromHwnd(hwnd)!,Reveal,CycleAccount); integration.Initialize();
        using var iconStream=Application.GetResourceStream(new Uri("pack://application:,,,/CodexAccountManager;component/manager.ico")).Stream;
        using var icon=new System.Drawing.Icon(iconStream);
        tray=new Forms.NotifyIcon { Icon=(System.Drawing.Icon)icon.Clone(), Text=Title, Visible=true };
        tray.DoubleClick+=(_,_)=>Reveal();
        Closing+=(_,args)=>{if(!quitting && Options.CloseToTray){args.Cancel=true;Hide();}else if(!quitting){quitting=true;Application.Current.Shutdown();}};
        SystemEvents.SessionSwitch+=OnSession;SystemEvents.UserPreferenceChanged+=OnAppearance;
        vm.PropertyChanged+=(_,e)=>{if(e.PropertyName==nameof(ShellViewModel.State))Render();};
        Activated+=(_,_)=>RefreshLogins();
        Render();
        focusTimer.Tick+=async (_,_)=>await TrackForeground();focusTimer.Start();
        try{integration.SetHotkey(Options.Hotkey,Options.SwitchHotkey);}catch{Error("HOTKEY_BUSY");}
    }
    private void OnSession(object sender,SessionSwitchEventArgs e)
    {
        if(e.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.ConsoleDisconnect or SessionSwitchReason.RemoteDisconnect)
            Dispatcher.InvokeAsync(LockArchive);
        if(e.Reason is SessionSwitchReason.ConsoleConnect or SessionSwitchReason.SessionUnlock or SessionSwitchReason.RemoteConnect)Dispatcher.InvokeAsync(Arrival);
    }
    private void Arrival()
    {
        if(Options.OpenOnArrival && vm.Current!=null && (DateTime.UtcNow-lastArrival).TotalSeconds>5){lastArrival=DateTime.UtcNow;Run(OpenSelected);}
    }
    private void OnAppearance(object sender,UserPreferenceChangedEventArgs e)=>Dispatcher.InvokeAsync(()=>{if((pendingPreferences??Options).Appearance.Theme=="System")Theme("System");});
    public void Start(bool login){if(!Options.StartHidden)Reveal();if(login)Arrival();}
    internal void ShortcutUnavailable()=>status.Text=T("Не удалось создать ярлык portable-версии. Проверьте папку рабочего стола и существующий ярлык.","Could not create the portable shortcut. Check desktop access and any existing shortcut.");
    public void Reveal(){Show();if(WindowState==WindowState.Minimized)WindowState=WindowState.Normal;Activate();}
    private void Navigate(int index){CancelTransferSelection();if(index is not (1 or 4) || tab is not (1 or 4))pendingPreferences=null;tab=index;status.Text="";Render();}
    private void Render()
    {
        Theme(Options.Appearance.Theme);
        nav.Children.Clear();footer.Children.Clear();UpdateCaption();
        string[] tabs=[T("Профили","Profiles"),T("Настройки","Settings"),T("Диагностика","Diagnostics"),T("История","History"),T("Другие настройки","More settings"),T("Перенос между устройствами","Transfer between devices")];
        foreach(var (index,icon) in new[]{(0,"User"),(3,"Journal"),(1,"Settings"),(2,"Pc")})nav.Children.Add(NavItem(index,tabs[index],icon));
        page.Children.Clear();
        var head=new DockPanel{Height=42,Margin=new Thickness(0,0,0,tab switch {0=>28,1=>20,4=>18,_=>24})};
        Button? action=tab switch{
            0=>Button(T("Добавить аккаунт","Add account"),()=>Edit(null),true),
            3 when archive!=null=>Button(T("Заблокировать","Lock"),LockArchive),
            2=>Button(T("Обновить","Refresh"),()=>Navigate(2)),
            4 or 5=>Button(T("Назад к настройкам","Back to settings"),()=>Navigate(1)),
            _=>null};
        if(action!=null){
            string caption=(string)action.Content;System.Windows.Automation.AutomationProperties.SetName(action,caption);
            if(tab==0)action.Content="＋  "+caption;
            if(tab is 4 or 5)action.Content=T("←  Настройки","←  Settings");
            action.Width=tab switch {0=>190,2=>137,3=>162,_=>148};action.Height=tab==0?42:38;action.Margin=new Thickness(0);
            DockPanel.SetDock(action,Dock.Right);head.Children.Add(action);
        }
        var heading=Text(tab==3 && archive!=null?T("Общая история","Shared history"):tabs[tab],31);heading.FontWeight=FontWeights.SemiBold;head.Children.Add(heading);page.Children.Add(head);
        if(tab==0)Profiles();else if(tab==1 || tab==4)Settings();else if(tab==2)Diagnostics();else if(tab==5)AddTransfer();else History();
        Tray();
    }
    private void Profiles()
    {
        if(vm.Current==null){
            var intro=new StackPanel();
            intro.Children.Add(Text(T("Подключите аккаунт Codex","Connect a Codex account"),19));
            intro.Children.Add(Text(T("Добавьте новый аккаунт или выберите основной вход Codex на этом компьютере.","Add a new account or select your existing Codex sign-in on this computer."),14,"Quiet"));
            var open=Button(T("Открыть Codex","Open Codex"),()=>Run(OpenSelected));open.HorizontalAlignment=HorizontalAlignment.Left;intro.Children.Add(open);page.Children.Add(Card(intro));
        }
        loginLabels.Clear();
        bool others=false;
        foreach(var profile in vm.State.Profiles.OrderByDescending(p=>p==vm.Current)){
            bool current=profile==vm.Current;
            if(!current && !others){
                var label=Text(T("Другие профили","Other profiles"),19);label.FontWeight=FontWeights.SemiBold;
                label.Margin=new Thickness(0,vm.Current==null?12:39,0,18);page.Children.Add(label);others=true;
            }
            var row=new DockPanel();
            var badge=Badge(profile.Avatar,profile.Color,current?65:44);
            bool green=profile.Color.Equals("#28634F",StringComparison.OrdinalIgnoreCase) || profile.Color.Equals("#176D4F",StringComparison.OrdinalIgnoreCase);
            if(green){badge.SetResourceReference(Border.BackgroundProperty,"Selected");if(badge.Child is TextBlock letter)letter.SetResourceReference(TextBlock.ForegroundProperty,"Accent");}
            else if(profile.Color.ToUpperInvariant() is "#3B6296" or "#345C96" or "#81599A" or "#8652A1"){
                bool blue=profile.Color.ToUpperInvariant() is "#3B6296" or "#345C96";
                badge.SetResourceReference(Border.BackgroundProperty,blue?"BadgeBlue":"BadgePurple");
                if(badge.Child is TextBlock letter)letter.SetResourceReference(TextBlock.ForegroundProperty,"Ink");
            }
            badge.Margin=new Thickness(0,0,current?18:17,0);DockPanel.SetDock(badge,Dock.Left);row.Children.Add(badge);
            var menu=Menu(profile);
            if(!current){
                var more=Button("⋯",()=>menu.IsOpen=true);more.ToolTip=T("Действия с профилем","Profile actions");menu.PlacementTarget=more;
                more.Background=Brushes.Transparent;more.BorderThickness=new Thickness(0);more.Padding=new Thickness(0);more.Margin=new Thickness(4,0,0,0);more.Width=31;
                DockPanel.SetDock(more,Dock.Right);row.Children.Add(more);
            }
            var change=Button(current?T("Открыть Codex","Open Codex"):T("Переключиться","Switch"),()=>Switch(profile));
            change.Width=current?151:143;change.Height=current?40:38;change.Margin=new Thickness(0);change.VerticalAlignment=VerticalAlignment.Center;
            DockPanel.SetDock(change,Dock.Right);row.Children.Add(change);
            var desc=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
            if(current)desc.Children.Add(Text(T("Выбранный профиль Codex","Selected Codex profile"),12,"Quiet"));
            var title=Text(profile.Name,current?27:16);title.FontWeight=FontWeights.SemiBold;title.Margin=new Thickness(0,current?7:0,0,current?8:3);desc.Children.Add(title);
            desc.Children.Add(ProfileLogin(profile,current?14:12));row.Children.Add(desc);
            var card=Card(row);card.Height=current?149:72;card.Padding=current?new Thickness(21,0,25,0):new Thickness(14,0,14,0);card.CornerRadius=new CornerRadius(current?14:10);
            card.Margin=new Thickness(0,0,0,current?0:10);card.ContextMenu=menu;
            if(current){card.SetResourceReference(Border.BackgroundProperty,"Hero");card.SetResourceReference(Border.BorderBrushProperty,"HeroLine");}
            page.Children.Add(card);
        }
        if(vm.State.Profiles.Count>0){
            var check=Button(T("Проверить аккаунты","Check accounts"),()=>RefreshLogins(true));check.HorizontalAlignment=HorizontalAlignment.Left;check.Margin=new Thickness(0,22,0,0);page.Children.Add(check);
            RefreshLogins();
        }
    }
    private ContextMenu Menu(Profile p)
    {
        var menu=new ContextMenu();
        void Item(string label,Action action){var i=new MenuItem{Header=label};i.Click+=(_,_)=>action();menu.Items.Add(i);}
        Item(T("Изменить профиль","Edit profile"),()=>Edit(p));
        if(p.Sid==vm.CurrentSid)Item(T("Проверить вход в Codex","Check sign-in in Codex"),()=>{_=CheckLogin(p,true);});
        Item(T("Удалить из менеджера","Remove from manager"),()=>Run(()=>{
            if(Ask(T("Удалить карточку из менеджера? Проекты и данные Windows сохранятся.","Remove this profile from the manager? Projects and Windows data will be retained.")))vm.Remove(p);
            return Task.CompletedTask;
        }));return menu;
    }
    private void CycleAccount()
    {
        if(busy || !IsEnabled || OwnedWindows.Cast<Window>().Any(w=>w.IsVisible))return;
        if(vm.NextLocal() is {} next)Switch(next);
        else tray.ShowBalloonTip(2000,Title,T("Добавьте второй аккаунт Codex в этом сеансе Windows.","Add a second Codex account in this Windows session."),Forms.ToolTipIcon.Info);
    }
    private bool launchQueued;
    internal async void LaunchSelected(){
        if(launchQueued)return;
        launchQueued=true;
        try{
            while(busy && !closing.IsCancellationRequested)await Task.Delay(150,closing.Token);
            if(!closing.IsCancellationRequested)Run(OpenSelected);
        }catch(OperationCanceledException) when(closing.IsCancellationRequested){}
        finally{launchQueued=false;}
    }
    private async Task OpenSelected(){
        var p=vm.Current;
        bool open=await Task.Run(()=>WindowsDesktop.ProfileWindowOpen(p?.CodexId),closing.Token);
        string sync=p==null || open?"":await SyncBeforeSwitch(p);
        await desktop.OpenAccountAsync(p?.CodexId,closing.Token);
        if(p!=null)status.Text=await SelectOpened(p,p)+sync;
    }
    private void Switch(Profile p)=>Run(async()=>{
        bool current=p.Sid==vm.CurrentSid;
        if(current){
            var previous=vm.Current;
            string sync=await SyncBeforeSwitch(p);
            await desktop.OpenAccountAsync(p.CodexId,closing.Token);
            status.Text=await SelectOpened(p,previous)+sync;return;
        }
        if(!current && (Options.ConfirmSwitch || Options.WarnTasks))
        {
            string user=new System.Security.Principal.SecurityIdentifier(p.Sid).Translate(typeof(System.Security.Principal.NTAccount)).Value;
            string msg=T("Windows заблокирует этот экран. Выберите пользователя ","Windows will lock this screen. Choose user ")+user+" ("+p.Name+").";
            if(Options.WarnTasks)msg+="\n\n"+T("Приложения остаются в сеансе. Состояние задач Codex неизвестно.","Applications stay in this session. Codex task activity is unknown.");
            if(!Ask(msg))return;
        }
        var result=await switcher.SwitchAsync(p,current);
        status.Text=result==Transition.AwaitingWindowsSignIn?T("Переход запрошен. Вход подтверждает Windows.","Switch requested. Windows confirms sign-in."):T("Codex открыт в текущем сеансе Windows.","Codex is open in this Windows session.");
    });
    private bool Ask(string value)=>MessageBox.Show(value,Title,MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes;
    private void Restart()=>Run(async()=>{
        if(Ask(T("Закрыть и заново открыть Codex? Активная задача может прерваться. Если окно останется открытым, перезапуск остановится.","Close and reopen Codex? An active task may be interrupted. If a window stays open the restart stops.")))await desktop.RestartAccountAsync(vm.Current?.CodexId);
    });
    private void Tray()
    {
        string tooltip=Title+(vm.Current==null?"":" · "+vm.Current.Name);
        tray.Text=tooltip[..Math.Min(63,tooltip.Length)];
        var menu=new Forms.ContextMenuStrip();
        void Item(string label,Action action)=>menu.Items.Add(label,null,(_,_)=>Dispatcher.InvokeAsync(action));
        menu.Items.Add(T("Выбранный профиль: ","Selected profile: ")+(vm.Current?.Name??T("не добавлен","not added"))).Enabled=false;
        trayProfiles.Clear();
        foreach(var p in vm.State.Profiles){
            var item=menu.Items.Add(TrayProfile(p),null,(_,_)=>Dispatcher.InvokeAsync(()=>Switch(p)));
            if(p.Sid==vm.CurrentSid)trayProfiles[p.CodexId??Guid.Empty]=item;
        }
        menu.Opening+=(_,_)=>{RefreshLogins();_=RefreshOpenWindows();};
        if(archive!=null){
            var next=new Forms.ToolStripMenuItem(T("Продолжить чат в…","Continue chat in…"));
            next.DropDownOpening+=(_,_)=>{
                next.DropDownItems.Clear();
                var shared=archive;
                if(shared==null)return;
                try{
                    var entries=shared.Read();
                    var entry=entries.FirstOrDefault(e=>e.Id==selectedEntry)??entries.LastOrDefault();
                    if(entry==null){next.DropDownItems.Add(T("Архив пуст","Archive is empty")).Enabled=false;return;}
                    next.DropDownItems.Add(entry.Title.Replace("&","&&")).Enabled=false;
                    foreach(var target in vm.State.Profiles.Where(p=>p.Sid==vm.CurrentSid))
                        next.DropDownItems.Add(target.Name.Replace("&","&&"),null,(_,_)=>Dispatcher.InvokeAsync(()=>Run(()=>ContinueEntry(shared,entry,target))));
                    if(!vm.State.Profiles.Any(p=>p.Sid==vm.CurrentSid))
                        next.DropDownItems.Add(T("Основной Codex","Default Codex"),null,(_,_)=>Dispatcher.InvokeAsync(()=>Run(()=>ContinueEntry(shared,entry,null))));
                }catch(Exception ex) when(ex is IOException or InvalidDataException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException or JsonException){
                    next.DropDownItems.Add(T("Архив недоступен","Archive unavailable")).Enabled=false;
                }
            };
            next.DropDownItems.Add("…");menu.Items.Add(next);
        }
        menu.Items.Add(new Forms.ToolStripSeparator());
        Item(T("Добавить аккаунт","Add account"),()=>{Reveal();Edit(null);});Item(T("Открыть ChatGPT","Open ChatGPT")+(vm.Current==null?"":" · "+vm.Current.Name.Replace("&","&&")),LaunchSelected);
        Item(T("Перезапустить Codex","Restart Codex"),Restart);Item(T("Настройки","Settings"),()=>{Reveal();Navigate(1);});
        Item(T("Выход","Exit"),Quit);
        var old=tray.ContextMenuStrip;tray.ContextMenuStrip=menu;
        if(old!=null)Dispatcher.BeginInvoke(old.Dispose,DispatcherPriority.ContextIdle);
    }
    private void Quit(){quitting=true;Application.Current.Shutdown();}
    private async void Run(Func<Task> operation)
    {
        if(busy)return;busy=true;
        try{await operation();}catch(OperationCanceledException) when(closing.IsCancellationRequested){}catch(Exception ex){Error(ex.Message,ex.Message!="PROFILE_IN_BACKGROUND");}finally{busy=false;}
    }
    private void Error(string raw, bool showDialog=true)
    {
        string message=raw switch{
            "HISTORY_ACCOUNT"=>T("Проверьте вход в два разных аккаунта ChatGPT. Если логин изменился, выберите пару заново.","Check both distinct ChatGPT sign-ins. Select the pair again if a login changed."),
            "DUPLICATE"=>T("Этот пользователь Windows уже добавлен.","This Windows user already exists."),
            "MISSING_CODEX"=>T("Установите Codex из Microsoft Store в этом сеансе.","Install Codex from Microsoft Store in this session."),
            "DRAFT_UNVERIFIED"=>T("Проверьте черновик в Codex. Менеджер не смог подтвердить перенос полного текста.","Check the draft in Codex. Transfer of the full text could not be verified."),
            "DRAFT_EDITOR_MISSING"=>T("В выбранном окне Codex не появилось поле чата. Завершите вход в этот аккаунт и повторите перенос.","The new Codex composer could not be found. Open Desktop and try again."),
            "DRAFT_OPEN_FAILED"=>T("Не удалось открыть черновик Codex. Проверьте, открывается ли приложение из меню «Пуск».","Could not open the Codex draft. Check that Codex opens from the Start menu."),
            "CLOSE_PENDING"=>T("Codex остаётся открыт. Завершите работу в самом Codex.","Codex is still running. Quit from Codex when ready."),
            "HOTKEY_DUPLICATE"=>T("Выберите разные сочетания для открытия CAM и смены аккаунта.","Choose different shortcuts for opening CAM and switching accounts."),
            "HOTKEY_BUSY"=>T("Сочетание клавиш уже занято.","The hotkey is already in use."),
            "USER_UNAVAILABLE"=>T("Пользователь Windows недоступен.","Windows user is unavailable."),
            "SHARED_HOME"=>T("Каталог Codex перенаправлен за пределы личного профиля или через ссылку. Проверьте настройки пользователя Windows.","Codex storage points outside the user profile or through a link. Check the Windows user's settings."),
            "SWITCH_UNAVAILABLE"=>T("Windows отклонила запрос смены пользователя.","Windows declined the switch request."),
            "RULES_CHANGED"=>T("Правила изменились во время сохранения. Откройте редактор снова.","Instructions changed during save. Reopen the editor."),
            "RULES_SIZE"=>T("Файл глобальных инструкций превышает 32 КиБ. Сократите текст.","Global instructions exceed 32 KiB. Shorten the text."),
            "PROFILE_IN_BACKGROUND"=>T("Окно профиля открыто в фоне. Выберите его на панели задач.","The profile window is open in the background. Select it on the taskbar."),
            "PROFILE_LAUNCH"=>T("Не удалось открыть отдельное окно этого аккаунта в установленном Codex Desktop.","Could not open a separate window for this account in the installed Codex Desktop."),
            "LAUNCH_UNVERIFIED"=>T("Запуск Codex не подтверждён.","Codex launch could not be verified."),
            _=>T("Не удалось выполнить операцию. Проверьте доступ и выбранные параметры.","Operation failed. Check access and settings.")};
        if(Options.LogErrors){if(errors.Count==20)errors.Dequeue();errors.Enqueue(DateTime.UtcNow.ToString("u")+" "+message);}
        status.Text=message;
        if(showDialog)MessageBox.Show(message,Title,MessageBoxButton.OK,MessageBoxImage.Warning);
    }
    public void Dispose()
    {
        focusTimer.Stop();CancelTransferSelection();closing.Cancel();draftTransfer?.Cancel();
        archive?.Dispose();
        SystemEvents.SessionSwitch-=OnSession;SystemEvents.UserPreferenceChanged-=OnAppearance;integration.Dispose();
        tray.Visible=false;tray.ContextMenuStrip?.Dispose();tray.Icon?.Dispose();tray.Dispose();
    }
}
