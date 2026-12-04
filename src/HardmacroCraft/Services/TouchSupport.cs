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
