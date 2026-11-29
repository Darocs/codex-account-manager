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
        Title="Codex Account Manager"; Width=910; Height=610; MinWidth=680; MinHeight=460;
        FontFamily=new FontFamily("Segoe UI"); FontSize=14; WindowStartupLocation=WindowStartupLocation.CenterScreen;
        SetResourceReference(BackgroundProperty,"Paper");
        var layout=new Grid(); Content=layout;
        layout.ColumnDefinitions.Add(new(){Width=new GridLength(195)});
        layout.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        var sidebar=new Border { Child=nav, Padding=new Thickness(16,26,9,16) }; sidebar.SetResourceReference(Border.BackgroundProperty,"Side");layout.Children.Add(sidebar);
        var right=new DockPanel { Margin=new Thickness(25,26,22,15) }; Grid.SetColumn(right,1); layout.Children.Add(right);
        status.Margin=new Thickness(0,10,0,0); DockPanel.SetDock(status,Dock.Bottom);right.Children.Add(status);
        right.Children.Add(new ScrollViewer {Content=page,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        var hwnd=new WindowInteropHelper(this).EnsureHandle();
        integration=new(HwndSource.FromHwnd(hwnd)!,Reveal); integration.Initialize();
        using var iconStream=Application.GetResourceStream(new Uri("pack://application:,,,/CodexAccountManager;component/manager.ico")).Stream;
        using var icon=new System.Drawing.Icon(iconStream);
        tray=new Forms.NotifyIcon { Icon=(System.Drawing.Icon)icon.Clone(), Text=Title, Visible=true };
        tray.DoubleClick+=(_,_)=>Reveal();
        Closing+=(_,args)=>{if(!quitting && Options.CloseToTray){args.Cancel=true;Hide();}else if(!quitting){quitting=true;Application.Current.Shutdown();}};
        SystemEvents.SessionSwitch+=OnSession;SystemEvents.UserPreferenceChanged+=OnAppearance;
        vm.PropertyChanged+=(_,e)=>{if(e.PropertyName==nameof(ShellViewModel.State))Render();};
        Render();
        try{integration.SetHotkey(Options.Hotkey);}catch{Error("HOTKEY_BUSY");}
    }
    private void OnSession(object sender,SessionSwitchEventArgs e)
    {
        if(e.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.ConsoleDisconnect or SessionSwitchReason.RemoteDisconnect)
            Dispatcher.InvokeAsync(LockArchive);
        if(e.Reason is SessionSwitchReason.ConsoleConnect or SessionSwitchReason.SessionUnlock or SessionSwitchReason.RemoteConnect)Dispatcher.InvokeAsync(Arrival);
    }
    private void Arrival()
    {
        if(Options.OpenOnArrival && vm.Current!=null && (DateTime.UtcNow-lastArrival).TotalSeconds>5){lastArrival=DateTime.UtcNow;Run(desktop.OpenAsync);}
    }
    private void OnAppearance(object sender,UserPreferenceChangedEventArgs e)=>Dispatcher.InvokeAsync(()=>{if(Options.Appearance.Theme=="System")Theme("System");});
    public void Start(bool login){if(!Options.StartHidden)Reveal();if(login)Arrival();}
    public void Reveal(){Show();WindowState=WindowState.Normal;Activate();}
    private void Navigate(int index){tab=index;status.Text="";Render();}
    private void Render()
    {
        Theme(Options.Appearance.Theme);
        nav.Children.Clear();var brand=Text("Codex",24);brand.FontWeight=FontWeights.Bold;nav.Children.Add(brand);
        var product=Text("Account Manager",14,"Quiet");product.Margin=new Thickness(0,0,0,28);nav.Children.Add(product);
        var tabs=new[]{T("Профили","Profiles"),T("Настройки","Settings"),T("Диагностика","Diagnostics"),T("История","History")};
        for(int i=0;i<tabs.Length;i++){int n=i;var b=Button(tabs[i],()=>Navigate(n),tab==i);b.HorizontalContentAlignment=HorizontalAlignment.Left;nav.Children.Add(b);}
        page.Children.Clear();Widgets.Title(page,tabs[tab]);
        if(tab==0)Profiles();else if(tab==1)Settings();else if(tab==2)Diagnostics();else History();
        Tray();
    }
    private void Profiles()
    {
        var actions=new WrapPanel { Margin=new Thickness(0,0,0,12) };
        actions.Children.Add(Button(T("Добавить аккаунт","Add account"),()=>Edit(null),true));
        actions.Children.Add(Button(T("Открыть Codex","Open Codex"),()=>Run(desktop.OpenAsync)));page.Children.Add(actions);
        if(vm.State.Profiles.Count==0) page.Children.Add(Card(Text(T("Добавьте свой текущий профиль Windows. Для второго аккаунта OpenAI выберите другого пользователя Windows.","Add your current Windows profile. For another OpenAI account choose a different Windows user."))));
        foreach(var p in vm.State.Profiles)
        {
            var row=new DockPanel();var av=Text(p.Avatar,18);av.Foreground=Brushes.White;av.HorizontalAlignment=HorizontalAlignment.Center;
            var badge=new Border {Background=Paint(p.Color),CornerRadius=new CornerRadius(14),Width=47,Height=47,Child=av,Margin=new Thickness(0,0,14,0)};
            DockPanel.SetDock(badge,Dock.Left);row.Children.Add(badge);
            var menu=Menu(p);var more=Button("⋯",()=>{menu.IsOpen=true;});more.ToolTip=T("Действия с профилем","Profile actions");menu.PlacementTarget=more;DockPanel.SetDock(more,Dock.Right);row.Children.Add(more);
            var change=Button(p.Sid==vm.CurrentSid?T("Открыть","Open"):T("Переключиться","Switch"),()=>Switch(p));DockPanel.SetDock(change,Dock.Right);row.Children.Add(change);
            var desc=new StackPanel{VerticalAlignment=VerticalAlignment.Center};var name=Text(p.Name,17);name.FontWeight=FontWeights.SemiBold;desc.Children.Add(name);
            desc.Children.Add(Text(p.Sid==vm.CurrentSid?T("Текущий пользователь Windows","Current Windows user"):T("Другой пользователь Windows","Other Windows user"),13,"Quiet"));
            desc.Children.Add(Text(T("Вход OpenAI проверяется в Codex","Check OpenAI sign-in in Codex"),12,"Quiet"));row.Children.Add(desc);
            var card=Card(row);card.ContextMenu=Menu(p);page.Children.Add(card);
        }
    }
    private ContextMenu Menu(Profile p)
    {
        var menu=new ContextMenu();
        void Item(string label,Action action){var i=new MenuItem{Header=label};i.Click+=(_,_)=>action();menu.Items.Add(i);}
        Item(T("Изменить профиль","Edit profile"),()=>Edit(p));
        Item(T("Проверить вход в Codex","Check sign-in in Codex"),()=>Switch(p));
        Item(T("Удалить из менеджера","Remove from manager"),()=>Run(()=>{
            if(Ask(T("Удалить карточку из менеджера? Проекты и данные Windows сохранятся.","Remove this profile from the manager? Projects and Windows data will be retained.")))vm.Remove(p);
            return Task.CompletedTask;
        }));return menu;
    }
    private void Switch(Profile p)=>Run(async()=>{
        bool current=p.Sid==vm.CurrentSid;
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
        if(Ask(T("Закрыть и заново открыть Codex? Активная задача может прерваться. Если окно останется открытым, перезапуск остановится.","Close and reopen Codex? An active task may be interrupted. If a window stays open the restart stops.")))await desktop.RestartAsync();
    });
    private void Tray()
    {
        var menu=new Forms.ContextMenuStrip();
        void Item(string label,Action action)=>menu.Items.Add(label,null,(_,_)=>Dispatcher.InvokeAsync(action));
        menu.Items.Add(T("Текущий профиль: ","Current profile: ")+(vm.Current?.Name??T("не добавлен","not added"))).Enabled=false;
        foreach(var p in vm.State.Profiles)Item((p.Sid==vm.CurrentSid?"✓  ":"")+p.Name,()=>Switch(p));
        menu.Items.Add(new Forms.ToolStripSeparator());
        Item(T("Добавить аккаунт","Add account"),()=>{Reveal();Edit(null);});Item(T("Открыть Codex","Open Codex"),()=>Run(desktop.OpenAsync));
        Item(T("Перезапустить Codex","Restart Codex"),Restart);Item(T("Настройки","Settings"),()=>{Reveal();Navigate(1);});
        Item(T("Выход","Exit"),Quit);
        var old=tray.ContextMenuStrip;tray.ContextMenuStrip=menu;
        if(old!=null)Dispatcher.BeginInvoke(old.Dispose,DispatcherPriority.ContextIdle);
    }
    private void Quit(){quitting=true;Application.Current.Shutdown();}
    private async void Run(Func<Task> operation)
    {
        if(busy)return;busy=true;
        try{await operation();}catch(Exception ex){Error(ex.Message);}finally{busy=false;}
    }
    private void Error(string raw, bool showDialog=true)
    {
        string message=raw switch{
            "DUPLICATE"=>T("Этот пользователь Windows уже добавлен.","This Windows user already exists."),
            "MISSING_CODEX"=>T("Установите Codex из Microsoft Store в этом сеансе.","Install Codex from Microsoft Store in this session."),
            "DRAFT_UNVERIFIED"=>T("Проверьте черновик в Codex. Менеджер не смог подтвердить перенос полного текста.","Check the draft in Codex. Transfer of the full text could not be verified."),
            "DRAFT_EDITOR_MISSING"=>T("Поле нового чата Codex не найдено. Откройте Desktop и повторите перенос.","The new Codex composer could not be found. Open Desktop and try again."),
            "DRAFT_OPEN_FAILED"=>T("Не удалось открыть черновик Codex. Проверьте, открывается ли приложение из меню «Пуск».","Could not open the Codex draft. Check that Codex opens from the Start menu."),
            "CLOSE_PENDING"=>T("Codex остаётся открыт. Завершите работу в самом Codex.","Codex is still running. Quit from Codex when ready."),
            "HOTKEY_BUSY"=>T("Сочетание клавиш уже занято.","The hotkey is already in use."),
            "USER_UNAVAILABLE"=>T("Пользователь Windows недоступен.","Windows user is unavailable."),
            "SHARED_HOME"=>T("Каталог Codex перенаправлен за пределы личного профиля или через ссылку. Проверьте настройки пользователя Windows.","Codex storage points outside the user profile or through a link. Check the Windows user's settings."),
            "SWITCH_UNAVAILABLE"=>T("Windows отклонила запрос смены пользователя.","Windows declined the switch request."),
            "LAUNCH_UNVERIFIED"=>T("Запуск Codex не подтверждён.","Codex launch could not be verified."),
            _=>T("Не удалось выполнить операцию. Проверьте доступ и выбранные параметры.","Operation failed. Check access and settings.")};
        if(Options.LogErrors){if(errors.Count==20)errors.Dequeue();errors.Enqueue(DateTime.UtcNow.ToString("u")+" "+message);}
        status.Text=message;
        if(showDialog)MessageBox.Show(message,Title,MessageBoxButton.OK,MessageBoxImage.Warning);
    }
    public void Dispose()
    {
        draftTransfer?.Cancel();
        archive?.Dispose();
        SystemEvents.SessionSwitch-=OnSession;SystemEvents.UserPreferenceChanged-=OnAppearance;integration.Dispose();
        tray.Visible=false;tray.ContextMenuStrip?.Dispose();tray.Icon?.Dispose();tray.Dispose();
    }
}
