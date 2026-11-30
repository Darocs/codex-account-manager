using System.Reflection;
using System.Security.Principal;
using static AccountManager.Desktop.Widgets;
namespace AccountManager.Desktop;

internal sealed partial class Shell
{
    private void Edit(Profile? original)
    {
        var fields=new StackPanel();
        var w=Dialog(this,original==null?T("Добавить аккаунт","Add account"):T("Изменить профиль","Edit profile"),fields,640,502);
        w.SheetOffset=4;fields.Margin=new Thickness(24,24,24,18);w.Actions.Margin=new Thickness(0,0,0,3);
        string current=WindowsIdentity.GetCurrent().Name;
        string account=current;
        if(original!=null){
            try{account=new SecurityIdentifier(original.Sid).Translate(typeof(NTAccount)).Value;}
            catch(IdentityNotMappedException){account=original.Sid;}
        }

        string manual=T("Указать другого пользователя…","Enter another user…");
        string create=T("Создать пользователя в Windows…","Create a Windows user…");
        string isolated=T("Новый аккаунт Codex в этом сеансе","New Codex account in this session");
        string primary=T("Основной аккаунт Codex","Default Codex account");
        List<string> Modes()=>[isolated,primary,..LocalUsers.Available(current).Where(u=>u!=current),manual,create];
        string initial=original==null || original.CodexId!=null?isolated:original.Sid==vm.CurrentSid?primary:account;
        var selector=Choices(original==null?Modes():[initial],initial);
        selector.IsEnabled=original==null;selector.HorizontalAlignment=HorizontalAlignment.Stretch;selector.Height=42;selector.Margin=new Thickness(0,7,0,22);
        fields.Children.Add(Text(T("Профиль для входа","Sign-in profile"),13,"Quiet"));fields.Children.Add(selector);
        var user=new TextBox{Visibility=Visibility.Collapsed,Text=account};
        System.Windows.Automation.AutomationProperties.SetName(user,T("Имя пользователя Windows","Windows account name"));fields.Children.Add(user);
        selector.SelectionChanged+=(_,_)=>{
            if(selector.SelectedItem is not string choice)return;
            if(choice==create){
                selector.SelectedItem=initial;
                Run(()=>{Process.Start(new ProcessStartInfo("ms-settings:otherusers"){UseShellExecute=true});return Task.CompletedTask;});return;
            }
            user.Visibility=choice==manual?Visibility.Visible:Visibility.Collapsed;
            if(choice==manual){user.Focus();user.SelectAll();}else{account=choice==isolated || choice==primary?current:choice;user.Text=account;}
        };
        selector.DropDownOpened+=(_,_)=>{
            if(original!=null)return;
            var identities=Modes();
            if(identities.SequenceEqual(selector.Items.Cast<string>()))return;
            var previous=selector.SelectedItem as string;selector.ItemsSource=identities;selector.SelectedItem=previous!=null && identities.Contains(previous)?previous:initial;
        };
        fields.Children.Add(Text(T("Название профиля","Profile name"),13,"Quiet"));
        var name=new TextBox{Text=original?.Name??"",MaxLength=64,Height=42,Margin=new Thickness(0,7,0,20),VerticalContentAlignment=VerticalAlignment.Center};
        System.Windows.Automation.AutomationProperties.SetName(name,T("Название профиля","Profile name"));fields.Children.Add(name);
        string? selected=original?.Avatar;string color=original?.Color??"#28634F";
        string Avatar(){
            string source=string.IsNullOrWhiteSpace(name.Text)?user.Text.Split('\\').Last():name.Text.Trim();
            return selected??(source.Length==0?"●":System.Globalization.StringInfo.GetNextTextElement(source).ToUpperInvariant());
        }
        var strip=new Grid();strip.ColumnDefinitions.Add(new(){Width=new GridLength(244)});strip.ColumnDefinitions.Add(new());
        fields.Children.Add(strip);
        Button avatarButton=null!;
        avatarButton=Button("",()=>ChooseAvatar(w,Avatar(),symbol=>{selected=symbol;Refresh();}));
        avatarButton.Height=89;avatarButton.Margin=new Thickness(0);avatarButton.HorizontalContentAlignment=HorizontalAlignment.Left;avatarButton.Padding=new Thickness(13,0,6,0);
        System.Windows.Automation.AutomationProperties.SetName(avatarButton,T("Выбор аватара","Choose an avatar"));strip.Children.Add(avatarButton);
        void Refresh(){
            var inside=new StackPanel{Orientation=Orientation.Horizontal};inside.Children.Add(Badge(Avatar(),color,54));
            var caption=new StackPanel{VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(15,0,0,0)};
            caption.Children.Add(Text(T("Аватар","Avatar"),13,"Quiet"));var hint=Text(T("Буква или эмодзи  ⌄","Letter or emoji  ⌄"),14);hint.Margin=new Thickness(0,9,0,0);caption.Children.Add(hint);inside.Children.Add(caption);avatarButton.Content=inside;
        }
        name.TextChanged+=(_,_)=>Refresh();user.TextChanged+=(_,_)=>Refresh();Refresh();
        var palette=new StackPanel{Margin=new Thickness(28,3,0,0)};Grid.SetColumn(palette,1);strip.Children.Add(palette);
        palette.Children.Add(Text(T("Цвет аватара","Avatar color"),13,"Quiet"));
        var colors=new WrapPanel{Margin=new Thickness(0,17,0,0)};palette.Children.Add(colors);
        foreach(string c in new[]{"#28634F","#3B6296","#81599A","#9B4E61","#926639","#495D70"}.Append(color).Distinct(StringComparer.OrdinalIgnoreCase)){
            var b=Button("",()=>{color=c;Refresh();});b.Style=(Style)FindResource("Swatch");b.ToolTip=c;b.Background=Paint(c);
            System.Windows.Automation.AutomationProperties.SetName(b,c);colors.Children.Add(b);
        }
        var open=new CheckBox{Style=(Style)FindResource("MarkCheck"),Content=T("Открыть профиль для входа после добавления","Open profile for sign-in after adding"),IsChecked=original==null,Margin=new Thickness(0,26,0,0)};
        if(original==null)fields.Children.Add(open);
        var feedback=Text("",13,"Quiet");feedback.Visibility=Visibility.Collapsed;fields.Children.Add(feedback);
        void Fail(string msg){feedback.Text=msg;feedback.Visibility=Visibility.Visible;feedback.BringIntoView();}
        var cancel=Button(T("Отмена","Cancel"),w.Close);cancel.IsCancel=true;w.ActionButton(cancel,100);
        var save=Button(T("Сохранить","Save"),()=>{
            try{
                if(string.IsNullOrWhiteSpace(name.Text)){Fail(T("Укажите название профиля.","Enter a profile name."));name.Focus();return;}
                var p=new Profile(original?.Sid??WindowsDesktop.ResolveUser(user.Text),name.Text.Trim(),color,Avatar(),original?.CodexId ?? (original==null && Equals(selector.SelectedItem,isolated)?Guid.NewGuid():null));
                vm.Put(p,original!=null);w.DialogResult=true;
                if(original==null && open.IsChecked==true)Dispatcher.InvokeAsync(()=>Switch(p));
            }catch(IdentityNotMappedException){Fail(T("Пользователь Windows не найден. Укажите существующее имя.","Windows user not found. Enter an existing account."));}
            catch(Exception ex){Fail(ex.Message=="DUPLICATE"?T("Этот пользователь уже добавлен.","This user already exists."):T("Проверьте поля и доступ к каталогу.","Check the fields and catalog access."));}
        },true);
        save.IsDefault=true;w.ActionButton(save,149);w.ShowDialog();
    }

