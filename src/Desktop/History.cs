using System.Security.Cryptography;
using static AccountManager.Desktop.Widgets;

namespace AccountManager.Desktop;

internal sealed partial class Shell
{
    private SharedHistory? archive;
    private int archiveGeneration;
    private CancellationTokenSource? draftTransfer;

    private void LockArchive()
    {
        draftTransfer?.Cancel();
        archiveGeneration++;
        archive?.Dispose();
        archive=null;
        if(tab==3)Render();
    }

    private void History()
    {
        var content=new StackPanel();
        page.Children.Add(Card(content));
        if(archive==null)
        {
            bool linked=!string.IsNullOrEmpty(Options.HistoryPath);
            content.Children.Add(Text(linked?T("Общая история заблокирована","Shared history is locked"):T("Личная история","Private history"),19));
            content.Children.Add(Text(T("Чаты хранятся в своём профиле Codex. Для совместной работы откройте один архив в обоих профилях Windows. В него попадёт только добавленный вами текст.",
                "Chats stay in their Codex profiles. Open the same archive in both Windows profiles to share selected text."),14,"Quiet"));
            var phrase=new PasswordBox {MaxLength=1024,Padding=new Thickness(8),Margin=new Thickness(0,6,0,8)};
            content.Children.Add(Text(T("Фраза архива · при создании от 12 символов","Archive passphrase · minimum 12 characters for creation"),13));
            content.Children.Add(phrase);
            var actions=new WrapPanel();content.Children.Add(actions);
            void Unlock(bool create,bool remembered)
            {
                if(phrase.Password.Length<(create?12:1)){status.Text=T("Введите фразу архива.","Enter the archive passphrase.");return;}
                string? path=remembered?Options.HistoryPath:null;
                if(!remembered)
                {
                    FileDialog picker=create?new SaveFileDialog{FileName="project.camhistory",CreatePrompt=false}:new OpenFileDialog();
                    picker.Filter="Codex Account Manager (*.camhistory)|*.camhistory";
                    if(picker.ShowDialog(this)!=true)return;
                    path=picker.FileName;
                }
                if(path==null)return;
                if(create && !Ask(T("Фразу восстановить нельзя. Создать архив в выбранной папке?","The passphrase cannot be recovered. Create the archive in the selected folder?")))return;
                string password=phrase.Password;phrase.Clear();
                int generation=archiveGeneration;
                Run(async()=>{
                    SharedHistory unlocked;
                    try{unlocked=await Task.Run(()=>SharedHistory.Open(path,password,create));}
                    catch(Exception ex) when(ex is CryptographicException or IOException or UnauthorizedAccessException or InvalidDataException)
                    {status.Text=T("Архив не открыт. Проверьте фразу, файл и права. Для нового архива требуется свободное имя.","Archive could not be opened. Check the passphrase, file and permissions. Use a new filename when creating.");return;}
                    if(generation!=archiveGeneration){unlocked.Dispose();return;}
                    archive=unlocked;
                    try{vm.Apply(vm.State with {Preferences=Options with {HistoryPath=path}});}
                    catch{LockArchive();throw;}
                    status.Text="";
                });
            }
            if(linked)actions.Children.Add(Button(T("Разблокировать","Unlock"),()=>Unlock(false,true),true));
            actions.Children.Add(Button(T("Открыть архив","Open archive"),()=>Unlock(false,false)));
            actions.Children.Add(Button(T("Создать архив","Create archive"),()=>Unlock(true,false)));
            if(linked)actions.Children.Add(Button(T("Оставить личную историю","Use private history"),DetachArchive));
            return;
        }

        var active=archive;
        content.Children.Add(Text(T("Общая история","Shared history"),19));
        content.Children.Add(Text(active.Location,12,"Quiet"));
        var commands=new WrapPanel();
        commands.Children.Add(Button(T("Обновить список","Refresh"),()=>Navigate(3)));
        commands.Children.Add(Button(T("Заблокировать","Lock"),LockArchive));
        commands.Children.Add(Button(T("Оставить личную историю","Use private history"),DetachArchive));
        content.Children.Add(commands);
        List<HistoryEntry> entries;
        try{entries=active.Read();}
        catch(Exception ex) when(ex is IOException or CryptographicException or UnauthorizedAccessException or InvalidDataException or JsonException)
        {content.Children.Add(Text(T("Не удалось прочитать архив. Проверьте файл и повторите.","Could not read the archive. Check the file and retry.")));return;}

        if(entries.Count>0)
        {
            var choose=new ComboBox {Margin=new Thickness(0,12,0,6),Padding=new Thickness(7)};
            foreach(var e in entries.AsEnumerable().Reverse())
                choose.Items.Add(new ComboBoxItem {Content=e.Created.ToLocalTime().ToString("g")+"  "+e.Title,Tag=e});
            var preview=Editor(true);
            choose.SelectionChanged+=(_,_)=>preview.Text=((HistoryEntry)((ComboBoxItem)choose.SelectedItem).Tag).Body;
            choose.SelectedIndex=0;content.Children.Add(choose);content.Children.Add(preview);
            var actions=new WrapPanel();content.Children.Add(actions);
            actions.Children.Add(Button(T("Продолжить в Codex","Continue in Codex"),()=>Run(async()=>{
                if(!ReferenceEquals(active,archive) || choose.SelectedItem is not ComboBoxItem { Tag: HistoryEntry selected })return;
                using var transfer=new CancellationTokenSource();
                draftTransfer=transfer;
                status.Text=T("Открываю черновик в Codex…","Opening a Codex draft…");
                try
                {
                    await desktop.OpenDraftAsync(selected.Body,transfer.Token);
                    status.Text=T("Черновик открыт в Codex.","Draft opened in Codex.");
                }
                catch(OperationCanceledException) when(transfer.IsCancellationRequested) { }
                catch(Exception ex)
                {
                    var code=ex.Message is "DRAFT_EDITOR_MISSING" or "DRAFT_UNVERIFIED" or "MISSING_CODEX" or "SHARED_HOME" or "LAUNCH_UNVERIFIED"
                        ? ex.Message : "DRAFT_OPEN_FAILED";
                    Error(code, false);
                }
                finally { draftTransfer=null; }
            }),true));
            actions.Children.Add(Button(T("Скопировать контекст","Copy context"),()=>Run(()=>{
                var data=new DataObject();
                data.SetData(DataFormats.UnicodeText,preview.Text);
                data.SetData("ExcludeClipboardContentFromMonitorProcessing",new MemoryStream(new byte[4]));
                Clipboard.SetDataObject(data,true);
                status.Text=T("Вставьте контекст в новый чат Codex и добавьте свою задачу.","Paste the context into a new Codex chat and add your task.");
                return Task.CompletedTask;
            })));
            actions.Children.Add(Button(T("Открыть Codex","Open Codex"),()=>Run(desktop.OpenAsync)));
        }
        var add=new StackPanel();page.Children.Add(Card(add));
        add.Children.Add(Text(T("Добавить чат или фрагмент","Add a chat or excerpt"),18));
        add.Children.Add(Text(T("Название записи","Entry title"),13,"Quiet"));
        var title=new TextBox{MaxLength=120};add.Children.Add(title);
        add.Children.Add(Text(T("Вставьте Markdown или краткий итог. Проверьте текст перед передачей другим профилям.","Paste Markdown or a summary. Review the text before sharing it with other profiles."),13,"Quiet"));
        var body=Editor(false);add.Children.Add(body);
        add.Children.Add(Button(T("Добавить в общую историю","Add to shared history"),()=>Run(()=>{
            if(!ReferenceEquals(active,archive))return Task.CompletedTask;
            if(string.IsNullOrWhiteSpace(title.Text)||string.IsNullOrWhiteSpace(body.Text))
            {status.Text=T("Укажите название и текст.","Enter a title and text.");return Task.CompletedTask;}
            if(Ask(T("Передать этот текст всем владельцам фразы выбранного архива?","Share this text with all passphrase holders for this archive?")))
            {active.Add(title.Text,body.Text);Navigate(3);status.Text=T("Запись добавлена.","Entry added.");}
            return Task.CompletedTask;
        }),true));
    }

    private static TextBox Editor(bool readOnly)=>new(){AcceptsReturn=true,IsReadOnly=readOnly,Height=125,MaxLength=SharedHistory.MaxText,
        TextWrapping=TextWrapping.Wrap,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,IsUndoEnabled=!readOnly};
    private void DetachArchive()
    {
        Run(()=>{
            LockArchive();
            vm.Apply(vm.State with {Preferences=Options with {HistoryPath=null}});
            return Task.CompletedTask;
        });
    }
}
