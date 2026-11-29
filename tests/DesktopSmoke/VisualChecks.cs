using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using AccountManager.Core;
using AccountManager.Desktop;
using AccountManager.Windows;

internal static partial class Program
{
    private static void VerifyDesign(string root,string output)
    {
        Directory.CreateDirectory(output);
        var host=new WindowsDesktop();var store=new CatalogStore(root);
        string file=Path.Combine(root,"project.camhistory");const string phrase="visual acceptance only";
        using(var data=SharedHistory.Open(file,phrase,true))data.Add("Подготовка к выпуску","Проверили сборку приложения и запуск из трея.\n\nСледующий шаг — сверить настройки рабочего профиля.");
        var profiles=new List<Profile>{
            new(host.CurrentSid,"Организация","#28634F","О"),
            new("S-1-5-21-1-2-3-1002","Личный","#3B6296","Л"),
            new("S-1-5-21-1-2-3-1003","Проектный","#81599A","П")};
        var state=Catalog.Empty with {Profiles=profiles,Preferences=new(){HistoryPath=file,Appearance=new("Dark","ru")}};
        store.Save(state);
        using var shell=new Shell(store,state,host);
        Application.Current.MainWindow=shell;shell.Start(false);Pump();
        var vm=(ShellViewModel)shell.DataContext;
        void Shot(Window view,string name){
            Pump();var main=(FrameworkElement)shell.Content;main.UpdateLayout();
            var size=new Rect(0,0,main.ActualWidth,main.ActualHeight);
            var scene=new DrawingVisual();
            using(var dc=scene.RenderOpen()){
                dc.DrawRectangle(new VisualBrush(main),null,size);
                if(view!=shell)dc.DrawRectangle(new VisualBrush((Visual)view.Content),null,size);
                foreach(var combo in Nodes<ComboBox>(view).Where(c=>c.IsDropDownOpen)){
                    if(combo.Template.FindName("PART_Popup",combo) is not Popup {Child:FrameworkElement popup} || !popup.IsVisible)continue;
                    var from=main.PointFromScreen(popup.PointToScreen(new Point()));
                    dc.DrawRectangle(new VisualBrush(popup),null,new Rect(from,new Size(popup.ActualWidth,popup.ActualHeight)));
                }
            }
            var bitmap=new RenderTargetBitmap((int)Math.Round(size.Width),(int)Math.Round(size.Height),96,96,PixelFormats.Pbgra32);bitmap.Render(scene);
            var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));using var target=File.Create(Path.Combine(output,name+".png"));encoder.Save(target);
        }
        foreach(string theme in new[]{"Dark","Light"}){
            vm.Apply(state with {Preferences=state.Preferences with {Appearance=new(theme,"ru")}});Pump();Click(shell,"Профили");Shot(shell,theme+"-profiles");
            Click(shell,"Добавить аккаунт",false);Exception? failure=null;
            Application.Current.Dispatcher.BeginInvoke(new Action(()=>{
                var editor=Application.Current.Windows.Cast<Window>().Single(w=>w.Owner==shell);
                try{
                    var field=Nodes<TextBox>(editor).Single(b=>AutomationProperties.GetName(b)=="Название профиля");field.Text="Лаборатория";
                    var tile=Nodes<Button>(editor).Single(b=>AutomationProperties.GetName(b)=="Выбор аватара");
                    var swatches=Nodes<Button>(editor).Where(b=>b.ToolTip is string s && s.StartsWith('#')).ToList();
                    Check(editor.WindowStyle==WindowStyle.None && Math.Abs(tile.ActualWidth-244)<1 && swatches.Count==6 && swatches.All(b=>Math.Abs(b.ActualWidth-34)<1),"profile sheet geometry, avatar tile and six swatches");
                    Check(tile.PointToScreen(new()).X<swatches[0].PointToScreen(new()).X,"palette is beside the avatar");
                    Shot(editor,theme+"-editor");Click(editor,"Выбор аватара",false);
                    Application.Current.Dispatcher.BeginInvoke(new Action(()=>{
                        var picker=Application.Current.Windows.Cast<Window>().Single(w=>w.Owner==editor);
                        try{
                            Check(AutomationProperties.GetName(Nodes<Button>(picker).Single(b=>AutomationProperties.GetName(b)=="А"))=="А","Cyrillic picker");
                            Shot(picker,theme+"-letters");Click(picker,"Латиница");Shot(picker,theme+"-latin");
                            Click(picker,"Эмодзи");
                            for(int k=0;k<Shell.WorkEmoji.Length;k++){Click(picker,Shell.WorkEmoji[k].Ru);Shot(picker,theme+"-emoji-"+k);}
                            Click(picker,"Назад",false);
                        }catch(Exception ex){failure=ex;picker.Close();}
                    }),DispatcherPriority.ApplicationIdle);Pump();
                    Click(editor,"Отмена",false);
                }catch(Exception ex){failure=ex;editor.Close();}
            }),DispatcherPriority.ApplicationIdle);Pump();
            if(failure!=null)throw failure;
            Click(shell,"Настройки");Shot(shell,theme+"-settings");
            shell.Height=550;Pump();
            var scroll=Nodes<ScrollViewer>(shell).First(v=>v.ScrollableHeight>0 && v.ComputedVerticalScrollBarVisibility==Visibility.Visible);
            var bar=Nodes<ScrollBar>(scroll).First(b=>b.Orientation==Orientation.Vertical && b.IsVisible);
            Check(Math.Abs(bar.ActualWidth-12)<1 && Nodes<Thumb>(bar).Any(),$"themed scrollbar (width {bar.ActualWidth}, desired {bar.Width}, thumbs {Nodes<Thumb>(bar).Count()}, panel {scroll.ActualWidth})");
            scroll.ScrollToBottom();Pump();Check(scroll.VerticalOffset>0,"settings panel scrolls to the last row");
            Shot(shell,theme+"-settings-scroll");scroll.ScrollToTop();shell.Height=720;Pump();
            Click(shell,"Другие настройки");Shot(shell,theme+"-advanced");
            var selector=Nodes<ComboBox>(shell).Single();selector.IsDropDownOpen=true;Pump();Shot(shell,theme+"-shortcuts");selector.IsDropDownOpen=false;selector.SelectedIndex=3;Shot(shell,theme+"-custom");
            Click(shell,"Назад к настройкам");Click(shell,"Перенос между устройствами");Shot(shell,theme+"-transfer");
            var choices=new List<ExportChoice>{new("chat","План проекта",()=>new("chat","План проекта")),new("skill","Проверка документа",()=>new("skill","Проверка документа")),new("mcp","Документация",()=>new("mcp","Документация")),new("plugin","Каталог команды",()=>new("plugin","Каталог команды"))};
            foreach(bool import in new[]{false,true}){
                var selection=shell.SelectTransferItems(import,choices);Shot(shell,theme+(import?"-import":"-export"));
                Click(shell,"Назад к настройкам");Pump();Check(selection.IsCompletedSuccessfully && selection.Result.Count==0,"leaving transfer selection cancels cleanly");Click(shell,"Перенос между устройствами");
            }
            Click(shell,"Диагностика");Shot(shell,theme+"-diagnostics");Click(shell,"История");
            if(Nodes<PasswordBox>(shell).FirstOrDefault() is {} password){
                password.Password=phrase;Click(shell,"Разблокировать");
                var timeout=DateTime.UtcNow.AddSeconds(15);
                while(!Nodes<Button>(shell).Any(b=>Equals(b.Content,"Продолжить в Codex")) && DateTime.UtcNow<timeout){Pump();Thread.Sleep(50);}
            }
            Check(Nodes<Button>(shell).Any(b=>Equals(b.Content,"Добавить запись")),"history card with add-entry action");Shot(shell,theme+"-history");
        }
    }
}