    private void ApplySettings(Catalog next)
    {
        next.Validate();var old=Options;var options=next.Preferences;
        if(!string.Equals(old.HistoryPath,options.HistoryPath,StringComparison.OrdinalIgnoreCase))LockArchive();
        integration.SetHotkey(options.Hotkey,options.SwitchHotkey);
        try
        {
            if(old.StartWithWindows!=options.StartWithWindows)Integration.Startup(options.StartWithWindows);
            vm.Apply(next);
            if(!options.LogErrors)errors.Clear();
        }
        catch
        {
            integration.SetHotkey(old.Hotkey,old.SwitchHotkey);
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
            ["codexHomeAccessible"]=CanList(home),["authorizationState"]="per-profile-account-read",
            ["switchMethod"]="local-codex-profiles-or-windows-sign-in",["taskActivity"]="unknown",["recentErrors"]=errors.ToArray()};
    }
    private static bool CanList(string dir)
    {
        try{using var entries=Directory.EnumerateFileSystemEntries(dir).GetEnumerator();entries.MoveNext();return true;}
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){return false;}
    }
    private void Diagnostics()
    {
        var details=new StackPanel();var card=Card(details);card.Padding=new Thickness(19,18,20,18);card.MinHeight=343;card.Margin=new Thickness(0,0,0,26);page.Children.Add(card);
        Dictionary<string,object> d;
        try{d=Snapshot();}catch{details.Children.Add(Text(T("Сведения о пакете временно недоступны.","Package information is temporarily unavailable.")));return;}
        var header=Text(T("Приложение и сеанс","Application and session"),18);header.FontWeight=FontWeights.SemiBold;header.Margin=new Thickness(0,0,0,19);details.Children.Add(header);
        void Line(string ru,string en,object value){
            details.Children.Add(Divider());var row=new Grid{Height=52};row.ColumnDefinitions.Add(new(){Width=new GridLength(64,GridUnitType.Star)});row.ColumnDefinitions.Add(new(){Width=new GridLength(36,GridUnitType.Star)});
            row.Children.Add(Text(T(ru,en),14,"Quiet"));var text=Text(value.ToString()??"");text.FontWeight=FontWeights.Medium;Grid.SetColumn(text,1);row.Children.Add(text);details.Children.Add(row);
        }
        Line("Версия менеджера","Manager version",d["managerVersion"]);Line("Версия Codex Desktop","Codex Desktop version",d["codexVersion"]);
        Line("Способ установки","Installation",Equals(d["installation"],"AppX/MSIX")?"Microsoft Store":T("Не определён","Unknown"));
        string Access(string key)=>(bool)d[key]?T("Доступен","Accessible"):T("Недоступен","Unavailable");
        Line("Каталог менеджера","Manager directory",Access("catalogDirectoryAccessible"));Line("Каталог Codex","Codex directory",Access("codexHomeAccessible"));
        var buttons=new WrapPanel();page.Children.Add(buttons);
        buttons.Children.Add(Button(T("Экспорт отчёта","Export report"),()=>Run(()=>{
            var f=new SaveFileDialog{Filter="JSON|*.json",FileName="codex-manager-diagnostics.json"};
            if(f.ShowDialog(this)==true)File.WriteAllText(f.FileName,JsonSerializer.Serialize(Snapshot(),new JsonSerializerOptions{WriteIndented=true}));
            return Task.CompletedTask;
        })));
        var export=(Button)buttons.Children[0];export.Width=239;export.Height=42;export.Margin=new Thickness(0);
    }

    private void TechnicalDetails()=>Run(()=>{
        var d=Snapshot();var fields=new StackPanel();var w=Dialog(this,T("Подробная диагностика","Diagnostic details"),fields);
        fields.Children.Add(Text(T("Процессы Desktop в этом сеансе","Desktop processes in session")+"  "+d["desktopProcessCount"]));
        fields.Children.Add(Text(T("Профили в каталоге","Profiles in catalog")+"  "+d["profileCount"]));
        foreach(var message in errors)fields.Children.Add(Text(message,13,"Quiet"));
        w.ShowDialog();return Task.CompletedTask;
    });
    private void Notices(){
        using var reader=new StreamReader(Application.GetResourceStream(new Uri("pack://application:,,,/CodexAccountManager;component/ThirdPartyNotices.txt")).Stream);
        using var fontLicense=new StreamReader(Application.GetResourceStream(new Uri("pack://application:,,,/CodexAccountManager;component/Fonts/LICENSE.txt")).Stream);
        var fields=new StackPanel();var w=Dialog(this,T("Лицензии компонентов","Third-party notices"),fields);
        fields.Children.Add(Text(reader.ReadToEnd()+"\n\nInter\n"+fontLicense.ReadToEnd(),13));w.ShowDialog();
    }
}
