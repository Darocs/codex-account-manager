using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Media;
using System.Windows.Threading;
using AccountManager.Core;
using AccountManager.Desktop;
using AccountManager.Windows;

internal static partial class Program
{
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr SendMessageW(IntPtr window,int message,IntPtr wparam,IntPtr lparam);
    [STAThread] static int Main(string[] args)
    {
        if(args.Contains("--github-feed")){TransferChecks.GitHubRelease().GetAwaiter().GetResult();return 0;}
        string root=Path.Combine(Path.GetTempPath(),"cam-ui-"+Guid.NewGuid().ToString("N"));
        var app=new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
        var store=new CatalogStore(root);
        try
        {
            Directory.CreateDirectory(root);
            if(Array.IndexOf(args,"--visual") is int index && index>=0){VerifyDesign(root,args[index+1]);return 0;}
            var redirected=Directory.CreateDirectory(Path.Combine(root,"OneDrive","Рабочий стол")).FullName;
            string portable=Path.Combine(root,"Portable manager.exe"),moved=Path.Combine(root,"Moved manager.exe");
            File.WriteAllText(portable,"test");File.WriteAllText(moved,"test");
            Check(DesktopShortcut.EnsurePortable(redirected,portable) && DesktopShortcut.EnsurePortable(redirected,moved),"portable shortcut follows the executable to its new location");
            dynamic links=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell",true)!)!;
            string userLink=Directory.GetFiles(redirected,"*.lnk").Single();
            string inspectionLink=Path.Combine(root,"inspection.lnk");
            File.Copy(userLink,inspectionLink);
            dynamic shortcut=links.CreateShortcut(inspectionLink);
            Check((string)shortcut.TargetPath==moved && (string)shortcut.WorkingDirectory==root,"desktop shortcut in a redirected Unicode folder targets the new EXE");
            shortcut.Description="User shortcut";shortcut.Save();File.Copy(inspectionLink,userLink,true);
            Check(!DesktopShortcut.EnsurePortable(redirected,portable),"preserve an independently edited shortcut");
            System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shortcut);System.Runtime.InteropServices.Marshal.FinalReleaseComObject(links);
            Task.Run(()=>TransferChecks.Run(root,args.Contains("--live-transfer"))).GetAwaiter().GetResult();
            using var shell=new Shell(store,Catalog.Empty,new WindowsDesktop());
            app.MainWindow=shell;shell.Start(false); Pump();
            bool systemDark=Equals(Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize","AppsUseLightTheme",1),0);
            var face=(SolidColorBrush)Application.Current.Resources["Paper"];
            Check(Catalog.Empty.Preferences.Appearance.Theme=="System" && face.Color==((SolidColorBrush)new BrushConverter().ConvertFromString(systemDark?"#0A1117":"#F3F7F6")!).Color,"fresh catalog uses current Windows application theme");
            using(var rivalWindow=new System.Windows.Interop.HwndSource(new System.Windows.Interop.HwndSourceParameters("CAM hotkey acceptance")))
            using(var rival=new Integration(rivalWindow,()=>{})){
                rival.SetHotkey("Ctrl+Alt+Shift+F23");
                using var ownerWindow=new System.Windows.Interop.HwndSource(new System.Windows.Interop.HwndSourceParameters("CAM conflict acceptance"));
                int opened=0,cycled=0;using var owner=new Integration(ownerWindow,()=>opened++,()=>cycled++);owner.Initialize();
                owner.SetHotkey("Ctrl+Alt+Shift+F22");
                try{owner.SetHotkey("Ctrl+Alt+Shift+F23");throw new Exception("Hotkey conflict not detected");}
                catch(InvalidOperationException e) when(e.Message=="HOTKEY_BUSY"){}
                try{rival.SetHotkey("Ctrl+Alt+Shift+F22");throw new Exception("Original hotkey lost");}
                catch(InvalidOperationException e) when(e.Message=="HOTKEY_BUSY"){Check(true,"custom Windows hotkey registration and conflict preserve original binding");}
                owner.SetHotkey("Ctrl+Alt+Shift+F22","Ctrl+Alt+Shift+F21");
                SendMessageW(ownerWindow.Handle,0x312,0x4341,0);SendMessageW(ownerWindow.Handle,0x312,0x4342,0);
                Check(opened==1 && cycled==1,"independent global messages open CAM or switch profiles");
                owner.SetHotkey("Ctrl+Alt+Shift+F21","Ctrl+Alt+Shift+F22");
                SendMessageW(ownerWindow.Handle,0x312,0x4341,0);
                Check(opened==1 && cycled==2,"swap both bindings without losing their registration");
                try{owner.SetHotkey("Ctrl+Alt+F22","Alt+Ctrl+F22");throw new Exception("Duplicate hotkey accepted");}
                catch(InvalidOperationException e) when(e.Message=="HOTKEY_DUPLICATE"){}
            }
            Click(shell,"Развернуть");Check(shell.WindowState==WindowState.Maximized,"maximize caption command");
            Click(shell,"Восстановить окно");Check(shell.WindowState==WindowState.Normal,"restore caption command");
            Click(shell,"Добавить аккаунт", false);
            // The invoke is asynchronous. A second callback operates inside WPF's modal dispatcher.
            string? dialogError=null;
            app.Dispatcher.BeginInvoke(new Action(()=>{
                try
                {
                    var dialog=app.Windows.Cast<Window>().Single(w=>w!=shell);
                    Nodes<ComboBox>(dialog).Single().SelectedItem="Основной аккаунт Codex";
                    Nodes<TextBox>(dialog).Single(f=>AutomationProperties.GetName(f)=="Название профиля").Text="Smoke";Nodes<CheckBox>(dialog).Single().IsChecked=false;
                    Click(dialog,"Выбор аватара",false);
                    app.Dispatcher.BeginInvoke(new Action(()=>{
                        var picker=app.Windows.Cast<Window>().Single(w=>w.Owner==dialog);
                        Click(picker,"Эмодзи");Click(picker,"Инженерия");Capture(picker,args,"emoji");Click(picker,"⚙️",false);
                    }),DispatcherPriority.ApplicationIdle);
                    Pump();
                    Click(dialog,"Сохранить",false);
                }
                catch(Exception ex){dialogError=ex.GetType().Name;app.Windows.Cast<Window>().FirstOrDefault(w=>w!=shell)?.Close();}
            }),DispatcherPriority.ApplicationIdle);
            Pump();
            if(dialogError!=null || store.Read().Profiles.Single() is not {Name:"Smoke",Avatar:"⚙️"})throw new Exception("Profile editor failed: "+dialogError);
            Console.WriteLine("PASS add current Windows profile through WPF dialog");
            Click(shell,"Добавить аккаунт",false);
            app.Dispatcher.BeginInvoke(new Action(()=>{
                var editor=app.Windows.Cast<Window>().Single(w=>w.Owner==shell);
                Nodes<TextBox>(editor).Single(f=>AutomationProperties.GetName(f)=="Название профиля").Text="Second Codex";
                Nodes<CheckBox>(editor).Single().IsChecked=false;Click(editor,"Сохранить",false);
            }),DispatcherPriority.ApplicationIdle);Pump();
            var accounts=store.Read().Profiles;
            var second=accounts.Single(p=>p.CodexId.HasValue);
            Check(accounts.Count==2 && accounts.All(p=>p.Sid==second.Sid),"two Codex accounts in one Windows session through the editor");
            var model=(ShellViewModel)shell.DataContext;
            model.Select(second);Check(store.Read().Preferences.SelectedCodexId==second.CodexId && model.Current==second,"selected tray profile survives reload");
            Check(model.NextLocal()==accounts[0],"cycle wraps from last to first");
            model.Select(accounts.Single(p=>p.CodexId==null));
            Check(model.NextLocal()==second,"cycle selects next local profile");
            Click(shell,"Настройки");Click(shell,"Светлая");Click(shell,"Сохранить настройки");
            Click(shell,"Другие настройки");
            var selectors=Nodes<ComboBox>(shell).ToArray();Check(selectors.Length==2 && selectors[1].Items.Contains("Ctrl + Alt + N"),"separate shortcut for cycling through accounts");var keys=selectors[0];Check(keys.Items.Count==4 && keys.Items.Contains("Своё сочетание…"),"shortcut presets plus custom capture");
            Check(Nodes<Button>(shell).Any(b=>Equals(b.Content,"Проверить обновления")),"release check reachable from settings");
            Capture(shell,args,"light");
            Click(shell,"Назад к настройкам");Click(shell,"Тёмная");Click(shell,"Сохранить настройки");Click(shell,"Другие настройки");
            Capture(shell,args,"dark");Click(shell,"Назад к настройкам");Click(shell,"Перенос между устройствами");
            Check(Nodes<Button>(shell).Any(b=>Equals(b.Content,"Импорт пакета…")),"package transfer reachable");
            Click(shell,"Настройки");
            Check(store.HasBackup,"settings edit creates backup");
            Click(shell,"Диагностика");
            Check(Nodes<TextBlock>(shell).Any(x=>x.Text=="Способ установки"),"diagnostic page renders");
            Click(shell,"История");
            Check(Nodes<TextBlock>(shell).Any(x=>x.Text=="Личная история") && store.Read().Preferences.HistoryPath==null,"shared history opt-in is disabled on first use");
            var archivePath=Path.Combine(root,"team.camhistory");
            const string phrase="UI acceptance test phrase";
            const string sample="CAM RC3 • Привет & a+b=100% #? 🚀\nВторая строка";
            string longSample="CAM RC3 long\n"+string.Concat(Enumerable.Repeat("Код & 12% + 🚀. ",3500))+"\nEnd of draft";
            using(var source=SharedHistory.Open(archivePath,phrase,true))
            {
                source.Add("Long entry",longSample);
                source.Add("Selected entry",sample);
                source.Add("Shared chat","Review the project decisions");
            }
            var vm=(ShellViewModel)shell.DataContext;
            vm.Apply(vm.State with {Preferences=vm.State.Preferences with {HistoryPath=archivePath}});
            Pump();
            Nodes<PasswordBox>(shell).Single().Password=phrase;
            Click(shell,"Разблокировать");
            var until=DateTime.UtcNow.AddSeconds(15);
            while(!Nodes<TextBox>(shell).Any(b=>b.IsReadOnly && b.Text=="Review the project decisions") && DateTime.UtcNow<until)
            {Pump();Thread.Sleep(30);}
            Check(Nodes<TextBox>(shell).Any(b=>b.IsReadOnly && b.Text=="Review the project decisions"),"unlock and display shared transcript in WPF");
            Nodes<ComboBox>(shell).Single().SelectedIndex=1;
            Pump();
            Check(Nodes<Button>(shell).Single(b=>Equals(b.Content,"Продолжить в Codex")).IsEnabled &&
                Nodes<TextBox>(shell).Any(b=>b.IsReadOnly && b.Text.ReplaceLineEndings("\n")==sample),"continue action available for selected archive entry");
            var previousHome=Environment.GetEnvironmentVariable("CODEX_HOME");
            try
            {
                Environment.SetEnvironmentVariable("CODEX_HOME","invalid-relative-path");
                Click(shell,"Продолжить в Codex");
                Check(Nodes<TextBlock>(shell).Any(t=>t.Text.StartsWith("Каталог Codex перенаправлен")),
                    "blocked draft launch shows specific inline status");
            }
            finally { Environment.SetEnvironmentVariable("CODEX_HOME",previousHome); }
            if(args.Contains("--live-draft"))
            {
                int targetPid=0;
                int targetArg=Array.IndexOf(args,"--target-account");
                if(targetArg>=0){
                    var target=Guid.Parse(args[targetArg+1]);targetPid=int.Parse(args[targetArg+2]);
                    var recipient=second with {CodexId=target};
                    vm.Put(recipient,false);vm.Select(recipient);Pump();
                    Nodes<ComboBox>(shell).Single().SelectedIndex=1;Pump();
                }
                Click(shell,"Продолжить в Codex");
                CheckDraft(shell,sample,targetPid);
                Nodes<ComboBox>(shell).Single().SelectedIndex=2;
                Click(shell,"Продолжить в Codex");
                CheckDraft(shell,longSample,targetPid);
            }
            Click(shell,"Архив проекта");
            var menu=Nodes<Button>(shell).Single(b=>Equals(b.Content,"Архив проекта")).ContextMenu;
            var detach=menu.Items.OfType<MenuItem>().Single(i=>Equals(i.Header,"Оставить личную историю"));
            detach.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));menu.IsOpen=false;Pump();
            Check(store.Read().Preferences.HistoryPath==null && File.Exists(archivePath),"private mode detaches archive and preserves shared history");
            Click(shell,"Профили");shell.Close();Pump();Check(!shell.IsVisible,"close to tray");
            shell.Reveal();Pump();Check(shell.IsVisible,"reopen from tray command");
            return 0;
        }
        finally{app.Shutdown();if(Directory.Exists(root))Directory.Delete(root,true);}
    }
    static void Capture(Window window,string[] args,string theme)
    {
        if(!args.Contains("--preview"))return;
        var view=(FrameworkElement)window.Content;view.UpdateLayout();
        var pixels=new System.Windows.Media.Imaging.RenderTargetBitmap((int)Math.Ceiling(view.ActualWidth),(int)Math.Ceiling(view.ActualHeight),96,96,PixelFormats.Pbgra32);pixels.Render(view);
        var encoder=new System.Windows.Media.Imaging.PngBitmapEncoder();encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(pixels));
        using var file=File.Create(Path.Combine(Path.GetTempPath(),"cam-rc4-"+theme+".png"));encoder.Save(file);
    }
    static void Check(bool ok,string name){if(!ok)throw new Exception(name);Console.WriteLine("PASS "+name);}
    static void CheckDraft(Window shell,string sample,int targetPid)
    {
        var until=DateTime.UtcNow.AddSeconds(65);
        bool success=false;
        while(DateTime.UtcNow<until)
        {
            Pump();
            var labels=Nodes<TextBlock>(shell).Select(t=>t.Text).ToArray();
            success=labels.Contains("Черновик открыт в Codex.");
            if(success)break;
            if(labels.Any(s=>s.StartsWith("Поле нового чата") || s.StartsWith("Проверьте черновик") ||
                s.StartsWith("Не удалось открыть черновик")))throw new Exception("Transfer failed: "+labels.First(s=>s.StartsWith("Поле нового чата") || s.StartsWith("Проверьте черновик") || s.StartsWith("Не удалось открыть черновик")));
            Thread.Sleep(150);
        }
        Check(success,"manager confirmed transfer without a warning");
        var pkg=WindowsDesktop.Find()??throw new Exception("Desktop is required");
        var limit=DateTime.UtcNow.AddSeconds(35);
        while(DateTime.UtcNow<limit)
        {
            Pump();
            foreach(var process in WindowsDesktop.Running(pkg))
            using(process)
            {
                if(process.MainWindowHandle==IntPtr.Zero || (targetPid!=0 && process.Id!=targetPid))continue;
                var window=AutomationElement.FromHandle(process.MainWindowHandle);
                var edits=window.FindAll(TreeScope.Descendants,new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Edit));
                foreach(AutomationElement edit in edits)
                {
                    if(edit.TryGetCurrentPattern(ValuePattern.Pattern,out var pattern) &&
                        pattern is ValuePattern value && !value.Current.IsReadOnly &&
                        value.Current.Value.ReplaceLineEndings("\n")==sample)
                    {
                        Thread.Sleep(350);
                        if(value.Current.Value.ReplaceLineEndings("\n")!=sample)continue;
                        // Clear only this test's exact synthetic draft; never invoke Send.
                        value.SetValue("");
                        // An empty Chromium composer can expose its placeholder as its value.
                        Check(SpinWait.SpinUntil(()=>!value.Current.Value.Contains("CAM RC3",StringComparison.Ordinal),
                            TimeSpan.FromSeconds(4)),"synthetic composer content verified and cleared");
                        return;
                    }
                }
            }
            Thread.Sleep(300);
        }
        throw new Exception("Expected text was not observed in the Desktop composer");
    }
    static void Pump()=>Application.Current.Dispatcher.Invoke(()=>{},DispatcherPriority.SystemIdle);
    static void Click(Window view,string title,bool pump=true)
    {
        var b=Nodes<Button>(view).First(x=>Equals(x.Content,title) || AutomationProperties.GetName(x)==title);
        ((IInvokeProvider)new ButtonAutomationPeer(b).GetPattern(PatternInterface.Invoke)!).Invoke();
        if(pump)Pump();
    }
    static IEnumerable<T> Nodes<T>(DependencyObject root) where T:DependencyObject
    {
        if(root is T match)yield return match;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)
            foreach(var child in Nodes<T>(VisualTreeHelper.GetChild(root,i)))yield return child;
    }
}
