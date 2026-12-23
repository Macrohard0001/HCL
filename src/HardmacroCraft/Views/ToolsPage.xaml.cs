using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using HardmacroCraft.Views.Tools;

namespace HardmacroCraft.Views;

/// <summary>
/// v0.16.7：工具页 = 入口网格。全部工具在独立窗口打开（ToolHostWindow +
/// Views/Tools/*），不影响主窗口、可多开并排；主窗口不再承载工具本体。
/// v0.16.22：① 顶部搜索框即时过滤工具卡片（工具数量增多后的检索体验）；
/// ② 种子地图 / 世界地图窗口满窗铺放（fullBleed，去外层滚动与 780px 宽度限制）；
/// ③ 新增「UUID / 头像查询」与「MOTD 颜色代码」两个小工具。
/// </summary>
public partial class ToolsPage : Page
{
    public ToolsPage()
    {
        InitializeComponent();
    }

    // v0.16.21：全部独立窗口（不设 Owner）+ 各工具定制尺寸。
    // v0.16.22：地图类传 fullBleed —— 内容满窗（地图窗口不再出现外层滚动条）
    // v0.20.8：标题修正 —— 此前误用史莱姆工具的标题（截图反馈：标题显示"史莱姆挂机点查询"）
    private void OpenSeed_Click(object sender, MouseButtonEventArgs e) =>
        ToolHostWindow.Show(Window.GetWindow(this),
            (string?)TryFindResource("S.Tool.SeedMapTitle") ?? "种子地图 · 世界探索器", new SeedMapTool(), (1100, 760),
            fullBleed: true);

    // v0.20.6：世界地图是「扫描 / 选择 / 生成」小面板，不是地图画布本身 ——
    // 不再满窗铺放（此前 content 无边距直贴窗口边缘 + 大片空白）
    private void OpenWorldMap_Click(object sender, MouseButtonEventArgs e) =>
        ToolHostWindow.Show(Window.GetWindow(this),
            (string?)TryFindResource("S.Tool.MapTitle") ?? "世界地图", new WorldMapTool(), (780, 460));

    private void OpenSpeedrun_Click(object sender, MouseButtonEventArgs e) =>
        ToolHostWindow.Show(Window.GetWindow(this),
            (string?)TryFindResource("S.Tool.SpeedTitle") ?? "速通工具箱", new SpeedrunTool(), (480, 620));

    // v0.20.6：按内容量给每个工具合适的初始窗口尺寸 —— 此前全部 880×660，
    // 两三个按钮的小工具打开后一大片空白，观感像"页面没加载完"
    private void OpenServer_Click(object sender, MouseButtonEventArgs e) =>
        ToolHostWindow.Show(Window.GetWindow(this),
            (string?)TryFindResource("S.Tool.SrvTitle") ?? "服务器状态查询", new ServerStatusTool(), (680, 420));

    private void OpenShots_Click(object sender, MouseButtonEventArgs e) =>
        ToolHostWindow.Show(Window.GetWindow(this),
            (string?)TryFindResource("S.Tool.ShotsTitle") ?? "截图管理", new ScreenshotsTool(), (660, 380));

    private void OpenBackup_Click(object sender, MouseButtonEventArgs e) =>
        ToolHostWindow.Show(Window.GetWindow(this),
            (string?)TryFindResource("S.Tool.BackupTitle") ?? "实例备份 / 恢复", new BackupTool(), (700, 400));

    private void OpenMigration_Click(object sender, MouseButtonEventArgs e) =>
        ToolHostWindow.Show(Window.GetWindow(this),
            (string?)TryFindResource("S.Tool.MigTitle") ?? "导入其他启动器版本", new MigrationTool(), (760, 420));

    private void OpenBedrock_Click(object sender, MouseButtonEventArgs e) =>
        ToolHostWindow.Show(Window.GetWindow(this),
            (string?)TryFindResource("S.Tool.BedrockTitle") ?? "基岩版", new BedrockTool(), (800, 460));

    private void OpenDoctor_Click(object sender, MouseButtonEventArgs e) =>
        ToolHostWindow.Show(Window.GetWindow(this),
            (string?)TryFindResource("S.Tool.DoctorTitle") ?? "一键诊断", new DoctorTool(), (640, 360));

    private void OpenWorlds_Click(object sender, MouseButtonEventArgs e) =>
        ToolHostWindow.Show(Window.GetWindow(this),
            (string?)TryFindResource("S.Tool.WorldsTitle") ?? "世界存档管理", new WorldsTool(), (940, 660));

    private void OpenLog_Click(object sender, MouseButtonEventArgs e) =>
        ToolHostWindow.Show(Window.GetWindow(this),
            (string?)TryFindResource("S.Tool.LogTitle") ?? "日志查看器", new LogTool(), (940, 640),
            fill: true);

    private void OpenTrash_Click(object sender, MouseButtonEventArgs e) =>
        ToolHostWindow.Show(Window.GetWindow(this),
            (string?)TryFindResource("S.Tool.TrashTitle") ?? "回收站", new TrashTool(), (900, 440));

    private void OpenUuid_Click(object sender, MouseButtonEventArgs e) =>
        ToolHostWindow.Show(Window.GetWindow(this),
            (string?)TryFindResource("S.Tool.UuidTitle") ?? "UUID / 头像查询", new UuidTool(), (720, 420));

    private void OpenMotd_Click(object sender, MouseButtonEventArgs e) =>
        ToolHostWindow.Show(Window.GetWindow(this),
            (string?)TryFindResource("S.Tool.MotdTitle") ?? "MOTD 颜色代码", new MotdTool(), (720, 500));

    // v0.20.8：使用手册（内置离线文档查看器）
    private void OpenManual_Click(object sender, MouseButtonEventArgs e) =>
        ToolHostWindow.Show(Window.GetWindow(this),
            (string?)TryFindResource("S.Tool.ManualTitle") ?? "使用手册", new DocsTool(), (1020, 720),
            fill: true);

    // ===== v0.16.22：工具搜索过滤 =====

    /// <summary>搜索框文本变化：按卡片内的全部文字（标题 + 说明）即时过滤，空串还原全部。</summary>
    private void ToolSearch_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (ToolsGrid is null || TxtSearchEmpty is null) return;
        var query = (sender as TextBox)?.Text?.Trim() ?? "";
        foreach (var card in ToolsGrid.Children.OfType<Border>())
        {
            var visible = query.Length == 0 || CardText(card).Contains(query, StringComparison.OrdinalIgnoreCase);
            card.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        }
        // 过滤后空结果提示
        var any = ToolsGrid.Children.OfType<Border>().Any(b => b.Visibility == Visibility.Visible);
        TxtSearchEmpty.Visibility = any ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>递归收集卡片内的全部 TextBlock 文本（标题 + 说明）作为检索语料。</summary>
    private static string CardText(DependencyObject node)
    {
        var sb = new System.Text.StringBuilder();
        void Walk(DependencyObject d)
        {
            var count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(d);
            for (var i = 0; i < count; i++)
            {
                var child = System.Windows.Media.VisualTreeHelper.GetChild(d, i);
                if (child is TextBlock tb) sb.Append(tb.Text).Append(' ');
                Walk(child);
            }
        }
        Walk(node);
        return sb.ToString();
    }
}
