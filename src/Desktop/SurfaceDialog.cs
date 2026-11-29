using System.Windows.Automation;
using System.Windows.Input;
using static AccountManager.Desktop.Widgets;

namespace AccountManager.Desktop;

internal sealed class SurfaceDialog : Window
{
    internal StackPanel Actions { get; } = new() { Orientation=Orientation.Horizontal, HorizontalAlignment=HorizontalAlignment.Right };
    private readonly Border sheet;

    internal double SheetOffset { set=>sheet.RenderTransform=new TranslateTransform(0,value); }

    internal SurfaceDialog(Window owner,string title,StackPanel contents,double width,double height)
    {
        Owner=owner; DataContext=owner.DataContext; Title=title; ShowInTaskbar=false;
        WindowStyle=WindowStyle.None; ResizeMode=ResizeMode.NoResize; AllowsTransparency=true;
        Background=Brushes.Transparent; FontFamily=owner.FontFamily; FontSize=14;
        WindowStartupLocation=WindowStartupLocation.Manual;
        var ownerContent=(FrameworkElement)owner.Content;
        var position=ownerContent.PointToScreen(new Point(0,0));
        var transform=PresentationSource.FromVisual(owner)!.CompositionTarget!.TransformFromDevice;
        var origin=transform.Transform(position); Left=origin.X; Top=origin.Y;
        Width=ownerContent.ActualWidth;Height=ownerContent.ActualHeight;
        var shade=new Grid{Background=Paint("#AB000000")};Content=shade;
        var grid=new Grid();
        grid.RowDefinitions.Add(new(){Height=new GridLength(68)});grid.RowDefinitions.Add(new());grid.RowDefinitions.Add(new(){Height=GridLength.Auto});
        sheet=new Border{Child=grid,CornerRadius=new CornerRadius(14),BorderThickness=new Thickness(1),MaxWidth=width,
            Margin=new Thickness(10),HorizontalAlignment=HorizontalAlignment.Stretch,VerticalAlignment=VerticalAlignment.Center};
        if(height>0)sheet.Height=Math.Min(height,Math.Max(1,Height-20));
        sheet.MaxHeight=Math.Max(1,Height-20);sheet.SetResourceReference(Border.BackgroundProperty,"Surface");sheet.SetResourceReference(Border.BorderBrushProperty,"Line");shade.Children.Add(sheet);
        string close=(DataContext as ShellViewModel)?.T("Закрыть","Close")??"Close";
        var x=Button("×",Close);x.Width=36;x.Height=36;x.Padding=new Thickness(0);x.Margin=new Thickness(0);x.FontSize=16;x.Foreground=(Brush)FindResource("Quiet");x.Background=Brushes.Transparent;x.BorderBrush=Brushes.Transparent;
        x.ToolTip=close;AutomationProperties.SetName(x,close);
        var header=new DockPanel{Margin=new Thickness(24,0,20,0)};DockPanel.SetDock(x,Dock.Right);header.Children.Add(x);
        var caption=Text(title,23);caption.FontWeight=FontWeights.SemiBold;header.Children.Add(caption);
        var head=new Border{Child=header,BorderThickness=new Thickness(0,0,0,1)};head.SetResourceReference(Border.BorderBrushProperty,"Line");grid.Children.Add(head);
        contents.Margin=new Thickness(24,20,24,18);var scroll=new ScrollViewer{Content=contents,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};Grid.SetRow(scroll,1);grid.Children.Add(scroll);
        var foot=new Border{Child=Actions,BorderThickness=new Thickness(0,1,0,0),Padding=new Thickness(20,15,24,16)};
        foot.SetResourceReference(Border.BorderBrushProperty,"Line");Grid.SetRow(foot,2);grid.Children.Add(foot);
        Loaded+=(_,_)=>{if(Actions.Children.Count==0)foot.Visibility=Visibility.Collapsed;};
        PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Escape && !IsDropDownOpen()){e.Handled=true;Close();}};
        if(owner is SurfaceDialog prior){
            Loaded+=(_,_)=>((UIElement)prior.Content).Visibility=Visibility.Hidden;
            Closed+=(_,_)=>((UIElement)prior.Content).Visibility=Visibility.Visible;
        }
    }

    private bool IsDropDownOpen()=>Keyboard.FocusedElement is ComboBox {IsDropDownOpen:true};

    internal void ActionButton(Button button,double width)
    {
        button.Width=width;button.Height=38;button.Margin=new Thickness(10,0,0,0);Actions.Children.Add(button);
    }
}
