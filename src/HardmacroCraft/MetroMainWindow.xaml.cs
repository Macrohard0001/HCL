using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using HardmacroCraft.Services;
using MahApps.Metro.Controls;

namespace HardmacroCraft;

/// <summary>
/// v0.15.9：Metro（Win10 怀旧）主窗口壳 —— 双壳方案之二。
/// ThemeStyle=metro 时由 App.OnStartup 启用（替代 Fluent 壳 MainWindow）：
/// 窗框 MahApps MetroWindow（Win10 方形标题栏），导航窗格 Win10 NavigationView 式，
/// 页面与 Fluent 壳完全共用（按类型缓存实例）。
/// v0.16.13：IBackNavigation —— 触摸左缘右滑后退手势的宿主（TouchSupport 全局判定）。
/// </summary>
public partial class MetroMainWindow : MetroWindow, IBackNavigation
{
    private readonly Dictionary<Type, Page> _pages = new();
    private Page? _currentPage;
    private bool _suppressNavSelection; // 程序性选中（Esc 回主页）时防重入
    /// <summary>v0.16.13 导航历史（后退手势用）：Navigate 成功后压入离开的页面类型。</summary>
    private readonly List<Type> _navHistory = new();
    private bool _navBackInFlight; // 后退导航时不再重复压栈

