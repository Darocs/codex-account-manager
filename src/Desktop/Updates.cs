using static AccountManager.Desktop.Widgets;
namespace AccountManager.Desktop;

internal sealed partial class Shell
{
    private readonly CancellationTokenSource closing=new();
    private void AddUpdates()
    {
        var group=Group(T("Обновления менеджера","Manager updates"));
        var note=Text(T("Установлена ","Installed ")+VersionLabel,13,"Quiet");group.Children.Add(note);
        var actions=new WrapPanel();group.Children.Add(actions);
        async Task Check(string? folder)
        {
            try{
                note.Text=T("Проверяю версии…","Checking releases…");
                bool installed=string.Equals(Environment.ProcessPath,Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs","Codex Account Manager","CodexAccountManager.exe"),StringComparison.OrdinalIgnoreCase);
                var ext=installed?"msi":"exe";
                var asset=folder==null?await ReleaseFeed.Online(ext,VersionText,closing.Token):await Task.Run(()=>ReleaseFeed.Folder(folder,ext,VersionText));
                if(asset==null){note.Text=T("Более новой версии нет.","You have the latest version.");return;}
                note.Text=T("Доступна версия ","Version available ")+asset.Version;
                string target;
                if(installed){
                    if(!Ask(T("Обновить менеджер до ","Update manager to ")+asset.Version+T("? После проверки файла менеджер закроется и откроется Windows Installer.","? The manager will close and open Windows Installer after verification.")))return;
                    string dir=Path.Combine(store.Folder,"updates");Directory.CreateDirectory(dir);target=Path.Combine(dir,asset.Name);
                }else{
                    var save=new SaveFileDialog{FileName=asset.Name,Filter="Portable EXE|*.exe",Title=T("Сохранить новую portable-версию","Save updated portable version")};
                    if(save.ShowDialog(this)!=true)return;target=save.FileName;
                    if(string.Equals(target,Environment.ProcessPath,StringComparison.OrdinalIgnoreCase)){note.Text=T("Выберите другое имя для новой версии.","Choose a different name for the new version.");return;}
                }
                note.Text=T("Проверяю файл обновления…","Verifying update package…");
                await ReleaseFeed.Fetch(asset,target,closing.Token);
                if(installed){var psi=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"msiexec.exe")){UseShellExecute=false};psi.ArgumentList.Add("/i");psi.ArgumentList.Add(target);Process.Start(psi);Quit();}
                else note.Text=T("Новый EXE проверен и сохранён в ","Verified new EXE saved to ")+target;
            }catch(OperationCanceledException){note.Text=T("Проверка прервана.","Check interrupted.");}
             catch(InvalidDataException e){note.Text=e.Message=="HASH"?T("SHA-256 не совпал. Файл отклонён.","SHA-256 mismatch. File rejected."):T("В папке выпуска нужны пакет и SHA256SUMS.txt.","A release package and SHA256SUMS.txt are required.");}
             catch(Exception e) when(e is IOException or UnauthorizedAccessException or JsonException or System.ComponentModel.Win32Exception){
                note.Text=folder==null?T("Для приватного GitHub нужен установленный GitHub CLI с доступом к репозиторию. Можно скачать файлы выпуска в одну папку и выбрать её здесь.","Private GitHub requires an authenticated GitHub CLI installation. You can also download release files into one folder and select it here."):T("Проверьте доступ к папке выпуска.","Check release folder access.");}
        }
        actions.Children.Add(Button(T("Проверить обновления","Check for updates"),()=>Run(()=>Check(null))));
        actions.Children.Add(Button(T("Из папки выпуска…","From release folder…"),()=>{var d=new OpenFolderDialog();if(d.ShowDialog(this)==true)Run(()=>Check(d.FolderName));}));
        actions.Children.Add(Button(T("Открыть релизы","Open releases"),()=>Run(()=>{Process.Start(new ProcessStartInfo(ReleaseFeed.ReleasePage){UseShellExecute=true});return Task.CompletedTask;})));
    }
}
