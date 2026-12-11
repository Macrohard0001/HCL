using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace HardmacroCraft.Services;

/// <summary>支持"后退"手势的壳窗口（Metro / Fluent 双壳实现）。</summary>
public interface IBackNavigation
{
    /// <summary>回到上一页；已在首页 / 无历史返回 false。</summary>
    bool TryNavigateBack();
}

/// <summary>
/// v0.16.13 原生触摸增强（UWP 式体验）。在此前 v0.15.2 的 ScrollViewer 触摸平移
/// （PanningMode=VerticalOnly + 惯性减速）基础上补齐四块：
/// ① 触摸按下视觉反馈：任意 ButtonBase 按下时整体降低不透明度（WPF 触摸不触发
///    IsMouseOver / IsPressed 视觉态，触摸点击此前毫无反馈、像"没按上"）；
/// ② 左缘右滑后退手势（UWP 灵魂手势）：触摸起点在窗口左缘 ≤36px、水平右滑 >110px
///    且水平位移 ≥2× 垂直位移 → 调用壳的 TryNavigateBack()；
/// ③ TextBox 触摸调起系统触摸键盘（Win10 桌面模式不自动弹，TabTip 兜底；节流 5s）；
/// ④ 惯性 / 平移参数沿用 v0.15.2（0.006 减速，实测接近系统手感）。
/// 全部通过 EventManager 类处理器全局生效，页面零侵入；Enable() 幂等。
/// </summary>
public static class TouchSupport
{
    private static bool _enabled;

    // ① 按下反馈状态（ButtonBase → 原始 Opacity）
    private static readonly Dictionary<ButtonBase, double> _pressed = new();

    // ② 后退手势状态（TouchDevice → 起点 / 已触发标记）
    private static readonly Dictionary<TouchDevice, Point> _edgeStarts = new();
    private static readonly HashSet<TouchDevice> _backFired = new();

    // ③ 触摸键盘节流
    private static DateTime _kbLastAttempt;

    /// <summary>左缘手势区宽度 / 右滑触发位移（px）。</summary>
    public const double EdgeWidth = 36, BackSwipeDistance = 110;

    // ④ 侧栏专用纵向拖动：原生 PanningMode 会被内层 ListBox / NavigationView
    // 的 ScrollViewer 抢先捕获。这里在窗格预览阶段判定方向，达到阈值后才接管；
    // 轻点不捕获、不Handled，导航项和分组按钮仍按原逻辑响应。
    private const double SidebarDragThreshold = 8;
    private static readonly Dictionary<int, SidebarDragState> _sidebarDrags = new();

    private sealed class SidebarDragState
    {
        public SidebarDragState(UIElement pane, ScrollViewer viewer, Point start)
        {
            Pane = pane;
            Viewer = viewer;
            Start = start;
            StartOffset = viewer.VerticalOffset;
            LastY = start.Y;
            LastMoveUtc = DateTime.UtcNow;
        }

        public UIElement Pane { get; }
        public ScrollViewer Viewer { get; }
        public Point Start { get; }
        public double StartOffset { get; }
        public bool Dragging { get; set; }
        // 甩动惯性采样（px / ms）：保留最近两帧算松手速度
        public DateTime LastMoveUtc { get; set; }
        public double LastY { get; set; }
        public double VelocityPxPerMs { get; set; }
    }

    /// <summary>
    /// 为一个导航窗格启用直接触摸拖动。viewerResolver 按事件源选择真正可滚动的侧栏
    /// ScrollViewer；isExcluded 用于排除正文等不应被接管的子树（Fluent 必须排除内容区）。
    /// </summary>
    public static void EnableSidebarTouch(
        UIElement pane,
        Func<DependencyObject?, ScrollViewer?> viewerResolver,
        Func<DependencyObject?, bool>? isExcluded = null)
    {
        ArgumentNullException.ThrowIfNull(pane);
        ArgumentNullException.ThrowIfNull(viewerResolver);

        pane.AddHandler(UIElement.PreviewTouchDownEvent,
            new EventHandler<TouchEventArgs>((_, e) =>
                OnSidebarTouchDown(pane, viewerResolver, isExcluded, e)), handledEventsToo: true);
        pane.AddHandler(UIElement.PreviewTouchMoveEvent,
            new EventHandler<TouchEventArgs>((_, e) => OnSidebarTouchMove(e)), handledEventsToo: true);
        pane.AddHandler(UIElement.PreviewTouchUpEvent,
            new EventHandler<TouchEventArgs>((_, e) => OnSidebarTouchUp(e)), handledEventsToo: true);
        if (pane is FrameworkElement fe)
            fe.Unloaded += (_, _) => ClearSidebarTouches(pane);
    }

