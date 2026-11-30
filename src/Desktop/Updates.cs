using static AccountManager.Desktop.Widgets;
namespace AccountManager.Desktop;

internal sealed partial class Shell
{
    private readonly CancellationTokenSource closing=new();
    private void AddUpdates()
    {
        var actions=CompactCard(T("Обновления менеджера","Manager updates"),T("Установлена ","Installed ")+VersionLabel,out var note);
        async Task Check(string? folder)
        {
            try{
                note.Text=T("Проверяю версии…","Checking releases…");
                bool installed=DesktopShortcut.IsInstalled(Environment.ProcessPath);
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
            }catch(System.Net.Http.HttpRequestException e){note.Text=(int?)e.StatusCode is 403 or 429?T("GitHub временно ограничил запросы. Попробуйте позже.","GitHub has temporarily limited requests. Try again later."):T("Не удалось загрузить выпуск GitHub. Проверьте подключение и повторите попытку.","Could not download the GitHub release. Check your connection and try again.");}
             catch(OperationCanceledException){note.Text=T("Проверка прервана.","Check interrupted.");}
             catch(InvalidDataException e){note.Text=e.Message=="HASH"?T("SHA-256 не совпал. Файл отклонён.","SHA-256 mismatch. File rejected."):T("В папке выпуска нужны пакет и SHA256SUMS.txt.","A release package and SHA256SUMS.txt are required.");}
             catch(Exception e) when(e is IOException or UnauthorizedAccessException or JsonException or System.ComponentModel.Win32Exception){
                note.Text=folder==null?T("Не удалось прочитать выпуск. Проверьте подключение или выберите папку с файлами выпуска.","Could not read the release. Check your connection or select a folder containing the release files."):T("Проверьте доступ к папке выпуска.","Check release folder access.");}
        }
        var folder=Button(T("Из папки выпуска…","From release folder…"),()=>{var d=new OpenFolderDialog();if(d.ShowDialog(this)==true)Run(()=>Check(d.FolderName));});
        folder.Width=162;folder.Height=33;folder.Margin=new Thickness(0,0,12,0);actions.Children.Add(folder);
        var check=Button(T("Проверить обновления","Check for updates"),()=>Run(()=>Check(null)));check.Width=196;check.Height=33;check.Margin=new Thickness(0);actions.Children.Add(check);
        var menu=new ContextMenu();var releases=new MenuItem{Header=T("Открыть релизы","Open releases")};
        releases.Click+=(_,_)=>Run(()=>{Process.Start(new ProcessStartInfo(ReleaseFeed.ReleasePage){UseShellExecute=true});return Task.CompletedTask;});menu.Items.Add(releases);check.ContextMenu=menu;
    }
}
