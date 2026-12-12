using HardmacroCraft.Services;
using Wpf.Ui.Controls;

namespace HardmacroCraft;

/// <summary>
/// Fluent 壳（Wpf.Ui NavigationView）。
/// v0.16.13：IBackNavigation —— 触摸左缘右滑后退手势的宿主（TouchSupport 全局判定）。
/// </summary>
public partial class MainWindow : FluentWindow, Services.IBackNavigation
{
    /// <summary>v0.16.13 导航历史（后退手势用）：Naviaged 后压入离开的页面类型。</summary>
    private readonly List<Type> _navHistory = new();
    private Type? _lastNavType; // 当前页类型（后退抵消判定）
    private bool _navBackInFlight; // 后退导航时不再压栈

    public MainWindow()
    {
        InitializeComponent();
        // Wpf.Ui NavigationView 会在滚动器之前处理部分滚轮事件。
        // 在窗格宿主上接管「仅侧栏」的滚轮，内容区仍交给原全局滚动逻辑。
        RootNavigation.AddHandler(
            System.Windows.UIElement.PreviewMouseWheelEvent,
            new System.Windows.Input.MouseWheelEventHandler(OnNavigationPreviewMouseWheel),
            true);
        // 本轮：Fluent 侧栏与 Metro 共用纵向触摸拖动；正文 presenter 整棵子树
        // 明确排除，页面仍由原 ScrollViewer 的 PanningMode 负责原生触摸与惯性。
        TouchSupport.EnableSidebarTouch(
            RootNavigation,
            FindPaneScrollViewer,
            source =>
            {
                var presenter = FindDescendant<Wpf.Ui.Controls.NavigationViewContentPresenter>(RootNavigation);
                return presenter == null || IsWithin(source, presenter);
            });
        // 记忆上次关闭时的最大化状态（尺寸始终默认 960×540）
        if (AppSettings.Instance.WindowMaximized)
        {
            WindowState = System.Windows.WindowState.Maximized;
        }
        Closing += (_, e) =>
        {
            AppSettings.Instance.WindowMaximized = WindowState == System.Windows.WindowState.Maximized;
            AppSettings.Instance.Save();
            // v0.15.2：任务未完成时确认退出（PCL 同款）—— 此前直接关闭会让后台任务
            // 撞上已释放的服务对象抛致命错误（crash.log 2026-11-09）；确认后统一取消任务再退出
            var active = DownloadTaskService.Instance.Snapshot().Count(t => t.IsActive);
            if (active > 0)
            {
                var r = System.Windows.MessageBox.Show(
                    $"还有 {active} 个任务正在进行中（下载 / 安装 / 启动）。\n\n" +
                    "退出会自动取消这些任务，确定退出吗？",
                    "Hardmacro Craft Launcher", System.Windows.MessageBoxButton.YesNo,
                    System.Windows.MessageBoxImage.Question);
                if (r != System.Windows.MessageBoxResult.Yes) e.Cancel = true;
            }
        };
        Loaded += (_, _) =>
        {
            // 默认落在启动页（v0.15.8：导航失败必须落日志 —— 静默吞掉会让
            // 内容区无提示留白，排查时无从下手）
            try { RootNavigation.Navigate(typeof(Views.HomePage)); }
            catch (Exception navEx)
            { Services.BootLogger.Error("首页导航失败: " + Services.BootLogger.Format(navEx)); }
            // 主题设置为"跟随系统"时挂上监听：Windows 深浅色切换时启动器实时跟随
            // v0.15.3：Metro（Win10 怀旧）风格下监听器保持无云母（None），
            // 否则系统深浅色切换会把 Mica 拉回来
            // v0.15.4：Metro 模式关闭 Win11 DWM 圆角窗体（ApplyTheme 在窗口创建前运行，
            // 那时拿不到窗口，所以这里补设；Fluent 恢复 Round）
            try
            {
                if (this is Wpf.Ui.Controls.FluentWindow uiWin)
                    uiWin.WindowCornerPreference = AppSettings.Instance.ThemeStyle == "metro"
                        ? Wpf.Ui.Controls.WindowCornerPreference.DoNotRound
                        : Wpf.Ui.Controls.WindowCornerPreference.Round;
            }
            catch { }

            if (AppSettings.Instance.Theme == "system")
            {
                try
                {
                    var backdrop = AppSettings.Instance.ThemeStyle == "metro"
                        ? Wpf.Ui.Controls.WindowBackdropType.None
                        : App.FluentBackdrop;
                    Wpf.Ui.Appearance.SystemThemeWatcher.Watch(this, backdrop, true);
                }
                catch { }

                // v0.18.0：blur / liquid 材质在窗体底色被主题置实色后重新透明化
                if (AppSettings.Instance.ThemeStyle != "metro")
                    App.ApplyFluentMaterial(this);
            }
            else
            {
                // v0.18.0：固定深浅色下同样补一次材质（blur / liquid 启动期套用）
                if (AppSettings.Instance.ThemeStyle != "metro")
                    App.ApplyFluentMaterial(this);
            }
        };
        // fix7：Esc 返回主页（PCL 同款「返回」）——子页面按 Esc 回到启动页，弹窗不受影响
        //（弹窗是独立 Window，有焦点时主窗口收不到按键）
        System.Windows.Controls.Page? currentPage = null;
        try
        {
            RootNavigation.Navigated += (_, e) =>
            {
                currentPage = e.Page as System.Windows.Controls.Page;
                // v0.16.13：导航历史压栈（后退手势用）；后退触发的导航不重复压栈
                if (currentPage != null)
                {
                    var t = currentPage.GetType();
                    if (!_navBackInFlight && _lastNavType != null && _lastNavType != t)
                        _navHistory.Add(_lastNavType);
                    _lastNavType = t;
                }
                DisableNavigationViewOuterScrollWithRetry(); // v0.1.9：每次导航后确保关闭外层动态滚动
            };
        }
        catch { currentPage = null; }
        Loaded += (_, _) => DisableNavigationViewOuterScrollWithRetry(); // 首次加载同样处理
        // v0.15.0：侧栏超长时滚动（下载分组展开后条目超出窗口高度也可滚动查看，PCL 式）
        Loaded += (_, _) => EnsurePaneScrollableWithRetry();
        RootNavigation.Navigated += (_, _) => EnsurePaneScrollableWithRetry();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != System.Windows.Input.Key.Escape) return;
            if (currentPage is Views.HomePage) return; // 已在主页，无操作
            try { RootNavigation.Navigate(typeof(Views.HomePage)); e.Handled = true; }
            catch (Exception navEx)
            { Services.BootLogger.Error("Esc 返回主页导航失败: " + Services.BootLogger.Format(navEx)); }
        };
        // v0.16.11：页面切换过渡动画（DubiIsland 式丝滑感）—— 内容淡入 + 轻微上移进入
        RootNavigation.Navigated += (_, e) =>
        {
            if (e.Page is not System.Windows.FrameworkElement page) return;
            if (!AppSettings.Instance.PageTransitions || !System.Windows.SystemParameters.ClientAreaAnimation) return;
            try
            {
                var ease = new System.Windows.Media.Animation.CubicEase
                { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut };
                page.BeginAnimation(System.Windows.UIElement.OpacityProperty,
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
            catch { /* 动画失败不影响导航本身 */ }
        };
        // v0.16.11：`--launch <版本>` 自启动消费（桌面快捷方式链路）——
        // 首页导航完成 + 服务就绪后延迟触发；非法版本名弹提示不启动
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
                        "Hardmacro Craft Launcher", System.Windows.MessageBoxButton.OK,
                        System.Windows.MessageBoxImage.Warning);
                    return;
                }
                if (currentPage is Views.HomePage hp)
                    await hp.LaunchAsync(pending);
            }
            catch (Exception launchEx)
            { Services.BootLogger.Error("--launch 自启动失败: " + Services.BootLogger.Format(launchEx)); }
        };
    }

    /// <summary>
    /// v0.16.13：后退（触摸左缘右滑手势 / Esc 长按等共用）。
    /// 回到导航历史中的上一页；无历史返回 false。Wpf.Ui Navigate(类型) 直达。
    /// </summary>
    public bool TryNavigateBack()
    {
        if (_navHistory.Count == 0 || _lastNavType == typeof(Views.HomePage)) return false;
        var target = _navHistory[^1];
        if (target == _lastNavType && _navHistory.Count > 1) target = _navHistory[^2];
        if (target == _lastNavType) return false;
        _navBackInFlight = true;
        try
        {
            RootNavigation.Navigate(target);
            if (_navHistory.Count > 0) _navHistory.RemoveAt(_navHistory.Count - 1);
        }
        catch (Exception navEx)
        { Services.BootLogger.Error("后退导航失败: " + Services.BootLogger.Format(navEx)); }
        finally { _navBackInFlight = false; }
        return true;
    }

    /// <summary>
    /// 侧栏滚轮直连：NavigationViewItem 可能提前吞掉事件，导致滚动条可拖但滚轮不动。
    /// 只处理窗格一侧；NavigationViewContentPresenter 内的页面滚动完全不受影响。
    /// </summary>
    private void OnNavigationPreviewMouseWheel(object sender, System.Windows.Input.MouseWheelEventArgs e)
    {
        if (e.Delta == 0) return;
        var presenter = FindDescendant<Wpf.Ui.Controls.NavigationViewContentPresenter>(RootNavigation);
        if (presenter == null) return;
        var source = e.OriginalSource as System.Windows.DependencyObject;
        if (IsWithin(source, presenter)) return;

        var viewer = FindPaneScrollViewer(source);
        if (viewer == null) return;

        // NavigationView 的窗格需要按物理像素滚动；逻辑条目偏移会让滚轮方向与步长失真。
        viewer.CanContentScroll = false;
        App.ScrollSidebarByWheel(viewer, e.Delta);
        e.Handled = true;
    }

    /// <summary>滚轮与触摸共用：优先事件源所在的可滚动窗格，找不到再取窗格内首个可用滚动器。</summary>
    private System.Windows.Controls.ScrollViewer? FindPaneScrollViewer(System.Windows.DependencyObject? source)
    {
        var presenter = FindDescendant<Wpf.Ui.Controls.NavigationViewContentPresenter>(RootNavigation);
        for (var node = source; node != null; node = ParentOf(node))
        {
            if (node is System.Windows.Controls.ScrollViewer candidate && candidate.ScrollableHeight > 0
                && (presenter == null || !IsWithin(candidate, presenter)))
                return candidate;
        }
        return FindPaneDescendants<System.Windows.Controls.ScrollViewer>(RootNavigation, presenter)
            .FirstOrDefault(sv => sv.ScrollableHeight > 0);
    }

    private static bool IsWithin(System.Windows.DependencyObject? node,
        System.Windows.DependencyObject ancestor)
    {
        for (var current = node; current != null; current = ParentOf(current))
            if (ReferenceEquals(current, ancestor)) return true;
        return false;
    }

    private static System.Windows.DependencyObject? ParentOf(System.Windows.DependencyObject node) =>
        node is System.Windows.Media.Visual or System.Windows.Media.Media3D.Visual3D
            ? System.Windows.Media.VisualTreeHelper.GetParent(node)
            : System.Windows.LogicalTreeHelper.GetParent(node);

    /// <summary>
    /// v0.15.0：确保导航窗格（侧栏）内容超长时可滚动。
    /// Wpf.Ui 的 NavigationView 模板里窗格条目宿主自带 ScrollViewer / ListView，
    /// 但个别状态（分组展开 + 小窗高）滚动条不出现 —— 找到窗格内的滚动宿主，
    /// 强制 VerticalScrollBarVisibility=Auto（内容区 presenter 的动态滚动不受影响，
    /// 那是另一个控件，且已被 DisableNavigationViewOuterScrollWithRetry 单独处理）。
    /// </summary>
    private void EnsurePaneScrollableWithRetry()
    {
        for (var i = 0; i < 6; i++)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                try
                {
                    var presenter = FindDescendant<Wpf.Ui.Controls.NavigationViewContentPresenter>(RootNavigation);
                    // 窗格内的 ScrollViewer（跳过内容区的动态 ScrollViewer）
                    EnsureScrollable(FindPaneDescendants<System.Windows.Controls.ScrollViewer>(RootNavigation, presenter));
                    // 窗格内的 ListView（自带模板 ScrollViewer，Auto 即可滚动）
                    foreach (var lv in FindPaneDescendants<System.Windows.Controls.ListView>(RootNavigation, presenter))
                    {
                        System.Windows.Controls.ScrollViewer.SetVerticalScrollBarVisibility(lv,
                            System.Windows.Controls.ScrollBarVisibility.Auto);
                        // v0.15.9：侧栏滚轮修复 —— 全局滚轮处理器按像素步长（66px/格）
                        // 计算，而窗格 ListView 默认逻辑滚动（单位 = 条目），66px 会被
                        // 当成 66 个条目 → 滚动跳动 / 失效。统一转像素滚动。
                        lv.SetValue(System.Windows.Controls.ScrollViewer.CanContentScrollProperty, false);
                    }
                }
                catch { /* 模板未实例化时静默跳过（下轮重试） */ }
            }), i == 0 ? System.Windows.Threading.DispatcherPriority.Loaded
                       : System.Windows.Threading.DispatcherPriority.Background);
        }
    }

    private static void EnsureScrollable(IEnumerable<System.Windows.Controls.ScrollViewer> viewers)
    {
        foreach (var sv in viewers)
        {
            if (sv.VerticalScrollBarVisibility == System.Windows.Controls.ScrollBarVisibility.Auto) continue;
            sv.VerticalScrollBarVisibility = System.Windows.Controls.ScrollBarVisibility.Auto;
        }
    }

    /// <summary>收集 target 之外（= 窗格侧）的指定类型后代。</summary>
    private static IEnumerable<T> FindPaneDescendants<T>(System.Windows.DependencyObject? root,
        System.Windows.DependencyObject? excludeSubtree) where T : System.Windows.DependencyObject
    {
        if (root == null) yield break;
        if (ReferenceEquals(root, excludeSubtree)) yield break;
        if (root is T hit) yield return hit;
        var count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
            foreach (var r in FindPaneDescendants<T>(System.Windows.Media.VisualTreeHelper.GetChild(root, i), excludeSubtree))
                yield return r;
    }

    /// <summary>
    /// v0.1.11：带重试的外层滚动禁用。v0.1.9 的实现只在导航瞬间找一次 presenter，
    /// 模板尚未实例化时静默失败且不再补试 —— 首页日志展开仍可能包进 DynamicScrollViewer
    /// 出现整页滚动。现在在导航后按 Loaded / Background 优先级重试多次，直到成功关闭为止。
    /// </summary>
    private void DisableNavigationViewOuterScrollWithRetry()
    {
        for (var i = 0; i < 6; i++)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                var presenter = FindDescendant<Wpf.Ui.Controls.NavigationViewContentPresenter>(RootNavigation);
                presenter?.SetValue(
                    Wpf.Ui.Controls.NavigationViewContentPresenter.IsDynamicScrollViewerEnabledProperty,
                    false);
            }), i == 0 ? System.Windows.Threading.DispatcherPriority.Loaded
                       : System.Windows.Threading.DispatcherPriority.Background);
        }
    }

    private static T? FindDescendant<T>(System.Windows.DependencyObject? d) where T : System.Windows.DependencyObject
    {
        if (d == null) return null;
        if (d is T hit) return hit;
        var count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(d);
        for (var i = 0; i < count; i++)
        {
            var r = FindDescendant<T>(System.Windows.Media.VisualTreeHelper.GetChild(d, i));
            if (r != null) return r;
        }
        return null;
    }
}
