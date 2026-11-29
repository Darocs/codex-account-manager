using System.Windows.Automation;
using System.Windows.Media.Imaging;
using static AccountManager.Desktop.Widgets;
namespace AccountManager.Desktop;

internal sealed partial class Shell
{
    internal static readonly (string Ru,string En,string Symbols)[] WorkEmoji=[
        ("Документы","Documents","📄 📃 📑 📝 📋 📁 📂 🗂️ 🗃️ 🗄️ 🗒️ 📎 🖇️ 📚 🔖 ✏️ 🖊️ 🖋️"),
        ("Разработка","Development","💻 🖥️ ⌨️ 🖱️ 💾 💿 🖨️ 🔌 🔋 📡 🌐 📱 🧩 🐛 🧮 📟"),
        ("Инженерия","Engineering","📐 📏 🧰 🔧 🪛 🔩 ⚙️ 🛠️ 🔨 🗜️ 🧲 ⚡ 🦺 👷 🏗️ 🏭 🧱 🪜"),
        ("Связь","Communication","📧 ✉️ 📨 📩 📬 📮 ☎️ 📞 🎙️ 🎧 📢 📣 💬 🗨️ 🤝"),
        ("Планирование","Planning","📅 🗓️ ⏰ ⏱️ ⏳ 📊 📈 📉 🎯 📌 📍 ✅ ☑️ 🏷️ 💼 🧾 🗺️ 🚩"),
        ("Исследования","Research","🔍 🔎 🔬 🔭 🧪 🧫 🧬 ⚗️ 🧑‍🔬 🛰️ 🌡️ 📸 💡 🧠 🧑‍🏫 🎓")
    ];
    private static readonly Lazy<BitmapSource> Atlas=new(()=>new BitmapImage(new Uri("pack://application:,,,/CodexAccountManager;component/work-emoji.png")));
    internal static FrameworkElement AvatarGraphic(string value,double size)
    {
        for(int row=0;row<WorkEmoji.Length;row++){
            int col=Array.IndexOf(WorkEmoji[row].Symbols.Split(' '),value);
            if(col<0)continue;
            return new Image {Width=size,Height=size,Source=new CroppedBitmap(Atlas.Value,new Int32Rect(col*72,row*72,72,72))};
        }
        var glyph=Text(value,size);glyph.FontFamily=new FontFamily("Segoe UI, Segoe UI Emoji");glyph.HorizontalAlignment=HorizontalAlignment.Center;return glyph;
    }
    private static Border Badge(string symbol,string color,double size)
    {
        var face=AvatarGraphic(symbol,Math.Round(size*.45));
        if(face is TextBlock letter){letter.Foreground=Brushes.White;letter.FontWeight=FontWeights.SemiBold;}
        return new Border{Width=size,Height=size,Background=Paint(color),CornerRadius=new CornerRadius(size*.27),Child=face,VerticalAlignment=VerticalAlignment.Center};
    }
    private void ChooseAvatar(Window owner,string current,Action<string> choose)
    {
        var body=new StackPanel();var dialog=Dialog(owner,T("Выбор аватара","Choose an avatar"),body,538,500);
        dialog.ActionButton(Button(T("Назад","Back"),dialog.Close),135);dialog.Actions.Margin=new Thickness(0,2,0,6);
        var tabs=new WrapPanel();body.Children.Add(tabs);
        var categories=new WrapPanel{Margin=new Thickness(0,14,0,0)};body.Children.Add(categories);
        var grid=new WrapPanel{Margin=new Thickness(0,17,0,0)};body.Children.Add(grid);
        var symbols=new List<(string Title,IEnumerable<string> Values)>
        {
            (T("Кириллица","Cyrillic"),"АБВГДЕЁЖЗИЙКЛМНОПРСТУФХЦЧШЩЪЫЬЭЮЯ".Select(c=>c.ToString())),
            (T("Латиница","Latin"),"ABCDEFGHIJKLMNOPQRSTUVWXYZ".Select(c=>c.ToString()))
        };
        symbols.AddRange(WorkEmoji.Select(g=>(T(g.Ru,g.En),g.Symbols.Split(' ').AsEnumerable())));
        void Display(int selected)
        {
            bool emoji=selected>=2;
            tabs.Children.Clear();categories.Children.Clear();grid.Children.Clear();
            foreach(var (title,pos) in new[]{(T("Буквы","Letters"),0),(T("Эмодзи","Emoji"),2)}){
                var mode=Segment(title,()=>Display(pos),emoji==(pos==2));mode.Width=145;mode.Height=38;mode.Margin=new Thickness(0,0,8,0);tabs.Children.Add(mode);
            }
            for(int i=emoji?2:0;i<(emoji?symbols.Count:2);i++){
                int index=i;var category=Segment(symbols[i].Title,()=>Display(index),i==selected);
                if(!emoji)category.SetResourceReference(Control.BackgroundProperty,selected==i?"Raised":"Surface");
                category.Width=emoji?156:109;category.Height=31;category.Padding=new Thickness(4,0,4,0);category.Margin=new Thickness(0,0,emoji && (i-2)%3==2?0:8,5);categories.Children.Add(category);
            }
            grid.Margin=new Thickness(0,emoji?31:23,0,0);int col=0;
            foreach(string value in symbols[selected].Values)
            {
                var cell=Button(value,()=>{choose(value);dialog.DialogResult=true;});
                cell.Width=emoji?45:44;cell.Height=emoji?43:38;cell.Margin=new Thickness(0,0,(++col)%9==0?0:emoji?9:11,emoji?7:12);cell.BorderThickness=new Thickness(0);cell.Padding=new Thickness(0);
                cell.Content=emoji?AvatarGraphic(value,28):Text(value,17);AutomationProperties.SetName(cell,value);grid.Children.Add(cell);
            }
        }
        int selected=symbols.FindIndex(g=>g.Values.Contains(current));Display(Math.Max(selected,0));dialog.ShowDialog();
    }
}
