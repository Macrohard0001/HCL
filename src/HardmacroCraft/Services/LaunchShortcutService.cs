using System.IO;

namespace HardmacroCraft.Services;

/// <summary>
/// v0.16.11 桌面快捷方式生成（HMCL 同款实用功能）：
/// 为指定版本在桌面创建 .lnk，双击 = 启动器带 `--launch &lt;版本&gt;` 自启并自动拉起游戏。
/// 参数构造为纯逻辑（进测试）；.lnk 写入走 WScript.Shell COM（仅 Windows，
/// 沙箱/无头环境不存在，运行时隔离）。
/// </summary>
public static class LaunchShortcutService
{
    /// <summary>启动器自启动版本的命令行开关（App.OnStartup 解析同名开关）。</summary>
    public const string LaunchSwitch = "--launch";

    /// <summary>
    /// 构造快捷方式的目标参数：`--launch &lt;版本&gt;`。
    /// 版本名含空格时加引号（.lnk 参数以空白分隔，引号成对包裹，内部不允许出现引号）。
    /// 版本名为空 / 含引号 / 含非法路径字符时返回 null（调用方拒绝生成）。
    /// </summary>
    public static string? BuildArguments(string? version)
    {
        if (string.IsNullOrWhiteSpace(version)) return null;
        var v = version.Trim();
        if (v.Contains('"') || v.Contains('\'')) return null;
        foreach (var c in Path.GetInvalidFileNameChars())
            if (v.Contains(c)) return null;
        // 版本名含空格时加引号（.lnk 参数以空白分隔，引号成对包裹）；已过滤非法字符
        return v.Contains(' ') ? $"{LaunchSwitch} \"{v}\"" : $"{LaunchSwitch} {v}";
    }

    /// <summary>快捷方式显示名：&lt;版本名&gt;.lnk（非法文件字符替换为空格）。</summary>
    public static string ShortcutFileName(string version)
    {
        var name = version.Trim();
        foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, ' ');
        return name.Trim() + ".lnk";
    }

    /// <summary>桌面目录（Environment.SpecialFolder.Desktop，指向当前用户可见桌面）。</summary>
    public static string DesktopDir => Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);

    /// <summary>
    /// 在桌面创建版本快捷方式。返回生成的 .lnk 全路径。
    /// 仅 Windows 可用（WScript.Shell COM）；其他平台抛 PlatformNotSupportedException。
    /// </summary>
    public static string CreateOnDesktop(string version, string launcherExePath)
    {
        var args = BuildArguments(version)
            ?? throw new ArgumentException("版本名无法用于快捷方式参数: " + version);
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("桌面快捷方式仅 Windows 支持");

        var shortcutPath = Path.Combine(DesktopDir, ShortcutFileName(version));
        var shellType = Type.GetTypeFromProgID("WScript.Shell")
            ?? throw new InvalidOperationException("WScript.Shell COM 不可用");
        dynamic shell = Activator.CreateInstance(shellType)!;
        dynamic link = shell.CreateShortcut(shortcutPath);
        try
        {
            link.TargetPath = launcherExePath;
            link.Arguments = args;
            link.WorkingDirectory = Path.GetDirectoryName(launcherExePath) ?? "";
            link.Description = "Hardmacro Craft Launcher · " + version;
            link.Save();
        }
        finally
        {
            System.Runtime.InteropServices.Marshal.FinalReleaseComObject(link);
            System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shell);
        }
        return shortcutPath;
    }
}
