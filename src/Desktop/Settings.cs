using System.Windows.Input;
using static AccountManager.Desktop.Widgets;
namespace AccountManager.Desktop;

internal sealed partial class Shell
{
    private Preferences? pendingPreferences;
    private bool waitingForHotkey;
    private StackPanel Group(string name)
    {
        var group=new StackPanel();var card=Card(group);card.Padding=new Thickness(17,10,17,10);card.Margin=new Thickness(0,0,0,12);page.Children.Add(card);
        var title=Text(name,17);title.FontWeight=FontWeights.SemiBold;title.Margin=new Thickness(0,0,0,3);group.Children.Add(title);return group;
    }
    private static void SettingRow(Panel panel,string label,FrameworkElement control)
    {
        var row=new DockPanel{Margin=new Thickness(0,3,0,3)};
        DockPanel.SetDock(control,Dock.Right);row.Children.Add(control);row.Children.Add(Text(label));panel.Children.Add(row);
    }
    private void Settings()
    {
        var draft=pendingPreferences??=Options;
        waitingForHotkey=false;
        void Toggle(Panel parent,string ru,string en,bool value,Func<Preferences,bool,Preferences> set)
        {
            var c=new CheckBox{Content=T(ru,en),IsChecked=value};parent.Children.Add(c);
            c.Click+=(_,_)=>pendingPreferences=set(pendingPreferences??Options,c.IsChecked==true);
        }
        if(tab==1)
        {
            var look=Group(T("Оформление","Appearance"));
            string[] themes=[T("Системная","System"),T("Светлая","Light"),T("Тёмная","Dark")];
            string[] keys=["System","Light","Dark"];
            var themeButtons=new WrapPanel();
            void Themes(){
                themeButtons.Children.Clear();
                for(int i=0;i<keys.Length;i++){int index=i;var current=pendingPreferences??Options;
                    themeButtons.Children.Add(Button(themes[i],()=>{var p=pendingPreferences??Options;pendingPreferences=p with {Appearance=p.Appearance with {Theme=keys[index]}};Themes();},current.Appearance.Theme==keys[i]));}
            }
            Themes();SettingRow(look,T("Тема","Theme"),themeButtons);
            var lang=Choices(["Русский","English"],draft.Appearance.Language=="ru"?"Русский":"English");
            lang.SelectionChanged+=(_,_)=>{var p=pendingPreferences??Options;pendingPreferences=p with {Appearance=p.Appearance with {Language=lang.SelectedIndex==0?"ru":"en"}};};
            SettingRow(look,T("Язык","Language"),lang);
            var startup=Group(T("Запуск и трей","Startup and tray"));
            Toggle(startup,"Запускать менеджер при входе в Windows","Start manager at Windows sign-in",draft.StartWithWindows,(p,v)=>p with {StartWithWindows=v});
            Toggle(startup,"Запускать свёрнутым","Start minimized",draft.StartHidden,(p,v)=>p with {StartHidden=v});
            Toggle(startup,"Закрывать окно в трей","Close window to tray",draft.CloseToTray,(p,v)=>p with {CloseToTray=v});
            var profile=Group(T("Смена профиля","Profile switching"));
            Toggle(profile,"Открывать Codex при входе или разблокировке профиля","Open Codex on sign-in or unlock",draft.OpenOnArrival,(p,v)=>p with {OpenOnArrival=v});
            Toggle(profile,"Подтверждать смену пользователя","Confirm user switching",draft.ConfirmSwitch,(p,v)=>p with {ConfirmSwitch=v});
            Toggle(profile,"Напоминать о выполняемых задачах","Show task reminder",draft.WarnTasks,(p,v)=>p with {WarnTasks=v});
        }
        else
        {
            var input=Group(T("Управление","Controls"));
            string[] choices=[T("Отключено","Off"),"Ctrl+Alt+A","Ctrl+Alt+M",T("Своё сочетание…","Custom shortcut…")];
            int mode=draft.Hotkey switch {"Off"=>0,"Ctrl+Alt+A"=>1,"Ctrl+Alt+M"=>2,_=>3};
            var selector=Choices(choices,choices[mode]);SettingRow(input,T("Сочетание для открытия менеджера","Shortcut to open manager"),selector);
            var capture=new Button{Content=draft.Hotkey,Visibility=mode==3?Visibility.Visible:Visibility.Collapsed};
            input.Children.Add(capture);
            string hint=T("Нажмите Ctrl, Alt или Win вместе с буквой, цифрой или F1–F24","Press Ctrl, Alt or Win with a letter, digit or F1–F24");
            capture.ToolTip=hint;capture.Click+=(_,_)=>{capture.Content=hint;capture.Focus();};
            capture.PreviewKeyDown+=(_,e)=>{
                var k=e.Key==Key.System?e.SystemKey:e.Key;if(k==Key.Tab)return;
                if(k==Key.Escape){capture.Content=(pendingPreferences??Options).Hotkey;e.Handled=true;return;}
                e.Handled=true;int vk=KeyInterop.VirtualKeyFromKey(k);
                var mods=Keyboard.Modifiers;var parts=new List<string>();
                foreach(var (flag,label) in new[]{(ModifierKeys.Control,"Ctrl"),(ModifierKeys.Alt,"Alt"),(ModifierKeys.Shift,"Shift"),(ModifierKeys.Windows,"Win")})if(mods.HasFlag(flag))parts.Add(label);
                parts.Add(vk is >=112 and <=135?"F"+(vk-111):vk is >=65 and <=90 or >=48 and <=57?((char)vk).ToString():"");
                string next=string.Join("+",parts);
                if(ManagerHotkey.TryParse(next,out var parsed)){pendingPreferences=(pendingPreferences??Options) with {Hotkey=next};capture.Content=next;waitingForHotkey=false;}
            };
            selector.SelectionChanged+=(_,_)=>{
                int i=selector.SelectedIndex;waitingForHotkey=i==3;capture.Visibility=i==3?Visibility.Visible:Visibility.Collapsed;
                if(i==3){capture.Content=hint;capture.Focus();}else pendingPreferences=(pendingPreferences??Options) with {Hotkey=i==0?"Off":choices[i]};
            };
            Toggle(input,"Журнал ошибок на время сеанса","Keep a session error log",draft.LogErrors,(p,v)=>p with {LogErrors=v});
            input.Children.Add(Text(T("До 20 сообщений для диагностики. Журнал очищается при выходе.","Up to 20 diagnostic messages. The log clears when the manager exits."),12,"Quiet"));
            var backup=Group(T("Профили и настройки","Profiles and preferences"));
            var b=Button(T("Восстановить карточки и настройки","Restore profiles and preferences"),()=>Run(()=>{
                if(Ask(T("Вернуть карточки и настройки перед последним сохранением?","Restore profiles and settings from before the last save?"))){var previous=store.ReadBackup();pendingPreferences=null;ApplySettings(previous);}
                return Task.CompletedTask;
            }));b.IsEnabled=store.HasBackup;b.HorizontalAlignment=HorizontalAlignment.Left;b.ToolTip=T("Копия перед последним сохранением каталога менеджера.","Backup from before the catalog was last saved.");backup.Children.Add(b);
            var files=new WrapPanel();backup.Children.Add(files);
            files.Children.Add(Button(T("Экспорт темы и языка","Export theme and language"),()=>AppearanceFile(true)));
            files.Children.Add(Button(T("Импорт темы и языка","Import theme and language"),()=>AppearanceFile(false)));
            var project=Group(T("Настройки проекта Codex","Codex project settings"));
            SettingRow(project,T("Создаёт .codex/config.toml в Git-проекте","Creates .codex/config.toml in a Git project"),Button(T("Задать уровень рассуждения…","Set reasoning effort…"),SharedConfig));
        }
        if(tab==4)AddUpdates();
        var actions=new WrapPanel();DockPanel.SetDock(actions,Dock.Left);footer.Children.Add(actions);
        if(tab==1)actions.Children.Add(Button(T("Другие настройки","More settings"),()=>Navigate(4)));
        if(tab==1)actions.Children.Add(Button(T("Перенос между устройствами","Transfer between devices"),()=>Navigate(5)));
        var save=Button(T("Сохранить настройки","Save settings"),()=>Run(()=>{
            if(waitingForHotkey){status.Text=T("Сначала нажмите своё сочетание клавиш.","Press your custom shortcut first.");return Task.CompletedTask;}
            var p=pendingPreferences??Options;
            ApplySettings(vm.State with {Preferences=p});pendingPreferences=p;status.Text=T("Настройки сохранены.","Settings saved.");return Task.CompletedTask;
        }),true);DockPanel.SetDock(save,Dock.Right);footer.Children.Add(save);
        if(tab==1)page.Children.Add(Button(T("Выйти из менеджера","Quit manager"),Quit));
    }
}
