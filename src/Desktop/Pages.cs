using System.Reflection;
using System.Security.Principal;
using static AccountManager.Desktop.Widgets;
namespace AccountManager.Desktop;

internal sealed partial class Shell
{
    private void Edit(Profile? original)
    {
        var fields=new StackPanel();
        var w=Dialog(this,original==null?T("Добавить аккаунт","Add account"):T("Изменить профиль","Edit profile"),fields);
        string currentName=WindowsIdentity.GetCurrent().Name;
        string account=currentName;
        if(original!=null)
        {
            try{account=new SecurityIdentifier(original.Sid).Translate(typeof(NTAccount)).Value;}
            catch(IdentityNotMappedException){account=original.Sid;}
        }
        void Label(string value)=>fields.Children.Add(Text(value,13,"Quiet"));
        Label(T("Пользователь Windows","Windows user"));
        var user=new TextBox{Text=account,IsReadOnly=original!=null};fields.Children.Add(user);
        if(original==null)
        {
            fields.Children.Add(Button(T("Создать пользователя в параметрах Windows","Create user in Windows Settings"),()=>Run(()=>{
                Process.Start(new ProcessStartInfo("ms-settings:otherusers"){UseShellExecute=true});return Task.CompletedTask;
            })));
        }
        Label(T("Название профиля","Profile name"));var name=new TextBox{Text=original?.Name??"",MaxLength=64};fields.Children.Add(name);
        Label(T("Аватар","Avatar"));
        string avatar=original?.Avatar??"●", color=original?.Color??"#28634F";
        Button avatarButton=null!;
        void RefreshAvatar(){
            var face=new StackPanel{Orientation=Orientation.Horizontal};face.Children.Add(AvatarGraphic(avatar,26));
            var caption=Text(T("Буква или эмодзи  ⌄","Letter or emoji  ⌄"));caption.Margin=new Thickness(12,0,0,0);face.Children.Add(caption);avatarButton.Content=face;
            System.Windows.Automation.AutomationProperties.SetName(avatarButton,T("Выбор аватара","Choose an avatar"));
        }
        avatarButton=Button("",()=>ChooseAvatar(w,avatar,s=>{avatar=s;RefreshAvatar();}));
        RefreshAvatar();fields.Children.Add(avatarButton);
        Label(T("Цвет аватара","Avatar color"));
        string[] colors=["#28634F","#3B6296","#81599A","#9B4E61","#926639","#495D70"];
        var palette=new WrapPanel();fields.Children.Add(palette);
        void ShowColors(){
            palette.Children.Clear();
            foreach(string c in colors.Append(color).Distinct(StringComparer.OrdinalIgnoreCase)){
                var b=Button(c==color?"✓":"",()=>{color=c;ShowColors();});b.Background=Paint(c);b.Foreground=Brushes.White;
                b.Width=36;b.Height=34;b.Padding=new Thickness(0);b.ToolTip=c;System.Windows.Automation.AutomationProperties.SetName(b,c);palette.Children.Add(b);
            }
        }
        ShowColors();
        var open=new CheckBox{Content=T("Открыть профиль для входа после добавления","Open profile for sign-in after adding"),IsChecked=original==null};
        if(original==null)fields.Children.Add(open);
        var feedback=Text("",13,"Quiet");fields.Children.Add(feedback);
        var save=Button(T("Сохранить","Save"),()=>{
            try
            {
                if(string.IsNullOrWhiteSpace(name.Text)||string.IsNullOrWhiteSpace(avatar)){feedback.Text=T("Укажите имя и аватар.","Enter a name and an avatar.");return;}
                var p=new Profile(original?.Sid??WindowsDesktop.ResolveUser(user.Text),name.Text.Trim(),color,avatar);
                vm.Put(p,original!=null); w.DialogResult=true;
                if(original==null && open.IsChecked==true)Dispatcher.InvokeAsync(()=>Switch(p));
            }
            catch(IdentityNotMappedException){feedback.Text=T("Пользователь Windows не найден. Укажите существующее имя.","Windows user not found. Enter an existing user name.");}
            catch(Exception ex){feedback.Text=ex.Message=="DUPLICATE"?T("Этот пользователь уже добавлен.","This user already exists."):T("Проверьте поля и доступ к каталогу.","Check the fields and access to the catalog.");}
        },true);
        save.IsDefault=true;fields.Children.Add(save);w.ShowDialog();
    }