    private static void OnSidebarTouchDown(
        UIElement pane,
        Func<DependencyObject?, ScrollViewer?> viewerResolver,
        Func<DependencyObject?, bool>? isExcluded,
        TouchEventArgs e)
    {
        try
        {
            var source = e.OriginalSource as DependencyObject;
            if (isExcluded?.Invoke(source) == true || _backFired.Contains((TouchDevice)e.Device)) return;
            // 同一窗格一次只跟踪一根手指，避免双指触控互相争抢偏移量。
            if (_sidebarDrags.Values.Any(s => ReferenceEquals(s.Pane, pane))) return;

            var viewer = viewerResolver(source);
            if (viewer is not { ScrollableHeight: > 0 }) return;

            // 必须在原生 ScrollViewer 的 TouchDown 类处理器之前关闭窗格内 panning，
            // 否则内层滚动器会先捕获 TouchDevice，外层只能收到不完整的移动序列。
            DisableNativeSidebarPanning(pane, isExcluded);
            viewer.CanContentScroll = false; // 侧栏统一按物理像素，而非逻辑条目滚动
            _sidebarDrags[e.TouchDevice.Id] = new SidebarDragState(
                pane, viewer, e.GetTouchPoint(pane).Position);
        }
        catch { /* 模板尚在重建时保留原行为，不影响导航 */ }
    }

    private static void OnSidebarTouchMove(TouchEventArgs e)
    {
        if (!_sidebarDrags.TryGetValue(e.TouchDevice.Id, out var state)) return;
        try
        {
            // 已识别为左缘后退手势后，不允许同一根手指再转成侧栏滚动。
            if (_backFired.Contains((TouchDevice)e.Device))
            {
                _sidebarDrags.Remove(e.TouchDevice.Id);
                return;
            }

            var p = e.GetTouchPoint(state.Pane).Position;
            var dx = p.X - state.Start.X;
            var dy = p.Y - state.Start.Y;
            if (!state.Dragging)
            {
                // 明显横向移动交给分组、后退等原手势，不做纵向滚动。
                if (Math.Abs(dx) >= SidebarDragThreshold && Math.Abs(dx) > Math.Abs(dy))
                {
                    _sidebarDrags.Remove(e.TouchDevice.Id);
                    return;
                }
                if (Math.Abs(dy) < SidebarDragThreshold || Math.Abs(dy) < Math.Abs(dx) * 1.2)
                    return;

                state.Dragging = true;
                SmoothScroll.Cancel(state.Viewer);
                state.Pane.CaptureTouch(e.TouchDevice);
            }

            // 内容跟手：手指向上（dy<0）→ VerticalOffset 增大，内容向下翻。
            var target = Math.Clamp(state.StartOffset - dy, 0, state.Viewer.ScrollableHeight);
            state.Viewer.ScrollToVerticalOffset(target);

            // v0.17.0：松手惯性采样（指数平滑，窗口期 ~50ms 内的两帧估速）。
            var now = DateTime.UtcNow;
            var dt = (now - state.LastMoveUtc).TotalMilliseconds;
            if (dt > 1 && dt < 50)
                state.VelocityPxPerMs =
                    0.6 * (state.LastY - p.Y) / dt + 0.4 * state.VelocityPxPerMs;
            else if (dt >= 50)
                state.VelocityPxPerMs = 0; // 停顿即归零，悬停后松手不滑
            state.LastMoveUtc = now;
            state.LastY = p.Y;

            e.Handled = true; // 阻止内层 panning 再滚一次，并抑制拖动后的误点击
        }
        catch { }
    }

    private static void OnSidebarTouchUp(TouchEventArgs e)
    {
        if (!_sidebarDrags.TryGetValue(e.TouchDevice.Id, out var state)) return;
        try
        {
            if (state.Dragging)
            {
                e.Handled = true;
                // v0.17.0：甩动惯性 —— 快速滑动后内容依速度滑行减速（UWP 手感）。
                // SmoothScroll 指数逼近目标，可被任何用户滚动立即打断。
                var v = state.VelocityPxPerMs;
                if (Math.Abs(v) > 0.25)
                    SmoothScroll.ScrollTo(state.Viewer, state.Viewer.VerticalOffset + v * 320);
            }
            if (ReferenceEquals(e.TouchDevice.Captured, state.Pane))
                state.Pane.ReleaseTouchCapture(e.TouchDevice);
        }
        catch { }
        finally { _sidebarDrags.Remove(e.TouchDevice.Id); }
    }

    private static void ClearSidebarTouches(UIElement pane)
    {
        foreach (var id in _sidebarDrags.Where(kv => ReferenceEquals(kv.Value.Pane, pane))
                     .Select(kv => kv.Key).ToArray())
            _sidebarDrags.Remove(id);
    }

    private static void DisableNativeSidebarPanning(
        DependencyObject node, Func<DependencyObject?, bool>? isExcluded)
    {
        if (isExcluded?.Invoke(node) == true) return;
        if (node is ScrollViewer sv) sv.PanningMode = PanningMode.None;
        if (node is not System.Windows.Media.Visual
            and not System.Windows.Media.Media3D.Visual3D) return;
        var count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(node);
        for (var i = 0; i < count; i++)
            DisableNativeSidebarPanning(
                System.Windows.Media.VisualTreeHelper.GetChild(node, i), isExcluded);
    }

