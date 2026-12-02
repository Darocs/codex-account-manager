namespace AccountManager.Desktop;

internal static class Entry
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (args.SequenceEqual(["--uninstall-startup"])) { Integration.ForgetOwnedStartup(); return 0; }
        bool shortcutReady = DesktopShortcut.EnsureForLaunch(args);
        var host = new WindowsDesktop();
        string id = "CodexAccountManager." + host.CurrentSid;
        bool openSelected=args.SequenceEqual(["--open-selected"]);
        string selectedEvent=@"Local\"+id+".open-selected";
        using var mutex = new Mutex(true, @"Global\" + id, out bool first);
        if (!first)
        {
            string name=openSelected?selectedEvent:@"Local\"+id+".show";
            for(int attempt=0;attempt<40;attempt++){
                if(EventWaitHandle.TryOpenExisting(name,out var existing)){
                    using(existing)existing.Set();
                    return 0;
                }
                Thread.Sleep(50);
            }
            return 1;
        }
        using var show = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\" + id + ".show");
        using var selected=new EventWaitHandle(false,EventResetMode.AutoReset,selectedEvent);
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var store = new CatalogStore(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CodexAccountManager"));
        try
        {
            Catalog catalog;
            try { catalog = store.Read(); }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or InvalidDataException)
            {
                if (!store.HasBackup || MessageBox.Show("Каталог профилей недоступен. Восстановить предыдущую копию?", "Codex Account Manager",
                    MessageBoxButton.YesNo,MessageBoxImage.Warning) != MessageBoxResult.Yes) throw;
                catalog = store.ReadBackup();
                store.Save(catalog);
            }
            using var window = new Shell(store, catalog, host);
            app.MainWindow = window;
            var registration = ThreadPool.RegisterWaitForSingleObject(show, (_,_) => window.Dispatcher.InvokeAsync(window.Reveal), null, Timeout.Infinite,false);
            var launch=ThreadPool.RegisterWaitForSingleObject(selected,(_,_)=>window.Dispatcher.InvokeAsync(window.LaunchSelected),null,Timeout.Infinite,false);
            try
            {
                if(openSelected)window.Dispatcher.InvokeAsync(window.LaunchSelected);
                else window.Start(args.Contains("--login"));
                if(!shortcutReady)window.ShortcutUnavailable();
                return app.Run();
            }
            finally { registration.Unregister(null);launch.Unregister(null); }
        }
        catch
        {
            MessageBox.Show("Менеджер не смог открыть каталог или окно. Проверьте доступ к каталогу %LOCALAPPDATA%\\CodexAccountManager.", "Codex Account Manager");
            return 1;
        }
    }
}
