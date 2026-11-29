namespace HardmacroCraft.Services;

/// <summary>
/// v0.16.11 Metro 强调色计算（DubiIsland「自动跟随系统配色」手法，纯色值数学，进测试）：
/// 经典 Win10 蓝 #0078D7 是默认钉死值；开启「跟随系统」后改用 Windows 个性化颜色
/// （DWM 玻璃色），并按 Win10 官方强调色的明暗梯度推导 Wpf.Ui / MahApps 两套变体键。
/// 无头测试兼容：不用 System.Windows.Media.Color，用自带的 Rgb 结构表达。
/// </summary>
public static class MetroAccent
{
    /// <summary>经典 Win10 蓝（Metro 主题出厂值，跟随系统的兜底）。</summary>
    public static readonly Rgb ClassicBlue = new(0x00, 0x78, 0xD7);

    /// <summary>最终生效的 Metro 强调色：跟随系统取 DWM 玻璃色（空/全黑回落经典蓝），否则经典蓝。</summary>
    public static Rgb Effective(Rgb systemGlass, bool follow)
    {
        if (!follow) return ClassicBlue;
        // WindowGlassColor 在 Aero 关闭 / 未设置时可能是全 0 或全黑 —— 一律回落经典蓝，
        // 否则整窗按钮 / 选中态变黑（对比度灾难）
        if (systemGlass == default) return ClassicBlue;
        if (systemGlass is { R: 0, G: 0, B: 0 }) return ClassicBlue;
        return systemGlass;
    }

    /// <summary>
    /// 按 Win10 强调色梯度推导全套变体：感知均匀的 HSL 亮度阶梯（H / S 不变，L × 系数），
    /// 系数按经典蓝 #0078D7 校准（Primary 距钉死值 0、Highlight ±1、Secondary ±2、Tertiary ±3，
    /// 暗端色差肉眼不可辨）。Accent 带 CC 透明度（MahApps 官方默认行为），AccentBase 不透明。
    /// </summary>
    public static AccentSet BuildSet(Rgb accent) => new()
    {
        AccentBase = accent,
        Accent = accent with { A = 0xCC },
        Highlight = Shade(accent, 0.737),
        Accent2 = Shade(accent, 0.737),
        Accent3 = Shade(accent, 0.551),
        Accent4 = Shade(accent, 0.361),
        Primary = Shade(accent, 0.821),
        Secondary = Shade(accent, 0.551),
        Tertiary = Shade(accent, 0.361),
    };

    /// <summary>HSL 亮度阶梯：H / S 保持不变，L × factor（Win10 强调色变体 = 同色相的亮度阶梯）。</summary>
    public static Rgb Shade(Rgb c, double factor)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        var l = (max + min) / 2;
        var h = 0.0;
        var s = 0.0;
        if (max != min)
        {
            var d = max - min;
            s = l > 0.5 ? d / (2 - max - min) : d / (max + min);
            h = max == r ? (g - b) / d + (g < b ? 6 : 0)
                : max == g ? (b - r) / d + 2
                : (r - g) / d + 4;
            h /= 6;
        }
        l = Math.Clamp(l * factor, 0, 1);
        if (s == 0)
        {
            var v = ToByte(l * 255);
            return new Rgb(c.A, v, v, v);
        }
        var q = l < 0.5 ? l * (1 + s) : l + s - l * s;
        var p = 2 * l - q;
        return new Rgb(c.A, ToByte(HueToRgb(p, q, h + 1.0 / 3) * 255),
            ToByte(HueToRgb(p, q, h) * 255), ToByte(HueToRgb(p, q, h - 1.0 / 3) * 255));

        static double HueToRgb(double p, double q, double t)
        {
            if (t < 0) t += 1;
            if (t > 1) t -= 1;
            return t switch
            {
                < 1.0 / 6 => p + (q - p) * 6 * t,
                < 1.0 / 2 => q,
                < 2.0 / 3 => p + (q - p) * (2.0 / 3 - t) * 6,
                _ => p,
            };
        }
    }

    private static byte ToByte(double v) => (byte)Math.Clamp((int)Math.Round(v), 0, 255);

    /// <summary>向黑端按比例收缩 RGB（amount = 收缩比例，0 不变，1 全黑；钳 0-1）。简单压暗用；强调色梯度请用 Shade。</summary>
    public static Rgb Darken(Rgb c, double amount)
    {
        amount = Math.Clamp(amount, 0, 1);
        return c with
        {
            R = (byte)Math.Round(c.R * (1 - amount)),
            G = (byte)Math.Round(c.G * (1 - amount)),
            B = (byte)Math.Round(c.B * (1 - amount)),
        };
    }

    /// <summary>ARGB 色值（无头环境可用的最小色表达；A = 不透明度 0-255）。</summary>
    public readonly record struct Rgb(byte A, byte R, byte G, byte B)
    {
        public Rgb(byte r, byte g, byte b) : this(0xFF, r, g, b) { }
        public override string ToString() => $"{A:X2}{R:X2}{G:X2}{B:X2}";
    }

    /// <summary>一套强调色变体（Wpf.Ui 三档 + MahApps 五键）。</summary>
    public sealed record AccentSet
    {
        public Rgb AccentBase { get; init; }
        public Rgb Accent { get; init; }
        public Rgb Highlight { get; init; }
        public Rgb Accent2 { get; init; }
        public Rgb Accent3 { get; init; }
        public Rgb Accent4 { get; init; }
        public Rgb Primary { get; init; }
        public Rgb Secondary { get; init; }
        public Rgb Tertiary { get; init; }
    }
}
