using System.Windows.Input;

namespace AccountManager.Desktop;

internal static class Widgets
{
    public static SolidColorBrush Paint(string color) => new((Color)ColorConverter.ConvertFromString(color));
    public static void Theme(string theme)
    {
        bool dark = theme == "Dark" || (theme == "System" && Equals(Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize","AppsUseLightTheme",1),0));
        var res = Application.Current.Resources;
        foreach (var (key,light,night) in new[]{
            ("Paper","#F3F7F6","#0A1117"), ("Surface","#FFFFFF","#111D26"), ("Side","#EDF3EF","#0C151C"),
            ("Ink","#17352F","#EDF4F6"), ("Quiet","#526962","#A2B6C2"), ("Line","#C8D8D0","#2A3C48"), ("Accent","#087B62","#63E0BA"),
            ("Raised","#E8F0EB","#172630"), ("Selected","#D8EEE2","#17392F"), ("AccentInk","#FFFFFF","#092B21"),
            ("Hero","#E3F2E9","#122B27"), ("HeroLine","#A4CAB7","#326251")})
            res[key] = Paint(dark ? night : light);
    }
    public static TextBlock Text(string value, double size=14, string key="Ink")
    {
        var t = new TextBlock { Text=value, FontSize=size, TextWrapping=TextWrapping.Wrap, VerticalAlignment=VerticalAlignment.Center };
        t.SetResourceReference(TextBlock.ForegroundProperty,key);
        return t;
    }
    public static Button Button(string title, Action action, bool primary=false)
    {
        var b = new Button { Content=title };
        if (primary) { b.SetResourceReference(Control.BackgroundProperty,"Accent"); b.SetResourceReference(Control.ForegroundProperty,"AccentInk"); }
        b.Click += (_,_) => action();
        return b;
    }
    public static Border Card(UIElement child)
    {
        var b = new Border { Child=child, Padding=new Thickness(16), Margin=new Thickness(0,0,0,14), CornerRadius=new CornerRadius(10), BorderThickness=new Thickness(1) };
        b.SetResourceReference(Border.BackgroundProperty,"Surface");
        b.SetResourceReference(Border.BorderBrushProperty,"Line");
        return b;
    }
    public static void Title(Panel parent, string title)
    {
        var t=Text(title,31); t.FontWeight=FontWeights.SemiBold; t.Margin=new Thickness(0,0,0,18); parent.Children.Add(t);
    }
    public static ComboBox Choices(IEnumerable<string> values, string current)
    {
        return new ComboBox { ItemsSource=values.ToList(), SelectedItem=current, Margin=new Thickness(0,3,0,8), Padding=new Thickness(6), MinWidth=145, HorizontalAlignment=HorizontalAlignment.Left };
    }
    public static Window Dialog(Window owner,string title,StackPanel contents)
    {
        var scroller=new ScrollViewer{Content=contents,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};scroller.SetResourceReference(Control.BackgroundProperty,"Paper");
        var w=new Window { Owner=owner, Title=title, FontFamily=owner.FontFamily, FontSize=14, Content=scroller, SizeToContent=SizeToContent.Height, Width=Math.Min(620,SystemParameters.WorkArea.Width),
            MaxHeight=SystemParameters.WorkArea.Height, WindowStartupLocation=WindowStartupLocation.CenterOwner, ResizeMode=ResizeMode.NoResize };
        contents.Margin=new Thickness(24);var caption=Text(title,23);caption.FontWeight=FontWeights.SemiBold;caption.Margin=new Thickness(0,0,0,18);contents.Children.Add(caption);
        w.SetResourceReference(Window.BackgroundProperty,"Paper");
        w.PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Escape)w.Close();};
        return w;
    }
}
