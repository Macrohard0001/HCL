using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace HardmacroCraft.Services;

/// <summary>
/// 子窗口标题栏助手（fix5）：ExtendsContentIntoTitleBar=true 的 FluentWindow
/// 若模板里没有 ui:TitleBar，WPF 不会绘制任何系统标题栏按钮，
/// 窗口只能 Alt+F4 关闭（「账号管理 / 游戏安装等子窗口没有关闭按钮」的根因）。
/// 本助手把原内容包进 Grid，并在顶部挂一条 Wpf.Ui 标题栏（含最小化 / 最大化 / 关闭按钮，
/// NoResize 窗口自动隐藏最小化 / 最大化，只保留关闭）。
/// </summary>
public static class FluentDialog
{
    private static bool IsMetro => string.Equals(
        AppSettings.Instance.ThemeStyle, "metro", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Metro 子窗口统一使用 Win10 实色直角窗框；Fluent 分支完全空操作。
    /// 同时合并页面同款控件字典，保证代码构建的窗口与主页面使用同一套样式。
    /// </summary>
    public static void ApplyMetroChrome(Window win)
    {
        if (!IsMetro) return;

        var hasControls = win.Resources.MergedDictionaries.Any(d =>
            d.Source?.OriginalString.Contains("Themes/Win10Controls.xaml") == true);
        if (!hasControls)
        {
            win.Resources.MergedDictionaries.Add(new ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/Themes/Win10Controls.xaml"),
            });
        }

        if (win is Wpf.Ui.Controls.FluentWindow fluent)
        {
            try { fluent.WindowBackdropType = Wpf.Ui.Controls.WindowBackdropType.None; }
            catch { /* 不支持的平台保留系统背景，不阻断弹窗 */ }
            try { fluent.WindowCornerPreference = Wpf.Ui.Controls.WindowCornerPreference.DoNotRound; }
            catch { /* 旧系统不支持 DWM 角偏好时忽略 */ }
        }
        win.SetResourceReference(Window.BackgroundProperty, "ApplicationBackgroundBrush");

        // MahApps 与普通 Window 也统一关闭 Win11 DWM 圆角；不支持的系统直接忽略返回值。
        win.SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(win).Handle;
            if (handle == IntPtr.Zero) return;
            var preference = 1; // DWMWCP_DONOTROUND
            _ = DwmSetWindowAttribute(handle, 33, ref preference, Marshal.SizeOf<int>());
        };
        win.Loaded += (_, _) =>
        {
            // 等 Wpf.Ui TitleBar 自身的 Loaded 先执行完毕再替换；
            // 同步移除会让其 OnLoaded 访问不到所属 Window。
            win.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (win.Content is DependencyObject root) ReplaceTitleBars(root, win);
            }), System.Windows.Threading.DispatcherPriority.Background);
        };
    }

    /// <summary>
    /// Wpf.Ui 4.3 的标题栏按钮在 MahApps / Metro 字典组合下会出现空按钮。
    /// Metro 弹窗改用明确绘制的 Win10 标题栏，避免图标依赖被套用样式吞掉。
    /// </summary>
    private static void ReplaceTitleBars(DependencyObject root, Window win)
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is Wpf.Ui.Controls.TitleBar titleBar)
            {
                if (VisualTreeHelper.GetParent(titleBar) is not Panel panel) continue;
                var index = panel.Children.IndexOf(titleBar);
                if (index < 0) continue;

                var replacement = CreateMetroTitleBar(
                    win, titleBar.Title ?? win.Title ?? string.Empty,
                    titleBar.ShowMinimize, titleBar.ShowMaximize, titleBar.ShowClose);
                Grid.SetRow(replacement, Grid.GetRow(titleBar));
                Grid.SetRowSpan(replacement, Grid.GetRowSpan(titleBar));
                Grid.SetColumn(replacement, Grid.GetColumn(titleBar));
                Grid.SetColumnSpan(replacement, Grid.GetColumnSpan(titleBar));
                panel.Children.RemoveAt(index);
                panel.Children.Insert(index, replacement);
            }
            else
            {
                ReplaceTitleBars(child, win);
            }
        }
    }

    private static FrameworkElement CreateMetroTitleBar(
        Window win, string title, bool showMinimize, bool showMaximize, bool showClose)
    {
        var root = new Border
        {
            Height = 32,
            SnapsToDevicePixels = true,
            UseLayoutRounding = true,
        };
        root.SetResourceReference(Border.BackgroundProperty, "ApplicationBackgroundBrush");

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var caption = new TextBlock
        {
            Text = title,
            FontSize = 12,
            Margin = new Thickness(12, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        caption.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");
        grid.Children.Add(caption);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        Grid.SetColumn(buttons, 1);
        grid.Children.Add(buttons);

        if (showMinimize)
            buttons.Children.Add(CreateCaptionButton("—", "TitleBarMinimizeButton", "最小化", false,
                () => win.WindowState = WindowState.Minimized));

        TextBlock? maximizeIcon = null;
        if (showMaximize)
        {
            var maximizeButton = CreateCaptionButton("□", "TitleBarMaximizeButton", "最大化", false, () =>
                win.WindowState = win.WindowState == WindowState.Maximized
                    ? WindowState.Normal
                    : WindowState.Maximized);
            maximizeIcon = (TextBlock)maximizeButton.Content;
            buttons.Children.Add(maximizeButton);
        }

        if (showClose)
            buttons.Children.Add(CreateCaptionButton("×", "TitleBarCloseButton", "关闭", true, win.Close));

        if (maximizeIcon is not null)
        {
            win.StateChanged += (_, _) =>
            {
                var maximized = win.WindowState == WindowState.Maximized;
                maximizeIcon.Text = maximized ? "❐" : "□";
                AutomationProperties.SetName(
                    (Button)maximizeIcon.Parent!, maximized ? "还原" : "最大化");
            };
        }

        root.MouseLeftButtonDown += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject source && IsCaptionButton(source)) return;
            if (e.ClickCount == 2 && showMaximize)
            {
                win.WindowState = win.WindowState == WindowState.Maximized
                    ? WindowState.Normal
                    : WindowState.Maximized;
                return;
            }
            if (e.LeftButton == MouseButtonState.Pressed)
            {
                try { win.DragMove(); }
                catch (InvalidOperationException) { /* 鼠标状态变化时安全忽略 */ }
            }
        };

        root.Child = grid;
        return root;
    }

    private static Button CreateCaptionButton(
        string glyph, string automationId, string name, bool isClose, Action onClick)
    {
        var icon = new TextBlock
        {
            Text = glyph,
            FontFamily = new FontFamily("Segoe UI"),
            FontSize = isClose ? 16 : 14,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            TextAlignment = TextAlignment.Center,
        };
        var button = new Button
        {
            Width = 46,
            Height = 32,
            Padding = new Thickness(0),
            BorderThickness = new Thickness(0),
            Background = Brushes.Transparent,
            Content = icon,
        };
        button.SetResourceReference(Control.ForegroundProperty, "TextFillColorPrimaryBrush");
        AutomationProperties.SetAutomationId(button, automationId);
        AutomationProperties.SetName(button, name);

        var template = new ControlTemplate(typeof(Button));
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetBinding(Border.BackgroundProperty, new Binding("Background")
        {
            RelativeSource = new RelativeSource(RelativeSourceMode.TemplatedParent),
        });
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        presenter.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        presenter.SetBinding(ContentPresenter.ContentProperty, new Binding("Content")
        {
            RelativeSource = new RelativeSource(RelativeSourceMode.TemplatedParent),
        });
        border.AppendChild(presenter);
        template.VisualTree = border;

        var style = new Style(typeof(Button));
        style.Setters.Add(new Setter(Control.TemplateProperty, template));
        var hover = new Trigger { Property = Button.IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(Control.BackgroundProperty, isClose
            ? new SolidColorBrush(Color.FromRgb(232, 17, 35))
            : new DynamicResourceExtension("SubtleFillColorSecondary")));
        if (isClose) hover.Setters.Add(new Setter(Control.ForegroundProperty, Brushes.White));
        style.Triggers.Add(hover);
        button.Style = style;
        button.Click += (_, _) => onClick();
        return button;
    }

    private static bool IsCaptionButton(DependencyObject source)
    {
        for (DependencyObject? current = source; current is not null;
             current = VisualTreeHelper.GetParent(current))
        {
            if (current is Button) return true;
        }
        return false;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(
        IntPtr hwnd, int attribute, ref int value, int valueSize);

    public static void SetContent(Window win, FrameworkElement content)
    {
        ApplyMetroChrome(win);
        var resizable = win.ResizeMode is ResizeMode.CanResize or ResizeMode.CanResizeWithGrip
            or ResizeMode.CanMinimize;
        FrameworkElement tb;
        if (IsMetro)
        {
            tb = CreateMetroTitleBar(
                win, win.Title ?? string.Empty,
                resizable,
                win.ResizeMode is ResizeMode.CanResize or ResizeMode.CanResizeWithGrip,
                true);
        }
        else
        {
            tb = new Wpf.Ui.Controls.TitleBar
            {
                Title = win.Title ?? string.Empty,
                Padding = new Thickness(10, 8, 0, 0),
                ShowMinimize = resizable,
                ShowMaximize = win.ResizeMode is ResizeMode.CanResize or ResizeMode.CanResizeWithGrip,
                ShowClose = true,
            };
        }

        // fix7：Esc 关闭窗口（PCL 同款）—— 所有走本助手的弹窗统一生效
        win.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) win.Close();
        };

        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        Grid.SetRow(tb, 0);
        root.Children.Add(tb);
        Grid.SetRow(content, 1);
        root.Children.Add(content);
        win.Content = root;
    }
}
