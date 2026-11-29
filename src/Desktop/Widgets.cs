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
            ("Paper","#F6F7F5","#171A19"), ("Surface","#FFFFFF","#222725"), ("Side","#EEF1EE","#1B201E"),
            ("Ink","#1C2823","#F1F6F3"), ("Quiet","#53655D","#B0C2B8"), ("Line","#D3DED7","#3A4941"), ("Accent","#167453","#75DEAD")})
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
        if (primary) { b.Background=Paint("#176D4F"); b.Foreground=Brushes.White; }
        b.Click += (_,_) => action();
        return b;
    }
    public static Border Card(UIElement child)
    {
        var b = new Border { Child=child, Padding=new Thickness(16), Margin=new Thickness(0,0,0,9), CornerRadius=new CornerRadius(10), BorderThickness=new Thickness(1) };
        b.SetResourceReference(Border.BackgroundProperty,"Surface");
        b.SetResourceReference(Border.BorderBrushProperty,"Line");
        return b;
    }
    public static void Title(Panel parent, string title)
    {
        var t=Text(title,27); t.FontWeight=FontWeights.SemiBold; t.Margin=new Thickness(0,0,0,18); parent.Children.Add(t);
    }
    public static ComboBox Choices(IEnumerable<string> values, string current)
    {
        return new ComboBox { ItemsSource=values.ToList(), SelectedItem=current, Margin=new Thickness(0,3,0,8), Padding=new Thickness(6), MinWidth=145, HorizontalAlignment=HorizontalAlignment.Left };
    }
    public static Window Dialog(Window owner,string title,StackPanel contents)
    {
        var w=new Window { Owner=owner, Title=title, Content=contents, SizeToContent=SizeToContent.Height, Width=430,
            MaxHeight=SystemParameters.WorkArea.Height, WindowStartupLocation=WindowStartupLocation.CenterOwner, ResizeMode=ResizeMode.NoResize };
        contents.Margin=new Thickness(24);
        w.SetResourceReference(Window.BackgroundProperty,"Paper");
        w.PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Escape)w.Close();};
        return w;
    }
}
