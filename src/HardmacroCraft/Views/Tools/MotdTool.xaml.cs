using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace HardmacroCraft.Views.Tools;

/// <summary>
/// v0.16.22：MOTD 颜色代码 —— § 代码实时预览（游戏内渲染效果）+ 色板插入。
/// 纯本地转换：§0–§9 / §a–§f 颜色，§l 粗体 §o 斜体 §n 下划线 §m 删除线 §r 重置。
/// </summary>
public partial class MotdTool : UserControl
{
    /// <summary>颜色代码 → RGB（与 Java 版 chat 颜色一致）。</summary>
    private static readonly (char Code, Color Color, string Name)[] Palette =
    {
        ('0', Color.FromRgb(0x00, 0x00, 0x00), "黑"),
        ('1', Color.FromRgb(0x00, 0x00, 0xAA), "深蓝"),
        ('2', Color.FromRgb(0x00, 0xAA, 0x00), "深绿"),
        ('3', Color.FromRgb(0x00, 0xAA, 0xAA), "湖蓝"),
        ('4', Color.FromRgb(0xAA, 0x00, 0x00), "深红"),
        ('5', Color.FromRgb(0xAA, 0x00, 0xAA), "紫"),
        ('6', Color.FromRgb(0xFF, 0xAA, 0x00), "金"),
        ('7', Color.FromRgb(0xAA, 0xAA, 0xAA), "灰"),
        ('8', Color.FromRgb(0x55, 0x55, 0x55), "深灰"),
        ('9', Color.FromRgb(0x55, 0x55, 0xFF), "蓝"),
        ('a', Color.FromRgb(0x55, 0xFF, 0x55), "绿"),
        ('b', Color.FromRgb(0x55, 0xFF, 0xFF), "青"),
        ('c', Color.FromRgb(0xFF, 0x55, 0x55), "红"),
        ('d', Color.FromRgb(0xFF, 0x55, 0xFF), "粉"),
        ('e', Color.FromRgb(0xFF, 0xFF, 0x55), "黄"),
        ('f', Color.FromRgb(0xFF, 0xFF, 0xFF), "白"),
    };

    private static readonly (char Code, string Name)[] Formats =
    {
        ('l', "粗体"), ('o', "斜体"), ('n', "下划线"), ('m', "删除线"), ('r', "重置"),
    };

    public MotdTool()
    {
        InitializeComponent();
        BuildPalette();
        TxtMotd.Text = "§aHardmacro Craft §7» §f欢迎回来，§e冒险者§f！";
        UpdatePreview();
    }

    /// <summary>色板按钮：点按把对应代码追加到输入末尾并保持焦点。</summary>
    private void BuildPalette()
    {
        foreach (var (code, color, name) in Palette)
            PnlPalette.Children.Add(MakeChip($"§{code}", name, new SolidColorBrush(color)));
        foreach (var (code, name) in Formats)
            PnlPalette.Children.Add(MakeChip($"§{code}", name, null));
    }

    private Wpf.Ui.Controls.Button MakeChip(string code, string name, Brush? bg)
    {
        var btn = new Wpf.Ui.Controls.Button
        {
            Content = $"{code}  {name}",
            MinHeight = 26,
            MinWidth = 64,
            Margin = new Thickness(0, 0, 6, 6),
            FontFamily = new FontFamily("Consolas, Cascadia Mono, monospace"),
        };
        if (bg != null) btn.Background = bg;
        btn.Click += (_, _) =>
        {
            var caret = TxtMotd.CaretIndex < 0 ? TxtMotd.Text?.Length ?? 0 : TxtMotd.CaretIndex;
            TxtMotd.Text = TxtMotd.Text?[0..caret] + code + TxtMotd.Text?[caret..];
            TxtMotd.CaretIndex = caret + code.Length;
            TxtMotd.Focus();
        };
        return btn;
    }

    private void TxtMotd_TextChanged(object sender, TextChangedEventArgs e) => UpdatePreview();

    private bool _bold, _italic, _underline, _strike;

    /// <summary>§ 代码 → RichText Runs（黑底预览，模拟游戏内 MOTD 渲染）。</summary>
    private void UpdatePreview()
    {
        TxtPreview.Inlines.Clear();
        var text = TxtMotd.Text ?? "";
        if (text.Length == 0)
        {
            TxtPreview.Inlines.Add(new Run("…") { Foreground = new SolidColorBrush(Color.FromRgb(0x66, 0x66, 0x66)) });
            return;
        }

        var color = Colors.White;
        // 逐段扫描：遇 § 代码更新格式状态，把两个代码之间的文字按当前格式输出
        void Flush(string seg)
        {
            if (seg.Length == 0) return;
            var run = new Run(seg)
            {
                Foreground = new SolidColorBrush(color),
                FontWeight = _bold ? FontWeights.Bold : FontWeights.Normal,
                FontStyle = _italic ? FontStyles.Italic : FontStyles.Normal,
            };
            var deco = new TextDecorationCollection();
            if (_underline) deco.Add(new TextDecoration { Location = TextDecorationLocation.Underline });
            if (_strike) deco.Add(new TextDecoration { Location = TextDecorationLocation.Strikethrough });
            if (deco.Count > 0) run.TextDecorations = deco;
            TxtPreview.Inlines.Add(run);
        }

        var plainStart = 0;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] != '§' || i + 1 >= text.Length) continue;
            Flush(text[plainStart..i]);
            var code = char.ToLowerInvariant(text[i + 1]);
            i += 2;
            plainStart = i;
            switch (code)
            {
                case 'r': color = Colors.White; _bold = _italic = _underline = _strike = false; break;
                case 'l': _bold = true; break;
                case 'o': _italic = true; break;
                case 'n': _underline = true; break;
                case 'm': _strike = true; break;
                default:
                    var hit = Array.Find(Palette, p => p.Code == code);
                    if (hit.Code == code) { color = hit.Color; _bold = _italic = _underline = _strike = false; }
                    break;
            }
        }
        Flush(text[plainStart..]);
    }
}
