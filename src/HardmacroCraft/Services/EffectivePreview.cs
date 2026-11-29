namespace HardmacroCraft.Services;

/// <summary>
/// v0.16.11 版本设置「生效预览」（PCL 式实际生效一览，纯计算进测试）：
/// 把「版本覆盖 &gt; 全局设置」的合成规则集中到一处 —— 设置窗口用它实时回显
/// 启动时将真正使用的隔离 / Java / 内存 / 窗口 / JVM 参数。
/// </summary>
public static class EffectivePreview
{
    /// <summary>预览行：Key = 字段标识（窗口侧按语言键查标签），Value = 生效值文本，Auto = 自动检测。</summary>
    public sealed record Line(string Key, string Value, bool Overridden, bool Auto = false);

    /// <summary>合成输入（全局值由调用方从 AppSettings 读取；推荐值由窗口按版本计算）。</summary>
    public sealed record Input
    {
        public bool? IsoOverride { get; init; }
        public bool GlobalIso { get; init; }
        public string VersionJava { get; init; } = "";
        public string GlobalJava { get; init; } = "";
        public string AutoJavaName { get; init; } = "";   // 启动器自动选择的 Java（空 = 无）
        public bool? MemAuto { get; init; }
        public int MemMb { get; init; }
        public bool GlobalMemAuto { get; init; }
        public int GlobalMemMb { get; init; }
        public int RecommendedMemMb { get; init; }
        public string WinMode { get; init; } = "";
        public int WinW { get; init; }
        public int WinH { get; init; }
        public string CustomJvm { get; init; } = "";
        public string GlobalJvm { get; init; } = "";
        public string QuickServer { get; init; } = "";
    }

    /// <summary>生成生效预览行（顺序：隔离 → Java → 内存 → 窗口 → JVM → 进服）。</summary>
    public static List<Line> Compose(Input i) => new()
    {
        Iso(i),
        Java(i),
        Memory(i),
        Window(i),
        Jvm(i),
        Server(i),
    };

    private static Line Iso(Input i)
    {
        var eff = i.IsoOverride ?? i.GlobalIso;
        return new Line("iso",
            eff ? "on" : "off",
            i.IsoOverride.HasValue);
    }

    private static Line Java(Input i)
    {
        if (!string.IsNullOrWhiteSpace(i.VersionJava))
            return new Line("java", i.VersionJava.Trim(), true);
        if (!string.IsNullOrWhiteSpace(i.GlobalJava))
            return new Line("java", i.GlobalJava.Trim(), false);
        return string.IsNullOrWhiteSpace(i.AutoJavaName)
            ? new Line("java", "auto-none", false)
            : new Line("java", i.AutoJavaName, false);
    }

    private static Line Memory(Input i)
    {
        var auto = i.MemAuto ?? i.GlobalMemAuto;
        var mb = auto ? i.RecommendedMemMb : (i.MemAuto.HasValue ? i.MemMb : i.GlobalMemMb);
        // 手动值未设置（0）时按全局手动值回退；都为 0 则按推荐值
        if (!auto && mb <= 0) mb = i.GlobalMemMb > 0 ? i.GlobalMemMb : i.RecommendedMemMb;
        return new Line("memory", mb.ToString(), i.MemAuto.HasValue, auto);
    }

    private static Line Window(Input i) => i.WinMode switch
    {
        "default" => new Line("window", "default", true),
        "match-launcher" => new Line("window", "match-launcher", true),
        "custom" => new Line("window",
            i.WinW > 0 && i.WinH > 0 ? $"{i.WinW}×{i.WinH}" : "custom-invalid", true),
        _ => new Line("window", "global", false),
    };

    private static Line Jvm(Input i)
    {
        var custom = !string.IsNullOrWhiteSpace(i.CustomJvm);
        var global = !string.IsNullOrWhiteSpace(i.GlobalJvm);
        return (custom, global) switch
        {
            (true, _) => new Line("jvm", TruncateJvm(i.CustomJvm), true),
            (false, true) => new Line("jvm", TruncateJvm(i.GlobalJvm), false),
            _ => new Line("jvm", "", false),
        };
    }

    /// <summary>JVM 参数过长时截断（预览行单行显示，>60 字符省略号）。</summary>
    private static string TruncateJvm(string s)
    {
        s = s.Trim();
        return s.Length <= 60 ? s : s[..60] + "…";
    }

    private static Line Server(Input i) =>
        string.IsNullOrWhiteSpace(i.QuickServer)
            ? new Line("server", "", false)
            : new Line("server", i.QuickServer.Trim(), true);
}