    public MetroMainWindow()
    {
        InitializeComponent();
        FluentDialog.ApplyMetroChrome(this);
        // 记忆上次关闭时的最大化状态（与 Fluent 壳一致，尺寸始终默认 960×540）
        if (AppSettings.Instance.WindowMaximized)
            WindowState = WindowState.Maximized;

        Closing += (_, e) =>
        {
            AppSettings.Instance.WindowMaximized =
                WindowState == WindowState.Maximized;
            AppSettings.Instance.Save();
            // 任务未完成时确认退出（与 Fluent 壳同款）：直接关闭会让后台任务
            // 撞上已释放的服务对象抛致命错误（crash.log 2026-11-09）
            var active = DownloadTaskService.Instance.Snapshot().Count(t => t.IsActive);
            if (active > 0)
            {
                var r = System.Windows.MessageBox.Show(
                    $"还有 {active} 个任务正在进行中（下载 / 安装 / 启动）。\n\n" +
                    "退出会自动取消这些任务，确定退出吗？",
                    "Hardmacro Craft Launcher", MessageBoxButton.YesNo,
                    MessageBoxImage.Question);
                if (r != MessageBoxResult.Yes) e.Cancel = true;
            }
        };

        // 默认落在主页；v0.15.15：同时建立导航选中态（v0.15.14 截图实证 SelPill
        // 从未亮过 —— Navigate 只切内容不选中 ListBoxItem，选中条触发器空转）
        Loaded += (_, _) =>
        {
            // v0.16.7：窗控钮（右上角）按深浅色变体显式套用 MahApps 窗控样式
            //（Win10 规格：无框扁平，close 悬停红）—— 此前 WindowButtonCommands.Theme
            // 走默认值，按钮在样式触发器不匹配时落到 Wpf.Ui Win11 隐式 Button（带 1px
            // 描边），用户反馈"右上角按钮边框都露出来了"。
            SyncWindowButtonsTheme();
            try
            {
                Navigate(typeof(Views.HomePage));
                NavList.SelectedIndex = 0;
            }
            catch (Exception navEx)
            { Services.BootLogger.Error("首页导航失败: " + Services.BootLogger.Format(navEx)); }
        };

        // v0.16.11：`--launch <版本>` 自启动消费（桌面快捷方式链路，与 Fluent 壳同款）
        Loaded += async (_, _) =>
        {
            var pending = App.PendingLaunchVersion;
            App.PendingLaunchVersion = null;
            if (string.IsNullOrWhiteSpace(pending)) return;
            try { await Task.Delay(800); } catch { }
            try
            {
                var installed = App.LauncherService.GetInstalledVersions();
                if (!installed.Contains(pending, StringComparer.OrdinalIgnoreCase))
                {
                    System.Windows.MessageBox.Show(
                        $"未找到版本 [{pending}]，无法自动启动。\n（桌面快捷方式可能来自已删除的版本）",
                        "Hardmacro Craft Launcher", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                if (_currentPage is Views.HomePage hp)
                    await hp.LaunchAsync(pending);
            }
            catch (Exception launchEx)
            { Services.BootLogger.Error("--launch 自启动失败: " + Services.BootLogger.Format(launchEx)); }
        };

        // v0.16.7：运行中深浅色切换（设置页 / 跟随系统）同步窗控钮样式
        App.MetroVariantChanged += _ =>
        {
            SyncWindowButtonsTheme();
            AnimateThemeTransition();
        };

        // v0.17.1：标题栏拖动兜底 —— 用户实测 Metro 壳无法移动窗口。MahApps 的拖动
        // 依赖模板内 PART_WindowTitleThumb / PART_TitleBar 的 DragDelta 事件链，一旦
        // 命中被内容遮挡或事件被吞就整体失效。这里在窗口级 Preview 阶段直连 DragMove：
        // 命中标题栏（≤ TitleBarHeight）且按下点不是按钮时直接开始拖动，与 Thumb 链路
        // 互不影响（DragMove 是模态移动循环，Thumb 链路后续不会再收到本次拖动）。
        // 双击最大化保留（ClickCount==2 让位 MahApps）；最大化状态先还原再拖（Win10
        // 手感），标题栏上自绘 / MahApps 窗控按钮全部排除。
        PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2) return;
            var pos = e.GetPosition(this);
            if (pos.Y < 0 || pos.Y > TitleBarHeight) return;
            for (DependencyObject? d = e.OriginalSource as DependencyObject; d is not null;
                 d = d is System.Windows.Media.Visual or System.Windows.Media.Media3D.Visual3D
                     ? System.Windows.Media.VisualTreeHelper.GetParent(d) : null)
            {
                if (d is System.Windows.Controls.Primitives.ButtonBase
                     or System.Windows.Controls.TextBox
                     or System.Windows.Controls.ListBox
                     or System.Windows.Controls.ComboBox) return; // 可交互控件不拖动
            }
            e.Handled = true;
            if (WindowState == WindowState.Maximized) WindowState = WindowState.Normal;
            try { DragMove(); }
            catch (InvalidOperationException) { /* 鼠标状态竞态安全忽略 */ }
        };

        // v0.16.12：侧栏滚轮直连 —— 不再依赖"内层 ListBox 空滚轮器让位 → 外层
        // PaneScroll 兜底"的多级事件链（v0.16.1 / v0.16.4 两次修复后用户实测仍有
        // 失效场景）。鼠标在侧栏任意位置时直接手动滚 PaneScroll，一步到位；
        // App 全局兜底处理器看到 e.Handled 后自动让位（不重复滚动）。
        PaneBorder.PreviewMouseWheel += (_, e) =>
        {
            if (PaneScroll.ScrollableHeight <= 0 || e.Delta == 0) return;
            App.ScrollSidebarByWheel(PaneScroll, e.Delta);
            e.Handled = true;
        };
        // 本轮：同一窗格接管纵向触摸拖动；仅挂 PaneScroll，汉堡按钮与底部
        // 设置/关于仍走原点击及全局触摸反馈，不被侧栏拖动逻辑覆盖。
        TouchSupport.EnableSidebarTouch(PaneScroll, _ => PaneScroll);

        // fix7：Esc 返回主页（与 Fluent 壳同款）
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape || _currentPage is Views.HomePage) return;
            try { Navigate(typeof(Views.HomePage)); }
            catch (Exception navEx)
            { Services.BootLogger.Error("Esc 返回主页导航失败: " + Services.BootLogger.Format(navEx)); }
            _suppressNavSelection = true;
            NavList.SelectedItem = null;
            DownloadNav.SelectedItem = null;
            FooterNav.SelectedItem = null;
            _suppressNavSelection = false;
        };
    }

    /// <summary>导航窗格 / 底部栏选中 —— 按项 Tag（页面类型）加载页面。</summary>
    private void NavList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressNavSelection) return;
        if (sender is not ListBox nav || nav.SelectedItem is not ListBoxItem { Tag: Type pageType }) return;
        if (nav == DownloadNav) DownloadExpander.IsExpanded = true;
        try { Navigate(pageType); }
        catch (Exception navEx)
        {
            Services.BootLogger.Error(
                $"Metro 壳导航失败 [{pageType.Name}]: " + Services.BootLogger.Format(navEx));
            ShowNavError(pageType, navEx);
        }

        // 主导航 / 下载子导航 / 底栏三处选中态互斥，避免留下多个蓝色指示条。
        _suppressNavSelection = true;
        try
        {
            if (nav != NavList) NavList.SelectedItem = null;
            if (nav != DownloadNav) DownloadNav.SelectedItem = null;
            if (nav != FooterNav) FooterNav.SelectedItem = null;
        }
        finally { _suppressNavSelection = false; }
    }

    /// <summary>供其他页面跨页跳回主页（版本管理页「启动」/ 下载页安装完成即启动）。</summary>
    public void NavigateHome()
    {
        SelectNavItemFor(typeof(Views.HomePage));
        Navigate(typeof(Views.HomePage));
    }

    /// <summary>按类型加载页面（缓存实例；失败落日志，内容区不留白无提示）。</summary>
    private void Navigate(Type pageType)
    {
        if (_currentPage is not null && _currentPage.GetType() == pageType) return;
        // v0.16.13：压栈（后退手势用）；后退触发的导航不再压栈
        if (!_navBackInFlight && _currentPage is not null)
            _navHistory.Add(_currentPage.GetType());
        if (!_pages.TryGetValue(pageType, out var page))
        {
            page = (Page)Activator.CreateInstance(pageType)!;
            _pages[pageType] = page;
            // v0.15.15：换骨层直接合并进页面级资源。v0.15.14 用户截图实证：
            // app 级 implicit 样式对窗口内容生效（汉堡/窗控钮都吃到了），但 Frame
            // 里 Page 内的 ui: 控件被隔离挡住（74 个 ui:Button 全是 Fluent 圆角）。
            // 页面级 MergedDictionaries 在 Page 资源查找链上无条件命中，绕开隔离。
            // 画刷全走 app 级 MetroSkin 变体键（DynamicResource），深浅色热切换不受影响。
            try
            {
                page.Resources.MergedDictionaries.Add(new ResourceDictionary
                {
                    Source = new Uri("pack://application:,,,/Themes/Win10Controls.xaml")
                });
            }
            catch (Exception skinEx)
            {
                Services.BootLogger.Error("页面换骨层合并失败: " + Services.BootLogger.Format(skinEx));
            }
        }
        _currentPage = page;
        PageHost.Content = page;
        // v0.16.11：页面切换过渡动画（DubiIsland 式丝滑感，与 Fluent 壳同款）
        if (AppSettings.Instance.PageTransitions) AnimatePageIn(page);
    }

    /// <summary>
    /// v0.16.13：后退（触摸左缘右滑手势 / 未来标题栏后退键共用）。
    /// 回到导航历史中的上一页；无历史时回主页。同步还原侧栏选中态。
    /// </summary>
    public bool TryNavigateBack()
    {
        if (_currentPage is Views.HomePage) return false; // 首页即根，无处可退
        Type target;
        if (_navHistory.Count == 0)
            target = typeof(Views.HomePage);
        else
        {
            target = _navHistory[^1];
            if (target == _currentPage?.GetType())
                target = _navHistory.Count > 1 ? _navHistory[^2] : typeof(Views.HomePage);
        }
        _navBackInFlight = true;
        try
        {
            SelectNavItemFor(target);
            Navigate(target);
            // 抵消 Navigate 刚压入的栈项（保持栈顶 == 上一页语义）
            if (_navHistory.Count > 0) _navHistory.RemoveAt(_navHistory.Count - 1);
        }
        catch (Exception navEx)
        { Services.BootLogger.Error("后退导航失败: " + Services.BootLogger.Format(navEx)); }
        finally { _navBackInFlight = false; }
        return true;
    }

    /// <summary>按页面类型还原侧栏 / 底栏选中（找不到对应项则清空选中，如导航兜底页）。</summary>
    private void SelectNavItemFor(Type pageType)
    {
        _suppressNavSelection = true;
        try
        {
            ListBoxItem? hit = NavList.Items.OfType<ListBoxItem>()
                .FirstOrDefault(i => i.Tag is Type t && t == pageType)
                ?? FooterNav.Items.OfType<ListBoxItem>()
                .FirstOrDefault(i => i.Tag is Type t && t == pageType);
            if (hit != null) hit.IsSelected = true;
            else
            {
                NavList.SelectedItem = null;
                FooterNav.SelectedItem = null;
            }
        }
        finally { _suppressNavSelection = false; }
    }

    /// <summary>页面进入动画：淡入 + 轻微上移（EaseOut 曲线；失败不影响导航本身）。</summary>
    private static void AnimatePageIn(Page page)
    {
        try
        {
            if (!SystemParameters.ClientAreaAnimation) return;
            var ease = new System.Windows.Media.Animation.CubicEase
            { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut };
            page.BeginAnimation(UIElement.OpacityProperty,
                new System.Windows.Media.Animation.DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180))
                { EasingFunction = ease });
            var tt = new System.Windows.Media.TranslateTransform();
            page.RenderTransform = tt;
            tt.BeginAnimation(System.Windows.Media.TranslateTransform.XProperty,
                new System.Windows.Media.Animation.DoubleAnimation(10, 0, TimeSpan.FromMilliseconds(200))
                { EasingFunction = ease });
            tt.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty,
                new System.Windows.Media.Animation.DoubleAnimation(8, 0, TimeSpan.FromMilliseconds(220))
                { EasingFunction = ease });
        }
        catch { }
    }

    /// <summary>深浅色切换后的短促淡化，避免实色画刷替换产生刺眼跳变。</summary>
    private void AnimateThemeTransition()
    {
        if (!AppSettings.Instance.PageTransitions || !SystemParameters.ClientAreaAnimation) return;
        try
        {
            var ease = new System.Windows.Media.Animation.CubicEase
            { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut };
            ThemeTransitionOverlay.BeginAnimation(UIElement.OpacityProperty,
                new System.Windows.Media.Animation.DoubleAnimation(0.28, 0, TimeSpan.FromMilliseconds(160))
                { EasingFunction = ease });
        }
        catch { }
    }

    /// <summary>
    /// 汉堡按钮：折叠 224px 完整窗格 ↔ 48px 窄轨（窄轨隐藏标签）。
    /// v0.16.12：ToggleButton.IsChecked 驱动（展开=选中）；侧栏标签的可见性绑定
    /// 也挂在同一 IsChecked 上（此前 Button 无 IsChecked，绑定全数失效）。
    /// </summary>
    private void Hamburger_Click(object sender, RoutedEventArgs e)
    {
        var expanded = (sender as ToggleButton)?.IsChecked != false;
        var target = expanded ? 224.0 : 48.0;
        if (!AppSettings.Instance.PageTransitions || !SystemParameters.ClientAreaAnimation)
        {
            PaneBorder.Width = target;
            return;
        }
        try
        {
            PaneBorder.BeginAnimation(FrameworkElement.WidthProperty,
                new System.Windows.Media.Animation.DoubleAnimation(
                    PaneBorder.ActualWidth, target, TimeSpan.FromMilliseconds(160))
                {
                    EasingFunction = new System.Windows.Media.Animation.CubicEase
                    { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut },
                });
        }
        catch { PaneBorder.Width = target; }
    }

    /// <summary>
    /// v0.16.12：导航失败的可见兜底页 —— 此前导航异常只落日志，内容区无提示留白，
    /// 用户侧表现为"点了没反应"。给出页面名 + 摘要信息，引导查看 crash.log。
    /// </summary>
    private void ShowNavError(Type pageType, Exception ex)
    {
        try
        {
            PageHost.Content = new System.Windows.Controls.Page
            {
                Content = new System.Windows.Controls.TextBlock
                {
                    Text = $"页面加载失败：{pageType.Name}\n\n{ex.Message}\n\n" +
                           "详细信息见 config/crash.log，可尝试在设置中切换界面风格后重启。",
                    Margin = new Thickness(24), TextWrapping = TextWrapping.Wrap,
                    VerticalAlignment = VerticalAlignment.Center,
                },
            };
            _currentPage = null;
        }
        catch { /* 兜底本身失败则保持留白，不二次抛错 */ }
    }

    /// <summary>
    /// v0.16.7：窗控钮样式随深浅色变体切换（Light/Dark 触发样式 = Win10 规格：
    /// 无框扁平 + close 悬停红 #E81123）。
    /// </summary>
    private void SyncWindowButtonsTheme()
    {
        try
        {
            var dark = App.CurrentDarkVariant;
            if (WindowButtonCommands.Theme != (dark ? "Dark" : "Light"))
                WindowButtonCommands.Theme = dark ? "Dark" : "Light";

            // v0.17.1：字形颜色跟随深浅色 —— MahApps 隐式样式在 ShowTitleBar=True 时把
            // WindowButtonCommands.Foreground 固定成 IdealForeground（恒白，为深色标题栏
            // 设计），浅色模式白字形贴白底几乎不可见（用户实测）。改为引用 MetroSkin
            // 变体键，随主题热切换；close 悬停红底白字是 Button 自身样式触发器（优先级
            // 高于继承值），不受此影响。
            WindowButtonCommands.SetResourceReference(
                System.Windows.Controls.Control.ForegroundProperty, "TextFillColorPrimaryBrush");
        }
        catch (Exception ex)
        { Services.BootLogger.Error("窗控钮样式切换失败: " + Services.BootLogger.Format(ex)); }
    }
}
