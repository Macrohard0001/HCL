using System;
using System.IO;
using System.Reflection;

namespace HardmacroCraft.Services;

/// <summary>
/// v0.20.4：网页探索器静态资源定位。
/// 普通安装：直接用 exe 同目录的 Assets/Web。
/// 单文件版（只分发 exe）：Assets/Web 已编译进程序集，首次运行时解压到
/// %LOCALAPPDATA%\HardmacroCraft\web-assets\&lt;版本&gt; 供 WebView2 / 回环服务读取。
/// </summary>
public static class WebAssets
{
    // v0.20.6：清单名按 LogicalName 生成（Assets/Web/…），保留 Mirror 等子目录层级
    private const string Prefix = "Assets/Web/";
    private static string? _root;

    /// <summary>Assets/Web 目录（带内置解压兜底，永远返回一个可用路径）。</summary>
    public static string Root => _root ??= Resolve();

    private static string Resolve()
    {
        var onDisk = Path.Combine(AppContext.BaseDirectory, "Assets", "Web");
        try
        {
            if (File.Exists(Path.Combine(onDisk, "Explorer.html"))) return onDisk;

            var asm = typeof(WebAssets).Assembly;
            var tag = asm.GetName().Version?.ToString() ?? "dev";
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "HardmacroCraft", "web-assets", tag);
            var marker = Path.Combine(dir, "Explorer.html");
            if (!File.Exists(marker))
            {
                Directory.CreateDirectory(dir);
                foreach (var name in asm.GetManifestResourceNames())
                {
                    var normalized = name.Replace('\\', '/');
                    if (!normalized.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)) continue;
                    // v0.20.6：按目录层级解压（Mirror/…、icon/… 等子目录必须原样还原）
                    var relative = normalized.Substring(Prefix.Length)
                        .Replace('/', Path.DirectorySeparatorChar);
                    var dstPath = Path.Combine(dir, relative);
                    var dstDir = Path.GetDirectoryName(dstPath);
                    if (!string.IsNullOrEmpty(dstDir)) Directory.CreateDirectory(dstDir);
                    using var src = asm.GetManifestResourceStream(name);
                    if (src is null) continue;
                    using var dst = File.Create(dstPath);
                    src.CopyTo(dst);
                }
            }
            return File.Exists(marker) ? dir : onDisk;
        }
        catch (Exception ex)
        {
            BootLogger.Error("内置网页资源解压失败: " + BootLogger.Format(ex));
            return onDisk;
        }
    }
}