    private void ApplySettings(Catalog next)
    {
        next.Validate();var old=Options;var options=next.Preferences;
        if(!string.Equals(old.HistoryPath,options.HistoryPath,StringComparison.OrdinalIgnoreCase))LockArchive();
        integration.SetHotkey(options.Hotkey);
        try
        {
            if(old.StartWithWindows!=options.StartWithWindows)Integration.Startup(options.StartWithWindows);
            vm.Apply(next);
            if(!options.LogErrors)errors.Clear();
        }
        catch
        {
            integration.SetHotkey(old.Hotkey);
            if(old.StartWithWindows!=options.StartWithWindows)Integration.Startup(old.StartWithWindows);
            throw;
        }
    }
    private void AppearanceFile(bool export)=>Run(()=>{
        if(export)
        {
            var d=new SaveFileDialog{Filter="JSON|*.json",FileName="manager-appearance.json"};
            if(d.ShowDialog(this)==true)File.WriteAllText(d.FileName,JsonSerializer.Serialize(Options.Appearance));
        }
        else
        {
            var d=new OpenFileDialog{Filter="JSON|*.json"};
            if(d.ShowDialog(this)==true)
            {
                var incoming=JsonSerializer.Deserialize<Appearance>(File.ReadAllText(d.FileName))??throw new InvalidDataException();
                Catalog.ValidateAppearance(incoming);pendingPreferences=null;ApplySettings(vm.State with {Preferences=Options with {Appearance=incoming}});
            }
        }
        return Task.CompletedTask;
    });
    private void SharedConfig()
    {
        var folder=new OpenFolderDialog{Title=T("Выберите общий Git-репозиторий","Select shared Git repository")};
        if(folder.ShowDialog(this)!=true)return;
        var fields=new StackPanel();var w=Dialog(this,T("Настройка проекта Codex","Codex project setting"),fields);
        fields.Children.Add(Text(T("Для пользователей доверенного репозитория будет создан файл .codex/config.toml. Выберите уровень рассуждения модели.","Create .codex/config.toml for users who trust this repository. Select the model reasoning effort.")));
        var level=Choices(["low","medium","high"],"medium");fields.Children.Add(level);
        fields.Children.Add(Button(T("Создать файл","Create file"),()=>Run(()=>{
            SharedProject.Write(folder.FolderName,(string)level.SelectedItem);w.DialogResult=true;status.Text=T("Создана конфигурация проекта.","Project configuration created.");return Task.CompletedTask;
        }),true));w.ShowDialog();
    }
    private Dictionary<string,object> Snapshot()
    {
        var pkg=WindowsDesktop.Find();
        var home=Environment.GetEnvironmentVariable("CODEX_HOME")??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".codex");
        return new(){
            ["managerVersion"]=typeof(Shell).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]??"0.1.0",
            ["codexVersion"]=pkg?.Version??"unavailable",["installation"]=pkg==null?"unavailable":"AppX/MSIX",
            ["desktopProcessCount"]=pkg==null?0:WindowsDesktop.Count(pkg),["profileCount"]=vm.State.Profiles.Count,
            ["currentWindowsProfileRegistered"]=vm.Current!=null,["catalogDirectoryAccessible"]=CanList(store.Folder),
            ["codexHomeAccessible"]=CanList(home),["authorizationState"]="verify-in-desktop",
            ["switchMethod"]="windows-interactive-sign-in",["taskActivity"]="unknown",["recentErrors"]=errors.ToArray()};
    }
    private static bool CanList(string dir)
    {
        try{using var entries=Directory.EnumerateFileSystemEntries(dir).GetEnumerator();entries.MoveNext();return true;}
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){return false;}
    }
    private void Diagnostics()
    {
        var details=new StackPanel();page.Children.Add(Card(details));
        Dictionary<string,object> d;
        try{d=Snapshot();}catch{details.Children.Add(Text(T("Сведения о пакете временно недоступны.","Package information is temporarily unavailable.")));return;}
        details.Children.Add(Text(T("Приложение и сеанс","Application and session"),18));
        void Line(string ru,string en,object v){
            var fields=new Grid{Margin=new Thickness(0,8,0,8)};fields.ColumnDefinitions.Add(new(){Width=new GridLength(3,GridUnitType.Star)});fields.ColumnDefinitions.Add(new(){Width=new GridLength(2,GridUnitType.Star)});
            fields.Children.Add(Text(T(ru,en),14,"Quiet"));var value=Text(v.ToString()??"");Grid.SetColumn(value,1);fields.Children.Add(value);details.Children.Add(fields);
        }
        Line("Версия менеджера","Manager version",d["managerVersion"]);Line("Версия Codex Desktop","Codex Desktop version",d["codexVersion"]);
        Line("Установка","Installation",d["installation"]);Line("Процессы Desktop в этом сеансе","Desktop processes in session",d["desktopProcessCount"]);
        Line("Профили в каталоге","Profiles in catalog",d["profileCount"]);
        string Access(string key)=>(bool)d[key]?T("доступен","accessible"):T("недоступен или ещё не создан","unavailable or not created yet");
        Line("Каталог менеджера","Manager directory",Access("catalogDirectoryAccessible"));Line("Каталог Codex","Codex directory",Access("codexHomeAccessible"));
        details.Children.Add(Text(T("Переход через вход в Windows. Авторизацию и выполняемые задачи проверяйте в окне Codex.","Switch through Windows sign-in. Check authorization and running tasks in Codex."),14,"Quiet"));
        foreach(var e in errors)details.Children.Add(Text(e,12,"Quiet"));
        var buttons=new WrapPanel();page.Children.Add(buttons);

        buttons.Children.Add(Button(T("Лицензии компонентов","Third-party notices"),()=>{
            using var reader=new StreamReader(Application.GetResourceStream(new Uri("pack://application:,,,/CodexAccountManager;component/ThirdPartyNotices.txt")).Stream);
            var fields=new StackPanel();var w=Dialog(this,T("Лицензии компонентов","Third-party notices"),fields);fields.Children.Add(Text(reader.ReadToEnd(),13));w.ShowDialog();
        }));
        buttons.Children.Add(Button(T("Экспорт отчёта","Export report"),()=>Run(()=>{
            var f=new SaveFileDialog{Filter="JSON|*.json",FileName="codex-manager-diagnostics.json"};
            if(f.ShowDialog(this)==true)File.WriteAllText(f.FileName,JsonSerializer.Serialize(Snapshot(),new JsonSerializerOptions{WriteIndented=true}));
            return Task.CompletedTask;
        })));
    }
}
