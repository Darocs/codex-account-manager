using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Media;
using System.Windows.Threading;
using AccountManager.Core;
using AccountManager.Desktop;
using AccountManager.Windows;

internal static class Program
{
    [STAThread] static int Main()
    {
        string root=Path.Combine(Path.GetTempPath(),"cam-ui-"+Guid.NewGuid().ToString("N"));
        var app=new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
        var store=new CatalogStore(root);
        try
        {
            using var shell=new Shell(store,Catalog.Empty,new WindowsDesktop());
            app.MainWindow=shell;shell.Start(false); Pump();
            Click(shell,"Добавить аккаунт", false);
            // The invoke is asynchronous. A second callback operates inside WPF's modal dispatcher.
            string? dialogError=null;
            app.Dispatcher.BeginInvoke(new Action(()=>{
                try
                {
                    var dialog=app.Windows.Cast<Window>().Single(w=>w!=shell);
                    var fields=Nodes<TextBox>(dialog).ToArray();
                    fields[1].Text="Smoke";Nodes<CheckBox>(dialog).Single().IsChecked=false;
                    Click(dialog,"Сохранить",false);
                }
                catch(Exception ex){dialogError=ex.GetType().Name;app.Windows.Cast<Window>().FirstOrDefault(w=>w!=shell)?.Close();}
            }),DispatcherPriority.ApplicationIdle);
            Pump();
            if(dialogError!=null || store.Read().Profiles.Single().Name!="Smoke")throw new Exception("Profile editor failed: "+dialogError);
            Console.WriteLine("PASS add current Windows profile through WPF dialog");
            Click(shell,"Настройки");Click(shell,"Сохранить настройки");
            Check(store.HasBackup,"settings edit creates backup");
            Click(shell,"Диагностика");
            Check(Nodes<TextBlock>(shell).Any(x=>x.Text.Contains("Процессы Desktop")),"diagnostic page renders");
            Click(shell,"Профили");shell.Close();Pump();Check(!shell.IsVisible,"close to tray");
            shell.Reveal();Pump();Check(shell.IsVisible,"reopen from tray command");
            return 0;
        }
        finally{app.Shutdown();if(Directory.Exists(root))Directory.Delete(root,true);}
    }
    static void Check(bool ok,string name){if(!ok)throw new Exception(name);Console.WriteLine("PASS "+name);}
    static void Pump()=>Application.Current.Dispatcher.Invoke(()=>{},DispatcherPriority.SystemIdle);
    static void Click(Window view,string title,bool pump=true)
    {
        var b=Nodes<Button>(view).First(x=>Equals(x.Content,title));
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
