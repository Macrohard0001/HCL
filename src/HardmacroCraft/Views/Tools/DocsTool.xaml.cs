using System.Windows;
using System.Windows.Controls;

namespace HardmacroCraft.Views.Tools;

/// <summary>
/// v0.20.8：使用手册查看器 —— WebView2 加载内置离线手册（hcl.web/Manual/index.html）。
/// WebView2 初始化失败时展示兜底文案（不崩溃）。
/// </summary>
public partial class DocsTool : UserControl
{
    public DocsTool()
    {
        InitializeComponent();
        Loaded += async (_, _) =>
        {
            try
            {
                var userData = System.IO.Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "HardmacroCraft", "WebView2");
                var env = await Microsoft.Web.WebView2.Core.CoreWebView2Environment
                    .CreateAsync(userDataFolder: userData);
                await WvDocs.EnsureCoreWebView2Async(env);
                WvDocs.CoreWebView2.SetVirtualHostNameToFolderMapping(
                    "hcl.web", Services.WebAssets.Root,
                    Microsoft.Web.WebView2.Core.CoreWebView2HostResourceAccessKind.Allow);
                WvDocs.CoreWebView2.Navigate("https://hcl.web/Manual/index.html");
            }
            catch (Exception ex)
            {
                Services.BootLogger.Error("手册 WebView2 初始化失败: " + Services.BootLogger.Format(ex));
                WvDocs.Visibility = Visibility.Collapsed;
                TxtDocsFallback.Visibility = Visibility.Visible;
            }
        };
    }
}
