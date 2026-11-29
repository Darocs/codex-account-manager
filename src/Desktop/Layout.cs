using System.Reflection;
using System.Windows.Automation;
using System.Windows.Shell;
using System.Windows.Media.Imaging;
using static AccountManager.Desktop.Widgets;
namespace AccountManager.Desktop;

internal sealed partial class Shell
{
    internal static string VersionText => typeof(Shell).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0];
    private string VersionLabel => VersionText.Replace("-rc.",T(" · Кандидат на выпуск "," · Release candidate "));

    private readonly TextBlock captionVersion=Text("",12,"Quiet"), localMode=Text("",12,"Quiet");
    private readonly Button[] captions=new Button[3];
    private void BuildLayout()
    {
        WindowChrome.SetWindowChrome(this,new WindowChrome {CaptionHeight=51,ResizeBorderThickness=SystemParameters.WindowResizeBorderThickness, GlassFrameThickness=new Thickness(0), CornerRadius=new CornerRadius(0), UseAeroCaptionButtons=false});
        var grid=new Grid();grid.SetResourceReference(Panel.BackgroundProperty,"Paper");Content=grid;
        grid.RowDefinitions.Add(new(){Height=new GridLength(52)});grid.RowDefinitions.Add(new());
        grid.ColumnDefinitions.Add(new(){Width=new GridLength(198)});grid.ColumnDefinitions.Add(new());
        var bar=new DockPanel();bar.SetResourceReference(BackgroundProperty,"Side");
        var top=new Border{Child=bar,BorderThickness=new Thickness(0,0,0,1)};top.SetResourceReference(Border.BorderBrushProperty,"Line");Grid.SetColumnSpan(top,2);grid.Children.Add(top);
        var commands=new StackPanel{Orientation=Orientation.Horizontal};DockPanel.SetDock(commands,Dock.Right);bar.Children.Add(commands);
        for(int i=0;i<3;i++)
        {
            int index=i;
            var button=Button("",()=>{if(index==0)SystemCommands.MinimizeWindow(this);else if(index==2)Close();else if(WindowState==WindowState.Maximized)SystemCommands.RestoreWindow(this);else SystemCommands.MaximizeWindow(this);});
            captions[i]=button;button.Width=46;button.Margin=new Thickness(0);button.Padding=new Thickness(0);
            button.Background=Brushes.Transparent;button.BorderBrush=Brushes.Transparent;button.FontFamily=new FontFamily("Segoe MDL2 Assets");button.FontSize=10;
            WindowChrome.SetIsHitTestVisibleInChrome(button,true);commands.Children.Add(button);
        }
        var brand=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(17,0,8,0)};
        var brandIcon=new IconBitmapDecoder(new Uri("pack://application:,,,/CodexAccountManager;component/manager.ico"),BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad);
        brand.Children.Add(new Image{Width=30,Height=30,Source=brandIcon.Frames.OrderBy(f=>Math.Abs(f.PixelWidth-32)).First()});
        var title=Text(Title,16);title.FontWeight=FontWeights.SemiBold;title.Margin=new Thickness(10,0,18,0);brand.Children.Add(title);
        brand.Children.Add(captionVersion);
        var brandMenu=new ContextMenu();
        void Command(string label,Action invoke){var m=new MenuItem{Header=label};m.Click+=(_,_)=>invoke();brandMenu.Items.Add(m);}
        void PopulateMenu(){brandMenu.Items.Clear();Command(T("Подробная диагностика","Diagnostic details"),TechnicalDetails);Command(T("Лицензии компонентов","Third-party notices"),Notices);Command(T("Выйти из менеджера","Quit manager"),Quit);}
        PopulateMenu();
        var appMenu=Button("",()=>{PopulateMenu();brandMenu.IsOpen=true;});appMenu.Content=brand;appMenu.ContextMenu=brandMenu;brandMenu.PlacementTarget=appMenu;
        appMenu.ContextMenuOpening+=(_,_)=>PopulateMenu();
        appMenu.HorizontalAlignment=HorizontalAlignment.Left;appMenu.Background=Brushes.Transparent;appMenu.BorderThickness=new Thickness(0);appMenu.Padding=new Thickness(0);appMenu.Margin=new Thickness(0);
        appMenu.ToolTip=T("Меню приложения","Application menu");AutomationProperties.SetName(appMenu,T("Меню приложения","Application menu"));WindowChrome.SetIsHitTestVisibleInChrome(appMenu,true);bar.Children.Add(appMenu);
        StateChanged+=(_,_)=>UpdateCaption();
        var rail=new DockPanel();
        var foot=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(24,0,0,22)};
        var dot=Text("●",12,"Accent");dot.Margin=new Thickness(0,0,9,0);foot.Children.Add(dot);foot.Children.Add(localMode);DockPanel.SetDock(foot,Dock.Bottom);rail.Children.Add(foot);rail.Children.Add(nav);
        var side=new Border{Child=rail,Padding=new Thickness(0,34,12,12),BorderThickness=new Thickness(0,1,1,0)};
        side.SetResourceReference(Border.BackgroundProperty,"Side");side.SetResourceReference(Border.BorderBrushProperty,"Line");Grid.SetRow(side,1);grid.Children.Add(side);
        var right=new DockPanel{Margin=new Thickness(32,34,35,33)};Grid.SetColumn(right,1);Grid.SetRow(right,1);grid.Children.Add(right);
        status.Margin=new Thickness(0,6,0,0);DockPanel.SetDock(status,Dock.Bottom);right.Children.Add(status);
        var statusStyle=new Style(typeof(TextBlock));var empty=new Trigger{Property=TextBlock.TextProperty,Value=""};empty.Setters.Add(new Setter(VisibilityProperty,Visibility.Collapsed));statusStyle.Triggers.Add(empty);status.Style=statusStyle;
        DockPanel.SetDock(footer,Dock.Bottom);right.Children.Add(footer);
        right.Children.Add(new ScrollViewer{Style=(Style)FindResource("AppScrollViewer"),Content=page,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled});
    }
    private void UpdateCaption()
    {
        bool max=WindowState==WindowState.Maximized;
        string[] glyphs=["\uE921",max?"\uE923":"\uE922","\uE8BB"];
        string[] labels=[T("Свернуть","Minimize"), max?T("Восстановить окно","Restore window"):T("Развернуть","Maximize"),T("Закрыть","Close")];
        for(int i=0;i<3;i++){captions[i].Content=glyphs[i];captions[i].ToolTip=labels[i];AutomationProperties.SetName(captions[i],labels[i]);}
        captionVersion.FontWeight=FontWeights.Normal;captionVersion.FontSize=11;captionVersion.Text=VersionLabel;localMode.Text=T("Локальный режим","Local mode");
    }
    private FrameworkElement NavItem(int index,string title,string icon)
    {
        bool active=tab==index || (tab is 4 or 5) && index==1;
        var b=Button(title,()=>Navigate(index));
        b.BorderBrush=Brushes.Transparent;b.BorderThickness=new Thickness(0);b.Margin=new Thickness(12,4,0,4);b.Height=42;b.Padding=new Thickness(11,0,0,0);
        b.SetResourceReference(Control.BackgroundProperty,active?"Selected":"Side");b.HorizontalContentAlignment=HorizontalAlignment.Left;
        var body=new StackPanel{Orientation=Orientation.Horizontal};
        var path=new System.Windows.Shapes.Path{Data=(Geometry)FindResource("Icon"+icon),Width=20,Height=20,StrokeThickness=1.33,StrokeLineJoin=PenLineJoin.Round,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,VerticalAlignment=VerticalAlignment.Center};
        path.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty,active?"Accent":"Quiet");body.Children.Add(path);
        var text=Text(title,14,active?"Accent":"Quiet");text.Margin=new Thickness(10,0,0,0);text.FontWeight=active?FontWeights.SemiBold:FontWeights.Medium;body.Children.Add(text);
        b.Content=body;AutomationProperties.SetName(b,title);
        var row=new Grid();row.Children.Add(b);
        if(active){
            var mark=new Border{Width=3,Height=22,CornerRadius=new CornerRadius(1),HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Center,IsHitTestVisible=false};
            mark.SetResourceReference(Border.BackgroundProperty,"Accent");row.Children.Add(mark);
        }
        return row;
    }
}
