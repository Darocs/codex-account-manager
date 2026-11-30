using System.Windows.Input;
using static AccountManager.Desktop.Widgets;
namespace AccountManager.Desktop;

internal sealed partial class Shell
{
    private Preferences? pendingPreferences;
    private readonly HashSet<string> unfinishedShortcuts=new();
    private StackPanel Group(string name,double minHeight=0)
    {
        var group=new StackPanel();var card=Card(group);card.Padding=new Thickness(17,12,17,10);card.MinHeight=minHeight;card.Margin=new Thickness(0,0,0,15);card.CornerRadius=new CornerRadius(12);page.Children.Add(card);
        var title=Text(name,17);title.FontWeight=FontWeights.SemiBold;title.Margin=new Thickness(0,0,0,3);group.Children.Add(title);return group;
    }
    private WrapPanel CompactCard(string title,string detail,out TextBlock note)
    {
        var row=new DockPanel();var commands=new WrapPanel{VerticalAlignment=VerticalAlignment.Center};
        DockPanel.SetDock(commands,Dock.Right);row.Children.Add(commands);
        var left=new StackPanel{VerticalAlignment=VerticalAlignment.Center};var heading=Text(title,16);heading.FontWeight=FontWeights.SemiBold;left.Children.Add(heading);
        note=Text(detail,12,"Quiet");note.Margin=new Thickness(0,6,10,0);left.Children.Add(note);row.Children.Add(left);
        var card=Card(row);card.MinHeight=75;card.Padding=new Thickness(17,10,20,10);card.Margin=new Thickness(0,0,0,14);page.Children.Add(card);return commands;
    }
    private static void SettingRow(Panel panel,string label,FrameworkElement control,double height=38)
    {
        var row=new DockPanel{MinHeight=height};control.VerticalAlignment=VerticalAlignment.Center;
        DockPanel.SetDock(control,Dock.Right);row.Children.Add(control);row.Children.Add(Text(label));panel.Children.Add(row);
    }
    private void AddShortcut(Panel input,string title,string value,string first,string second,Action<string> set)
    {
        string[] choices=[T("Отключено","Off"),first,second,T("Своё сочетание…","Custom shortcut…")];
        string[] values=["Off",first.Replace(" ",""),second.Replace(" ","")];
        int mode=Array.IndexOf(values,value);if(mode<0)mode=3;
        var selector=Choices(choices,choices[mode]);System.Windows.Automation.AutomationProperties.SetName(selector,title);selector.Width=207;selector.Height=33;selector.HorizontalContentAlignment=HorizontalAlignment.Center;selector.Margin=new Thickness(0,0,4,0);
        var shortcutBox=new Grid();shortcutBox.Children.Add(selector);SettingRow(input,title,shortcutBox,51);
        var capture=new Button{Content=value,Visibility=mode==3?Visibility.Visible:Visibility.Collapsed};
        capture.Width=171;capture.Height=31;capture.Margin=new Thickness(1,0,0,0);capture.HorizontalAlignment=HorizontalAlignment.Left;capture.Padding=new Thickness(3,0,3,0);capture.BorderThickness=new Thickness(0);capture.ContextMenu=new ContextMenu();
        var reset=new MenuItem{Header=T("Выбрать из списка","Choose from list")};reset.Click+=(_,_)=>{capture.Visibility=Visibility.Collapsed;selector.IsDropDownOpen=true;};capture.ContextMenu.Items.Add(reset);
        shortcutBox.Children.Add(capture);
        string hint=T("Нажмите сочетание…","Press shortcut…");
        capture.ToolTip=hint;capture.Click+=(_,_)=>{capture.Content=hint;capture.Focus();};
        capture.PreviewKeyDown+=(_,e)=>{
            var k=e.Key==Key.System?e.SystemKey:e.Key;if(k==Key.Tab)return;
            if(k==Key.Escape){selector.SelectedIndex=0;capture.Visibility=Visibility.Collapsed;selector.IsDropDownOpen=true;e.Handled=true;return;}
            e.Handled=true;int vk=KeyInterop.VirtualKeyFromKey(k);
            var mods=Keyboard.Modifiers;var parts=new List<string>();
            foreach(var (flag,label) in new[]{(ModifierKeys.Control,"Ctrl"),(ModifierKeys.Alt,"Alt"),(ModifierKeys.Shift,"Shift"),(ModifierKeys.Windows,"Win")})if(mods.HasFlag(flag))parts.Add(label);
            parts.Add(vk is >=112 and <=135?"F"+(vk-111):vk is >=65 and <=90 or >=48 and <=57?((char)vk).ToString():"");
            string next=string.Join("+",parts);
            if(ManagerHotkey.TryParse(next,out var parsed)){set(next);capture.Content=next;unfinishedShortcuts.Remove(title);}
        };
        selector.SelectionChanged+=(_,_)=>{
            int i=selector.SelectedIndex;if(i==3)unfinishedShortcuts.Add(title);else unfinishedShortcuts.Remove(title);capture.Visibility=i==3?Visibility.Visible:Visibility.Collapsed;
            if(i==3){capture.Content=hint;capture.Focus();}else if(i>=0)set(values[i]);
        };
    }
    private void Settings()
    {
        var draft=pendingPreferences??=Options;
        unfinishedShortcuts.Clear();
        void Toggle(Panel parent,string ru,string en,bool value,Func<Preferences,bool,Preferences> set)
        {
            var c=new CheckBox{Content=T(ru,en),IsChecked=value,Height=33,Margin=new Thickness(0,0,5,0)};parent.Children.Add(c);
            c.Click+=(_,_)=>pendingPreferences=set(pendingPreferences??Options,c.IsChecked==true);
        }
        if(tab==1)
        {
            var look=Group(T("Оформление","Appearance"),145);
            string[] themes=[T("Системная","System"),T("Светлая","Light"),T("Тёмная","Dark")];
            string[] keys=["System","Light","Dark"];
            var themeButtons=new WrapPanel();
            void Themes(){
                themeButtons.Children.Clear();
                for(int i=0;i<keys.Length;i++){int index=i;var current=pendingPreferences??Options;
                    var b=Segment(themes[i],()=>{var p=pendingPreferences??Options;pendingPreferences=p with {Appearance=p.Appearance with {Theme=keys[index]}};Theme(keys[index]);Themes();},current.Appearance.Theme==keys[i]);b.Width=106;b.Height=33;b.Margin=new Thickness(0,0,6,0);themeButtons.Children.Add(b);}
            }
            Themes();themeButtons.Margin=new Thickness(0,0,15,0);SettingRow(look,T("Тема","Theme"),themeButtons,52);look.Children.Add(Divider());
            var lang=Choices(["Русский","English"],draft.Appearance.Language=="ru"?"Русский":"English");
            lang.Width=159;lang.Height=32;lang.HorizontalContentAlignment=HorizontalAlignment.Center;lang.Margin=new Thickness(0,5,5,0);lang.SelectionChanged+=(_,_)=>{var p=pendingPreferences??Options;pendingPreferences=p with {Appearance=p.Appearance with {Language=lang.SelectedIndex==0?"ru":"en"}};};
            SettingRow(look,T("Язык","Language"),lang);
            var startup=Group(T("Запуск и трей","Startup and tray"),151);
            Toggle(startup,"Запускать менеджер при входе в Windows","Start manager at Windows sign-in",draft.StartWithWindows,(p,v)=>p with {StartWithWindows=v});
            Toggle(startup,"Запускать свёрнутым","Start minimized",draft.StartHidden,(p,v)=>p with {StartHidden=v});
            Toggle(startup,"Закрывать окно в трей","Close window to tray",draft.CloseToTray,(p,v)=>p with {CloseToTray=v});
            var profile=Group(T("Смена профиля","Profile switching"),148);
            Toggle(profile,"Закрывать предыдущее окно Codex","Close the previous Codex window",draft.ClosePreviousCodex,(p,v)=>p with {ClosePreviousCodex=v});
            Toggle(profile,"Открывать Codex при входе в профиль","Open Codex on sign-in or unlock",draft.OpenOnArrival,(p,v)=>p with {OpenOnArrival=v});
            Toggle(profile,"Подтверждать смену пользователя","Confirm user switching",draft.ConfirmSwitch,(p,v)=>p with {ConfirmSwitch=v});
            Toggle(profile,"Напоминать о выполняемых задачах","Show task reminder",draft.WarnTasks,(p,v)=>p with {WarnTasks=v});
        }
        else
        {
            var input=Group(T("Управление","Controls"),133);
            AddShortcut(input,T("Сочетание для открытия менеджера","Shortcut to open manager"),draft.Hotkey,"Ctrl + Alt + A","Ctrl + Alt + M",
                v=>pendingPreferences=(pendingPreferences??Options) with {Hotkey=v});
            AddShortcut(input,T("Следующий аккаунт Codex","Next Codex account"),draft.SwitchHotkey,"Ctrl + Alt + N","Ctrl + Shift + F8",
                v=>pendingPreferences=(pendingPreferences??Options) with {SwitchHotkey=v});
            Toggle(input,"Журнал ошибок на время сеанса","Keep a session error log",draft.LogErrors,(p,v)=>p with {LogErrors=v});
            ((CheckBox)input.Children[input.Children.Count-1]).ToolTip=T("До 20 сообщений. Журнал очищается при выходе.","Up to 20 messages, cleared at exit.");
            var backup=Group(T("Профили и настройки","Profiles and preferences"),159);
            var b=Button(T("Восстановить карточки и настройки","Restore profiles and preferences"),()=>Run(()=>{
                if(Ask(T("Вернуть карточки и настройки перед последним сохранением?","Restore profiles and settings from before the last save?"))){var previous=store.ReadBackup();pendingPreferences=null;ApplySettings(previous);}
                return Task.CompletedTask;
            }));b.IsEnabled=store.HasBackup;b.HorizontalAlignment=HorizontalAlignment.Left;b.ToolTip=T("Копия перед последним сохранением каталога менеджера.","Backup from before the catalog was last saved.");b.Width=289;b.Height=33;b.Margin=new Thickness(0,0,18,0);
            var restoreRow=new DockPanel{Height=55};restoreRow.Children.Add(b);restoreRow.Children.Add(Text(T("Из копии перед последним сохранением","From the previous save"),12,"Quiet"));backup.Children.Add(restoreRow);
            var files=new WrapPanel();backup.Children.Add(files);
            files.Children.Add(Button(T("Экспорт темы и языка","Export theme and language"),()=>AppearanceFile(true)));
            files.Children.Add(Button(T("Импорт темы и языка","Import theme and language"),()=>AppearanceFile(false)));
            foreach(Button choice in files.Children){choice.Width=194;choice.Height=33;choice.Margin=new Thickness(0,6,11,0);}
            var project=CompactCard(T("Настройки проекта Codex","Codex project settings"),T("Создаёт .codex/config.toml в Git-проекте","Creates .codex/config.toml in a Git project"),out _);
            var level=Button(T("Задать уровень рассуждения…","Set reasoning effort…"),SharedConfig);level.Width=266;level.Height=33;level.Margin=new Thickness(0);project.Children.Add(level);
        }
        if(tab==4)AddUpdates();
        var bar=new Grid();bar.ColumnDefinitions.Add(new(){Width=new GridLength(247,GridUnitType.Star)});bar.ColumnDefinitions.Add(new(){Width=new GridLength(290,GridUnitType.Star)});bar.ColumnDefinitions.Add(new(){Width=new GridLength(198,GridUnitType.Star)});
        footer.LastChildFill=true;footer.Children.Add(bar);
        if(tab==1){
            var more=Button(T("Другие настройки","More settings"),()=>Navigate(4));more.Content=T("Другие настройки  →","More settings  →");System.Windows.Automation.AutomationProperties.SetName(more,T("Другие настройки","More settings"));more.Margin=new Thickness(0);bar.Children.Add(more);
            var transfer=Button(T("Перенос между устройствами","Transfer between devices"),()=>Navigate(5));transfer.Margin=new Thickness(10,0,8,0);Grid.SetColumn(transfer,1);bar.Children.Add(transfer);
        }
        var save=Button(T("Сохранить настройки","Save settings"),()=>Run(()=>{
            if(unfinishedShortcuts.Count!=0){status.Text=T("Сначала нажмите своё сочетание клавиш.","Press your custom shortcut first.");return Task.CompletedTask;}
            var p=(pendingPreferences??Options) with {SelectedCodexId=Options.SelectedCodexId,NativeHistory=Options.NativeHistory,HistoryPath=Options.HistoryPath};
            ApplySettings(vm.State with {Preferences=p});pendingPreferences=p;status.Text=T("Настройки сохранены.","Settings saved.");return Task.CompletedTask;
        }),true);save.Height=40;save.Margin=new Thickness(15,0,0,0);Grid.SetColumn(save,2);bar.Children.Add(save);
    }
}
