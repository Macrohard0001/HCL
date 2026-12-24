using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;

namespace HardmacroCraft.Views.Tools;

/// <summary>
/// v0.16.7：工具独立窗口宿主 —— 《工具》页重构后主窗口只留入口网格，
/// 每个工具在独立 FluentWindow 中打开（不影响主窗口，可多开并排）。
/// 窗体跟随应用背景色；内容 = 工具 UserControl，外层像素滚动。
/// v0.16.21：不再强制子窗口 —— Owner 仅在显式要求时设置，默认独立窗口
/// （可在任务栏自由切换、可与启动器分开使用，速通玩家挂机场景需求）；
/// 支持自定义尺寸；Esc 关闭统一走 FluentDialog.SetContent。
/// v0.16.22：① 统一窗口图标（icon.ico）—— 此前工具窗口不设 Icon，任务栏
/// 显示默认泛型图标，被误报为"程序图标消失"；② 新增 fullBleed —— 地图类
/// 工具（种子地图 / 世界地图）跳过 24px 边距 + MaxWidth=780 + 外层滚动容器
/// （此前的"地图窗口页超长 / 地图缩在中间"体验问题根因），满窗铺放。
/// </summary>
public static class ToolHostWindow
{
    /// <summary>窗口 / 任务栏图标（icon.ico 的 32px 帧；加载失败返回 null 不致崩溃）。</summary>
    public static System.Windows.Media.ImageSource? LoadAppIcon()
    {
        try
        {
            var dec = IconBitmapDecoder.Create(
                new Uri("pack://application:,,,/Assets/icon.ico"),
                BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            return dec.Frames.Where(f => f.PixelWidth >= 32)
                .OrderByDescending(f => f.PixelWidth).FirstOrDefault()
                ?? dec.Frames.OrderByDescending(f => f.PixelWidth).FirstOrDefault();
        }
        catch { return null; }
    }

    /// <summary>
    /// 打开工具窗口。size = (宽, 高)；传 (0, 0) 用默认 880×660。
    /// forceChild = true 时保持旧的 CenterOwner + Owner 挂靠行为（登录等
    /// 真模态场景），默认 false —— 独立窗口。
    /// fullBleed = true 时内容满窗铺放（无边距 / 无宽度限制 / 无外层滚动），
    /// 供地图类工具自管滚动与布局。
    /// fill = true 时同样跳过外层滚动容器（保留 24px 边距）—— 供日志查看器等
    /// 「主内容区随窗口拉伸」的工具；外层 ScrollViewer 会给内容无限高度，
    /// 把 * 行压塌到 MinHeight。
    public static Wpf.Ui.Controls.FluentWindow Show(Window? owner, string title, UserControl content,
        (double Width, double Height) size = default, bool forceChild = false, bool fullBleed = false,
        bool fill = false)
    {
        var (w, h) = size;
        if (w <= 0) w = 880;
        if (h <= 0) h = 660;
        var win = new Wpf.Ui.Controls.FluentWindow
        {
            Title = title,
            Width = w,
            Height = h,
            // v0.20.6：内容自身声明了 MinWidth / MinHeight 时以其为准（窄窗不再挤压控件）
            MinWidth = Math.Max(content.MinWidth, Math.Min(560, w)),
            MinHeight = Math.Max(content.MinHeight, Math.Min(420, h)),
            WindowStartupLocation = forceChild
                ? WindowStartupLocation.CenterOwner
                : WindowStartupLocation.CenterScreen,
            ExtendsContentIntoTitleBar = true,
            ShowInTaskbar = !forceChild,
            FontFamily = new System.Windows.Media.FontFamily("Microsoft YaHei UI, Microsoft YaHei, Segoe UI"),
            Icon = LoadAppIcon(),
        };
        if (App.Current.TryFindResource("ApplicationBackgroundBrush") is System.Windows.Media.Brush bg)
            win.Background = bg;
        if (forceChild)
            win.Owner = owner?.IsLoaded == true ? owner : App.Current.MainWindow;

        if (fullBleed)
        {
            // v0.16.22：地图类工具满窗铺放（自身已含交互布局，套滚动容器反而
            // 产生"页面超长 + 地图缩在 780px 里"的双重坏体验）
            Services.FluentDialog.SetContent(win, content);
        }
        else if (fill)
        {
            // v0.20.7：跳过外层滚动容器但保留边距 —— 主内容区随窗口拉伸
            content.Margin = new Thickness(24, 12, 24, 16);
            Services.FluentDialog.SetContent(win, content);
        }
        else
        {
            content.Margin = new Thickness(24, 12, 24, 16);
            var scroll = new ScrollViewer
            {
                Content = content,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                // v0.20.6：工具内容随窗宽铺开（此前 ScrollViewer 默认 Left，窗口拉宽后
                // 内容仍缩在左侧，右侧整片空白）；并禁止横向滚动条（布局按可用宽度自适应）
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
            };
            // v0.16.19：勿在 SetContent 前预挂 content（Win.Content 已设父级再入 Grid 会抛 InvalidOperationException）
            // v0.16.16：统一标题栏（含关闭按钮）+ Esc 关闭
            Services.FluentDialog.SetContent(win, scroll);
        }
        win.Show();
        // v0.20.0：打开工具窗口后明确切换焦点 —— 此前独立窗口（无 Owner）打开时
        // 主窗口仍保持前台焦点，工具窗口被压在后面，看起来"点了没反应"
        // v0.20.10：延迟到当前输入处理结束后再切换前台 —— MouseDown 打开窗口时，
        // 同一次点击的 MouseUp 仍落在主窗口上、会把前台焦点抢回去（用户实测焦点
        // "没有正确转移"的根因）；Loaded 再补一次兜底（慢机器上调度延迟更久）
        win.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background,
            new Action(() => { win.Activate(); win.Focus(); }));
        win.Loaded += (_, _) => { win.Activate(); win.Focus(); };
        return win;
    }

    /// <summary>系统浏览器打开链接（官方商店页 / 官方下载页等）。</summary>
    public static void OpenUrl(string url) =>
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true });

    /// <summary>资源管理器定位落盘文件（下载包 / 备份 / 报告等结果的「打开所在文件夹」）。</summary>
    public static void RevealInExplorer(string filePath) =>
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"/select,\"{filePath}\"") { UseShellExecute = true });
}
