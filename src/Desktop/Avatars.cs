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
    private void ChooseAvatar(Window owner,string current,Action<string> choose)
    {
        var body=new StackPanel();var dialog=Dialog(owner,T("Выбор аватара","Choose an avatar"),body);
        dialog.Width=Math.Min(548,SystemParameters.WorkArea.Width);
        var tabs=new WrapPanel();body.Children.Add(tabs);
        var categories=new WrapPanel{Margin=new Thickness(0,6,0,0)};body.Children.Add(categories);
        var grid=new WrapPanel{Margin=new Thickness(0,10,0,6)};body.Children.Add(grid);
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
            tabs.Children.Add(Button(T("Буквы","Letters"),()=>Display(0),!emoji));
            tabs.Children.Add(Button(T("Эмодзи","Emoji"),()=>Display(2),emoji));
            for(int i=emoji?2:0;i<(emoji?symbols.Count:2);i++){
                int index=i;var category=Button(symbols[i].Title,()=>Display(index),i==selected);
                category.Width=emoji?150:116;categories.Children.Add(category);
            }
            foreach(string value in symbols[selected].Values)
            {
                var cell=Button(value,()=>{choose(value);dialog.DialogResult=true;});
                cell.Width=45;cell.Height=43;cell.Margin=new Thickness(0,3,8,3);cell.FontSize=19;cell.Padding=new Thickness(0);cell.FontFamily=new FontFamily("Segoe UI, Segoe UI Emoji");
                cell.Content=AvatarGraphic(value,24);AutomationProperties.SetName(cell,value);grid.Children.Add(cell);
            }
        }
        int selected=symbols.FindIndex(g=>g.Values.Contains(current));Display(Math.Max(selected,0));dialog.ShowDialog();
    }
}
