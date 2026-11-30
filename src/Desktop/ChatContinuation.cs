using static AccountManager.Desktop.Widgets;

namespace AccountManager.Desktop;

internal sealed partial class Shell
{
    private async Task ContinueEntry(SharedHistory shared,HistoryEntry entry,Profile? target)
    {
        if(!ReferenceEquals(shared,archive) || target!=null && (target.Sid!=vm.CurrentSid || !vm.State.Profiles.Contains(target)))return;
        using var transfer=CancellationTokenSource.CreateLinkedTokenSource(closing.Token);
        draftTransfer=transfer;
        status.Text=T("Открываю черновик в Codex…","Opening a Codex draft…");
        try
        {
            var previous=vm.Current;
            string sync=target==null?"":await SyncBeforeSwitch(target);
            await desktop.OpenDraftAsync(entry.Body,transfer.Token,target?.CodexId);
            string profile=target==null?"":" "+await SelectOpened(target,previous);
            status.Text=T("Черновик открыт в Codex.","Draft opened in Codex.")+profile+sync;
        }
        catch(OperationCanceledException) when(transfer.IsCancellationRequested) { }
        catch(Exception ex)
        {
            string code=ex.Message is "PROFILE_LAUNCH" or "DRAFT_EDITOR_MISSING" or "DRAFT_UNVERIFIED" or "MISSING_CODEX" or "SHARED_HOME" or "LAUNCH_UNVERIFIED"
                ?ex.Message:"DRAFT_OPEN_FAILED";
            Reveal();Error(code,false);
        }
        finally {draftTransfer=null;}
    }

    private (LocalChat Chat,string Body)? ChooseChat(Window owner,Profile? source)
    {
        var fields=new StackPanel();
        var dialog=Dialog(owner,T("Выбрать чат Codex","Choose a Codex chat"),fields,620,480);
        fields.Children.Add(Text(source?.Name??T("Основной Codex","Default Codex"),16));
        var list=new ListBox{Height=178,DisplayMemberPath=nameof(LocalChat.Title),Margin=new Thickness(0,12,0,8)};
        list.SetResourceReference(Control.BackgroundProperty,"Surface");list.SetResourceReference(Control.ForegroundProperty,"Ink");
        fields.Children.Add(list);
        var feedback=Text("",13,"Quiet");
        var more=Button(T("Показать ещё","Load more"),()=>{});more.Visibility=Visibility.Collapsed;
        fields.Children.Add(more);fields.Children.Add(feedback);
        var cancel=Button(T("Отмена","Cancel"),dialog.Close);cancel.IsCancel=true;dialog.ActionButton(cancel,98);
        var accept=Button(T("Взять переписку","Use conversation"),()=>{} ,true);accept.IsEnabled=false;dialog.ActionButton(accept,167);
        using var cancelRead=CancellationTokenSource.CreateLinkedTokenSource(closing.Token);
        CodexChatReader? reader=null;
        (LocalChat,string)? selection=null;
        bool working=false;
        string? cursor=null;
        async Task Load(bool transcript){
            if(working)return;
            working=true;accept.IsEnabled=more.IsEnabled=list.IsEnabled=false;
            feedback.Text=T("Загрузка…","Loading…");
            try{
                if(reader==null){
                    reader=new CodexChatReader(source?.CodexId);
                    await reader.Initialize(cancelRead.Token);
                }
                if(transcript && list.SelectedItem is LocalChat chat){
                    var body=await reader.Read(chat,cancelRead.Token);
                    cancelRead.Token.ThrowIfCancellationRequested();
                    selection=(chat,body);dialog.DialogResult=true;
                }else{
                    var result=await reader.List(cursor,cancelRead.Token);
                    cancelRead.Token.ThrowIfCancellationRequested();
                    foreach(var item in result.Chats)list.Items.Add(item);
                    cursor=result.Next;more.Visibility=cursor!=null?Visibility.Visible:Visibility.Collapsed;
                    feedback.Text=list.Items.Count==0?T("У этого аккаунта пока нет доступных локальных чатов.","No local chats are available for this account yet."):
                        T("В предпросмотр попадут текстовые сообщения пользователя и ответы Codex.","The preview includes user messages and Codex replies.");
                }
            }catch(OperationCanceledException) when(cancelRead.IsCancellationRequested){}
            catch(Exception ex) when(ex is IOException or InvalidOperationException or UnauthorizedAccessException or JsonException or System.ComponentModel.Win32Exception){
                feedback.Text=ex.Message switch{
                    "CHAT_SIZE"=>T("Переписка превышает 500 000 символов. Добавьте нужный фрагмент вручную.","This chat exceeds 500,000 characters. Add the relevant excerpt manually."),
                    "CHAT_EMPTY"=>T("В этом чате нет текстовых сообщений.","This chat has no text messages."),
                    _=>T("Не удалось прочитать чат. Проверьте вход в выбранный аккаунт Codex.","Could not read chats. Check sign-in in the selected Codex account.")};
            }finally{working=false;list.IsEnabled=more.IsEnabled=true;accept.IsEnabled=list.SelectedItem!=null;}
        }
        list.SelectionChanged+=(_,_)=>accept.IsEnabled=!working && list.SelectedItem!=null;
        dialog.Loaded+=async (_,_)=>await Load(false);more.Click+=async (_,_)=>await Load(false);accept.Click+=async (_,_)=>await Load(true);
        dialog.Closed+=(_,_)=>cancelRead.Cancel();
        try{dialog.ShowDialog();return selection;}finally{reader?.Dispose();}
    }
}
