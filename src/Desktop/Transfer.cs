using System.Security.Cryptography;
using static AccountManager.Desktop.Widgets;
namespace AccountManager.Desktop;

internal sealed partial class Shell
{
    private string Kind(string kind)=>kind switch{
        "chat"=>T("Чат","Chat"),"skill"=>T("Навык","Skill"),"plugin"=>T("Плагин","Plugin"),
        "mcp-manual"=>T("MCP · настроить вручную","MCP · manual setup"),_=>"MCP"};
    private TaskCompletionSource<bool>? transferSelection;
    private int transferViewGeneration;
    private void CancelTransferSelection(){
        transferViewGeneration++;
        transferSelection?.TrySetResult(false);
    }
    private StackPanel TransferCard(string heading,double height)
    {
        var panel=new StackPanel();var card=Card(panel);card.MinHeight=height;card.Padding=new Thickness(20,20,20,20);card.BorderThickness=new Thickness(0);page.Children.Add(card);
        var title=Text(heading,19);title.FontWeight=FontWeights.SemiBold;title.Margin=new Thickness(0,0,0,19);panel.Children.Add(title);return panel;
    }
    private void AddTransfer()
    {
        var g=TransferCard(T("Чем поделиться с сотрудником","What to share with a colleague"),270);
        foreach(string label in new[]{T("Чаты из общей истории или Markdown","Chats from shared history or Markdown"),T("Личные навыки и их файлы","Personal skills and their files"),T("Подключения MCP","MCP connections"),T("Плагины из магазинов получателя","Plugins from the recipient’s marketplaces")}){
            var row=Text(label,14,"Quiet");row.Height=35;g.Children.Add(row);
        }
        var buttons=new WrapPanel{Margin=new Thickness(0,10,0,0)};g.Children.Add(buttons);
        foreach(bool import in new[]{false,true}){
            var b=Button(import?T("Импорт пакета…","Import package…"):T("Экспорт пакета…","Export package…"),()=>Run(()=>Transfer(import)),!import);
            b.Width=170;b.Height=36;b.Margin=new Thickness(0,0,15,0);buttons.Children.Add(b);
        }
    }
    private string? PackagePhrase(bool create)
    {
        var fields=new StackPanel();var w=Dialog(this,T("Фраза пакета переноса","Transfer passphrase"),fields);
        fields.Children.Add(Text(create?T("Задайте отдельную фразу от 12 символов и передайте её получателю отдельно.","Choose a separate passphrase of at least 12 characters and share it separately."):T("Введите фразу, полученную от отправителя.","Enter the passphrase supplied by the sender.")));
        var p=new PasswordBox{Margin=new Thickness(0,8,0,8),MaxLength=1024};fields.Children.Add(p);
        var ok=Button(T("Продолжить","Continue"),()=>w.DialogResult=true,true);ok.IsEnabled=false;
        p.PasswordChanged+=(_,_)=>ok.IsEnabled=p.SecurePassword.Length>=(create?12:1);fields.Children.Add(ok);
        bool accepted=w.ShowDialog()==true;string? value=accepted?p.Password:null;p.Clear();return value;
    }
    private async Task Transfer(bool import)
    {
        const string filter="CAM transfer|*.camtransfer";int generation=archiveGeneration,viewGeneration=transferViewGeneration;
        WindowsDesktop.EnsurePrivateHome();
        string user=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string home=WindowsDesktop.AccountHome(vm.Current?.CodexId);
        string root=Path.Combine(home,"skills");
        try{
            string? path=null,phrase=null;
            var choices=new List<ExportChoice>();
            if(import){
                var open=new OpenFileDialog{Filter=filter};if(open.ShowDialog(this)!=true)return;path=open.FileName;
                phrase=PackagePhrase(false);if(phrase==null)return;
                var entries=await Task.Run(()=>TransferBundle.Load(path,phrase));
                choices.AddRange(entries.Select(e=>new ExportChoice(e.Kind,e.Name,()=>e)));
            }else{
                var chats=archive?.Read()??[];
                choices=await Task.Run(()=>TransferBundle.Discover(home,[root,Path.Combine(user,".agents","skills")],chats));
            }
            if(generation!=archiveGeneration || viewGeneration!=transferViewGeneration || tab!=5)return;
            var selected=await SelectTransferItems(import,choices);
            if(selected.Count==0 || generation!=archiveGeneration)return;
            if(!import){
                var save=new SaveFileDialog{Filter=filter,FileName="team.camtransfer"};if(save.ShowDialog(this)!=true)return;
                if(File.Exists(save.FileName)){status.Text=T("Укажите новое имя пакета.","Choose a new filename.");return;}
                phrase=PackagePhrase(true);if(phrase==null || generation!=archiveGeneration)return;
                await Task.Run(()=>TransferBundle.Save(save.FileName,phrase,selected));
                status.Text=T("Пакет сохранён. Объектов: ","Package saved. Items: ")+selected.Count;return;
            }
            var incoming=selected.Select(s=>s.Read()).ToList();int applied=0,skipped=0;
            var manual=new List<string>();var failed=new List<string>();
            var transcripts=incoming.Where(i=>i.Kind=="chat").Select(i=>i.Chat!).ToList();
            if(transcripts.Count>0){
                if(archive==null){
                    var save=new SaveFileDialog{Filter="CAM history|*.camhistory",FileName="imported.camhistory",Title=T("Новый архив чатов с фразой пакета","New chat archive using the package passphrase")};
                    if(save.ShowDialog(this)!=true)return;
                    var opened=SharedHistory.Open(save.FileName,phrase!,true);
                    try{applied+=opened.Merge(transcripts);vm.Apply(vm.State with {Preferences=Options with {HistoryPath=save.FileName}});archive=opened;}
                    catch{opened.Dispose();throw;}
                }else applied+=archive.Merge(transcripts);
                skipped+=transcripts.Count-applied;
            }
            foreach(var i in incoming.Where(i=>i.Kind!="chat")){
                if(generation!=archiveGeneration || closing.IsCancellationRequested)break;
                try{
                    if(i.Kind=="mcp-manual"){manual.Add(i.Name);continue;}
                    if(i.Kind=="skill"){if(Directory.Exists(Path.Combine(user,".agents","skills",i.Name)) || !TransferBundle.InstallSkill(root,i)){skipped++;continue;}}
                    else{if(TransferBundle.Configured(home,i)){skipped++;continue;}await RegisterExtension(i,closing.Token,home);}
                    applied++;
                }catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception or OperationCanceledException){failed.Add(i.Name);}
            }
            var result=T("Добавлено: ","Added: ")+applied+T(". Уже есть: ",". Already present: ")+skipped;
            if(manual.Count>0)result+=T("\nНастройте вручную: ","\nSet up manually: ")+string.Join(", ",manual);
            if(failed.Count>0)result+=T("\nНе установлены: ","\nInstallation failed: ")+string.Join(", ",failed);
            if(generation!=archiveGeneration)result+=T("\nПеренос прерван блокировкой сеанса.","\nTransfer interrupted by session lock.");
            status.Text=result;MessageBox.Show(this,result,T("Результат импорта","Import result"));
        }catch(Exception ex) when(ex is CryptographicException or IOException or InvalidDataException or UnauthorizedAccessException or JsonException or Tomlyn.TomlException){
            status.Text=T("Проверьте фразу, доступ, состав пакета и свободное имя файла.","Check the passphrase, file access, package contents and destination filename.");}
    }
    internal async Task<List<ExportChoice>> SelectTransferItems(bool import,List<ExportChoice> choices)
    {
        var pick=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);transferSelection=pick;
        while(page.Children.Count>1)page.Children.RemoveAt(1);
        var fields=TransferCard(import?T("Импорт пакета","Import package"):T("Экспорт пакета","Export package"),345);
        var hint=Text(T("Выберите объекты для переноса","Choose items to transfer"),14,"Quiet");fields.Children.Add(hint);
        var list=new StackPanel{Margin=new Thickness(0,14,0,29)};fields.Children.Add(new ScrollViewer{Content=list,MaxHeight=315,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        var options=new List<(CheckBox Check,ExportChoice Item)>();
        var apply=Button(import?T("Импортировать выбранное","Import selection"):T("Сохранить пакет","Save package"),()=>pick.TrySetResult(true),true);apply.IsEnabled=false;apply.Width=215;apply.Height=36;apply.Margin=new Thickness(0);
        void Add(ExportChoice i,bool check=false){
            string label=Kind(i.Kind)+"   "+i.Name;
            if(import){var item=i.Read();if(item.Endpoint!=null)label+="   "+item.Endpoint;
                if(item.Files!=null)label+="   ("+item.Files.Count+T(" файлов)"," files)");}
            var box=new CheckBox{Content=label,IsChecked=check,Style=(Style)FindResource("MarkCheck"),Height=39};list.Children.Add(box);options.Add((box,i));
            if(import && i.Read().Files is {} files)box.ToolTip=string.Join("\n",files.Keys);
            if(i.Kind=="mcp"){var entry=i.Read();box.ToolTip=entry.Endpoint+(entry.TokenVariable==null?"":"\n"+entry.TokenVariable);}
            if(!import && i.Kind=="skill")box.ToolTip=T("В пакет входят документы, скрипты и поддерживаемые ресурсы этого навыка.","The package includes this skill’s documents, scripts and supported resources.");
            void Enabled()=>apply.IsEnabled=options.Any(x=>x.Check.IsChecked==true);
            box.Click+=(_,_)=>Enabled();Enabled();
        }
        foreach(var choice in choices)Add(choice);
        var buttons=new WrapPanel();fields.Children.Add(buttons);apply.Margin=new Thickness(0,0,10,0);buttons.Children.Add(apply);
        if(!import)buttons.Children.Add(Button(T("Добавить чат из Markdown…","Add a Markdown chat…"),()=>{
            var f=new OpenFileDialog{Filter="Markdown|*.md;*.markdown;*.txt"};if(f.ShowDialog(this)!=true)return;
            try{var file=new FileInfo(f.FileName);if(file.Length>SharedHistory.MaxText*4)throw new InvalidDataException();
                var body=File.ReadAllText(file.FullName);var name=Path.GetFileNameWithoutExtension(f.FileName);
                if(string.IsNullOrWhiteSpace(body) || body.Length>SharedHistory.MaxText || name.Length>120)throw new InvalidDataException();
                var chat=new HistoryEntry(Guid.NewGuid(),DateTimeOffset.UtcNow,name,body);Add(new("chat",name,()=>new("chat",name,Chat:chat)),true);
            }catch(Exception ex) when(ex is IOException or InvalidDataException or UnauthorizedAccessException){MessageBox.Show(this,T("Проверьте размер и доступ к текстовому файлу.","Check text file length and access."));}
        }));
        bool accepted;
        try{accepted=await pick.Task;}
        finally{transferSelection=null;if(tab==5)Render();}
        if(!accepted)return [];
        return options.Where(x=>x.Check.IsChecked==true).Select(x=>x.Item).ToList();
    }

    internal static async Task RegisterExtension(TransferItem i,CancellationToken ct,string? home=null)
    {
        var package=WindowsDesktop.Find()??throw new InvalidOperationException("MISSING_CODEX");
        string exe=Path.Combine(Path.GetDirectoryName(package.Exe)!,"resources","codex.exe");
        var info=new ProcessStartInfo(exe){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,RedirectStandardInput=true};
        string[] args=i.Kind=="plugin"?["plugin","add",i.Name]:["mcp","add",i.Name,"--url",i.Endpoint!];
        foreach(var s in args)info.ArgumentList.Add(s);
        if(i.TokenVariable!=null){info.ArgumentList.Add("--bearer-token-env-var");info.ArgumentList.Add(i.TokenVariable);}
        if(home!=null)info.Environment["CODEX_HOME"]=home;
        info.Environment["CI"]="1";
        using var p=Process.Start(info)??throw new IOException();
        p.StandardInput.Close();var stdout=p.StandardOutput.BaseStream.CopyToAsync(Stream.Null);var stderr=p.StandardError.BaseStream.CopyToAsync(Stream.Null);
        using var timer=CancellationTokenSource.CreateLinkedTokenSource(ct);timer.CancelAfter(TimeSpan.FromSeconds(90));
        using var cancel=timer.Token.Register(()=>{try{p.Kill(true);}catch(InvalidOperationException){}});
        await Task.WhenAll(p.WaitForExitAsync(timer.Token),stdout,stderr);
        if(p.ExitCode!=0)throw new InvalidOperationException("CODEX_SETUP");
    }
}