    public static void Enable()
    {
        if (_enabled) return; // 幂等：类处理器重复注册会双触发
        _enabled = true;

        // ① ButtonBase 按下 / 抬起（handledEventsToo：元素可能吃掉触摸事件）
        EventManager.RegisterClassHandler(typeof(ButtonBase), UIElement.TouchDownEvent,
            new EventHandler<TouchEventArgs>(OnButtonTouchDown), handledEventsToo: true);
        EventManager.RegisterClassHandler(typeof(ButtonBase), UIElement.TouchUpEvent,
            new EventHandler<TouchEventArgs>(OnButtonTouchUp), handledEventsToo: true);

        // ② 左缘右滑后退（Window 级冒泡，handledEventsToo 让 ScrollViewer 平移中的
        //    TouchMove 也能进入判定 —— panning 与手势并存时仍可后退）
        EventManager.RegisterClassHandler(typeof(Window), UIElement.TouchDownEvent,
            new EventHandler<TouchEventArgs>(OnWindowTouchDown), handledEventsToo: true);
        EventManager.RegisterClassHandler(typeof(Window), UIElement.TouchMoveEvent,
            new EventHandler<TouchEventArgs>(OnWindowTouchMove), handledEventsToo: true);
        EventManager.RegisterClassHandler(typeof(Window), UIElement.TouchUpEvent,
            new EventHandler<TouchEventArgs>(OnWindowTouchUp), handledEventsToo: true);

        // ③ TextBox 触摸 → 触摸键盘
        EventManager.RegisterClassHandler(typeof(TextBox), UIElement.TouchDownEvent,
            new EventHandler<TouchEventArgs>(OnTextBoxTouchDown), handledEventsToo: true);

        Services.BootLogger.Info("触摸增强已启用：按下反馈 / 左缘后退手势 / 触摸键盘");
    }

    // ---------- ① 按下视觉反馈 ----------

    private static void OnButtonTouchDown(object sender, TouchEventArgs e)
    {
        try
        {
            if (_pressed.ContainsKey((ButtonBase)sender)) return;
            _pressed[(ButtonBase)sender] = ((ButtonBase)sender).Opacity;
            ((ButtonBase)sender).Opacity *= 0.6; // UWP 式按压反馈：整钮半透
        }
        catch { /* 视觉反馈永不致命 */ }
    }

    private static void OnButtonTouchUp(object sender, TouchEventArgs e)
    {
        try
        {
            if (sender is ButtonBase b && _pressed.TryGetValue(b, out var orig))
            {
                b.Opacity = orig;
                _pressed.Remove(b);
            }
        }
        catch { }
    }

    // ---------- ② 左缘右滑后退 ----------

    private static void OnWindowTouchDown(object sender, TouchEventArgs e)
    {
        try
        {
            var p = e.GetTouchPoint((IInputElement)sender).Position;
            if (p.X <= EdgeWidth)
                _edgeStarts[(TouchDevice)e.Device] = p;
            else
                _edgeStarts.Remove((TouchDevice)e.Device);
            _backFired.Remove((TouchDevice)e.Device);
        }
        catch { }
    }

    private static void OnWindowTouchMove(object sender, TouchEventArgs e)
    {
        try
        {
            var dev = (TouchDevice)e.Device;
            if (!_edgeStarts.TryGetValue(dev, out var start)) return;
            if (_backFired.Contains(dev)) return;
            var p = e.GetTouchPoint((IInputElement)sender).Position;
            var dx = p.X - start.X;
            var dy = Math.Abs(p.Y - start.Y);
            // 右滑 >110px 且基本水平（dx ≥ 2×dy）才认定后退手势，避免误伤纵向平移
            if (dx > BackSwipeDistance && dx >= dy * 2 && sender is IBackNavigation back)
            {
                _backFired.Add(dev);
                back.TryNavigateBack();
            }
        }
        catch { }
    }

    private static void OnWindowTouchUp(object sender, TouchEventArgs e)
    {
        _edgeStarts.Remove((TouchDevice)e.Device);
        _backFired.Remove((TouchDevice)e.Device);
    }

    // ---------- ③ 触摸键盘 ----------

    private static void OnTextBoxTouchDown(object sender, TouchEventArgs e) => EnsureTouchKeyboard();

    /// <summary>调起系统触摸键盘（TabTip.exe，Win10 桌面模式不自动弹；失败静默）。</summary>
    private static void EnsureTouchKeyboard()
    {
        try
        {
            if ((DateTime.UtcNow - _kbLastAttempt).TotalSeconds < 5) return;
            _kbLastAttempt = DateTime.UtcNow;
            var tabTip = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.CommonProgramFiles),
                "microsoft shared", "ink", "TabTip.exe");
            if (File.Exists(tabTip))
                Process.Start(new ProcessStartInfo(tabTip) { UseShellExecute = true });
        }
        catch { /* 触摸键盘属增强体验，任何失败静默 */ }
    }
}
