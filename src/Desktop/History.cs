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
        CancelTransferSelection();draftTransfer?.Cancel();
        archiveGeneration++;
        archive?.Dispose();
        archive=null;
        if(tab==3)Render();
    }

    private void History()
    {
        var content=new StackPanel();
        var container=Card(content);page.Children.Add(container);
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
        container.Padding=new Thickness(20,16,20,20);container.MinHeight=335;container.Margin=new Thickness(0,0,0,23);
        var options=new ContextMenu();
        void Command(string caption,Action action){var m=new MenuItem{Header=caption};m.Click+=(_,_)=>action();options.Items.Add(m);}
        Command(T("Обновить список","Refresh list"),()=>Navigate(3));Command(T("Открыть Codex","Open Codex"),()=>Run(desktop.OpenAsync));Command(T("Оставить личную историю","Use private history"),DetachArchive);
        var archiveMenu=Button(T("Архив проекта","Project archive"),()=>options.IsOpen=true);archiveMenu.ContextMenu=options;options.PlacementTarget=archiveMenu;
        archiveMenu.Background=Brushes.Transparent;archiveMenu.BorderThickness=new Thickness(0);archiveMenu.Padding=new Thickness(0);archiveMenu.Margin=new Thickness(0);archiveMenu.HorizontalAlignment=HorizontalAlignment.Left;
        archiveMenu.SetResourceReference(Control.ForegroundProperty,"Quiet");archiveMenu.FontWeight=FontWeights.Normal;archiveMenu.ToolTip=active.Location;content.Children.Add(archiveMenu);
        List<HistoryEntry> entries;
        try{entries=active.Read();}
        catch(Exception ex) when(ex is IOException or CryptographicException or UnauthorizedAccessException or InvalidDataException or JsonException)
        {content.Children.Add(Text(T("Не удалось прочитать архив. Проверьте файл и повторите.","Could not read the archive. Check the file and retry.")));return;}

        if(entries.Count>0)
        {
            var choose=new ComboBox{Style=(Style)FindResource("EntryPicker"),HorizontalAlignment=HorizontalAlignment.Left,MaxWidth=640,Margin=new Thickness(0,18,0,0),FontSize=22,FontWeight=FontWeights.SemiBold};
            System.Windows.Automation.AutomationProperties.SetName(choose,T("Выбрать запись","Select entry"));choose.ToolTip=T("Выбрать запись","Select entry");
            foreach(var e in entries.AsEnumerable().Reverse())choose.Items.Add(new ComboBoxItem{Content=e.Title,Tag=e,FontSize=14});
            var date=Text("",12,"Quiet");date.Margin=new Thickness(0,13,0,22);
            var preview=Editor(true);preview.Height=99;preview.Margin=new Thickness(0,24,0,14);preview.Padding=new Thickness(0);preview.FontSize=15;preview.Background=Brushes.Transparent;preview.BorderThickness=new Thickness(0);
            choose.SelectionChanged+=(_,_)=>{if(choose.SelectedItem is ComboBoxItem{Tag:HistoryEntry e}){preview.Text=e.Body;date.Text=e.Created.ToLocalTime().ToString(Options.Appearance.Language=="ru"?"d MMMM yyyy":"MMMM d, yyyy",System.Globalization.CultureInfo.GetCultureInfo(Options.Appearance.Language));}};
            choose.SelectedIndex=0;content.Children.Add(choose);content.Children.Add(date);content.Children.Add(Divider());content.Children.Add(preview);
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
            int index=0;foreach(Button b in actions.Children){b.Width=index++==0?204:192;b.Height=42;b.Margin=new Thickness(0,0,14,0);}
        }else content.Children.Add(Text(T("В архиве пока нет записей.","This archive has no entries yet."),15,"Quiet"));
        var addRow=new DockPanel{Height=115};var addButton=Button(T("Добавить запись","Add entry"),()=>AddHistoryEntry(active));
        addButton.Width=169;addButton.Height=39;addButton.VerticalAlignment=VerticalAlignment.Center;addButton.Margin=new Thickness(0);
        DockPanel.SetDock(addButton,Dock.Right);addRow.Children.Add(addButton);
        var desc=new StackPanel{VerticalAlignment=VerticalAlignment.Center};var title=Text(T("Добавить чат или фрагмент","Add a chat or excerpt"),17);title.FontWeight=FontWeights.SemiBold;desc.Children.Add(title);
        var hint=Text(T("Выберите текст, которым хотите поделиться.","Choose the text you want to share."),14,"Quiet");hint.Margin=new Thickness(0,17,0,0);desc.Children.Add(hint);addRow.Children.Add(desc);
        var addCard=Card(addRow);addCard.Padding=new Thickness(20,0,24,0);page.Children.Add(addCard);
    }
    private void AddHistoryEntry(SharedHistory active)
    {
        var add=new StackPanel();var dialog=Dialog(this,T("Добавить чат или фрагмент","Add a chat or excerpt"),add);
        add.Children.Add(Text(T("Название записи","Entry title"),13,"Quiet"));
        var title=new TextBox{MaxLength=120};add.Children.Add(title);
        add.Children.Add(Text(T("Вставьте Markdown или краткий итог. Проверьте текст перед передачей другим профилям.","Paste Markdown or a summary. Review the text before sharing it with other profiles."),13,"Quiet"));
        var body=Editor(false);add.Children.Add(body);
        add.Children.Add(Button(T("Добавить в общую историю","Add to shared history"),()=>Run(()=>{
            if(!ReferenceEquals(active,archive))return Task.CompletedTask;
            if(string.IsNullOrWhiteSpace(title.Text)||string.IsNullOrWhiteSpace(body.Text))
            {status.Text=T("Укажите название и текст.","Enter a title and text.");return Task.CompletedTask;}
            if(Ask(T("Передать этот текст всем владельцам фразы выбранного архива?","Share this text with all passphrase holders for this archive?")))
            {active.Add(title.Text,body.Text);dialog.DialogResult=true;Navigate(3);status.Text=T("Запись добавлена.","Entry added.");}
            return Task.CompletedTask;
        }),true));dialog.ShowDialog();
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
