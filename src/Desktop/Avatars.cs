using System.Windows.Automation;
using System.Windows.Media.Imaging;
using static AccountManager.Desktop.Widgets;
namespace AccountManager.Desktop;

internal sealed partial class Shell
{
    internal static readonly (string Ru,string En,string Symbols)[] WorkEmoji=[
        ("Документы","Documents","📄 📃 📑 📝 📋 📁 📂 🗂️ 🗃️ 🗄️ 🗒️ 📎 🖇️ 📚 🔖 ✏️ 🖊️ 🖋️"),
        ("Разработка","Development","💻 🖥️ ⌨️ 🖱️ 💾 💿 🖨️ 🔌 🔋 📡 🌐 📱 🧩 🐛 🧮 📟"),
        ("Инженерия","Engineering","📐 📏 🧰 🔧 🪛 🔩 ⚙️ 🛠️ 🔨 🗜️ 🧲 ⚡ 🦺 🪖 🏗️ 🏭 🧱 🪜"),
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
    private void ChooseAvatar(Window owner, Action<string> choose)
    {
        var body=new StackPanel();var dialog=Dialog(owner,T("Выбор аватара","Choose an avatar"),body);
        var categories=new WrapPanel();body.Children.Add(categories);
        var grid=new WrapPanel{Margin=new Thickness(0,10,0,6)};body.Children.Add(grid);
        var symbols=new List<(string Title,IEnumerable<string> Values)>
        {
            (T("Кириллица","Cyrillic"),"АБВГДЕЁЖЗИЙКЛМНОПРСТУФХЦЧШЩЪЫЬЭЮЯ".Select(c=>c.ToString())),
            (T("Латиница","Latin"),"ABCDEFGHIJKLMNOPQRSTUVWXYZ".Select(c=>c.ToString()))
        };
        symbols.AddRange(WorkEmoji.Select(g=>(T(g.Ru,g.En),g.Symbols.Split(' ').AsEnumerable())));
        void Display(int selected)
        {
            categories.Children.Clear();grid.Children.Clear();
            for(int i=0;i<symbols.Count;i++){int index=i;categories.Children.Add(Button(symbols[i].Title,()=>Display(index),i==selected));}
            foreach(string value in symbols[selected].Values)
            {
                var cell=Button(value,()=>{choose(value);dialog.DialogResult=true;});
                cell.Width=48;cell.Height=44;cell.FontSize=19;cell.Padding=new Thickness(0);cell.FontFamily=new FontFamily("Segoe UI, Segoe UI Emoji");
                cell.Content=AvatarGraphic(value,24);AutomationProperties.SetName(cell,value);grid.Children.Add(cell);
            }
        }
        Display(0);dialog.ShowDialog();
    }
}
