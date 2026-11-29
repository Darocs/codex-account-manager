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
        using var mutex = new Mutex(true, @"Global\" + id, out bool first);
        if (!first)
        {
            if (EventWaitHandle.TryOpenExisting(@"Local\" + id + ".show", out var existing))
                using (existing) existing.Set();
            return 0;
        }
        using var show = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\" + id + ".show");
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
            try
            {
                window.Start(args.Contains("--login"));
                if(!shortcutReady)window.ShortcutUnavailable();
                return app.Run();
            }
            finally { registration.Unregister(null); }
        }
        catch
        {
            MessageBox.Show("Менеджер не смог открыть каталог или окно. Проверьте доступ к каталогу %LOCALAPPDATA%\\CodexAccountManager.", "Codex Account Manager");
            return 1;
        }
    }
}
