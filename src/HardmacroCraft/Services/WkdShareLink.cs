using System.Text;

namespace HardmacroCraft.Services;

/// <summary>
/// v0.16.23：wkd.gg World Explorer 分享链接互通（本地化世界探索器的链接格式）——
/// 解析 / 生成 <c>https://wkd.gg/minecraft/world-explorer/?s=1.&lt;base64url&gt;</c> 分享令牌，
/// 种子地图可直接粘贴 wkd.gg 链接导入种子 / 版本 / 维度 / Y 层，也可一键生成分享链接。
///
/// 官方格式（app.js bvCompactShareUrl / bvReadLinkParams，v1）：
///   byte   flags（bit0=Bedrock, bit1=labels, bit2=grid, bit3=borders, bit4=dimOthers,
///          bit5=selection, bit6=structure overlay, bit7=3D view）
///   LEB128 版本串长度 + ASCII 版本串（如 "26.3"、"1.21.4"）
///   zigzag LEB128：seed → dimension → Y → 视图 x×1000 → 视图 z×1000 → zoom×1e9
///   （bit5）选中块 x/z；高亮 biome 数 + id 列表；（bit6）结构叠加段。
/// 导出只写种子地图关心的字段（labels on，无高亮 / 无叠加），wkd.gg 打开后用其默认显示。
/// </summary>
public static class WkdShareLink
{
    public const string UrlPrefix = "https://wkd.gg/minecraft/world-explorer/?s=1.";

    /// <summary>wkd.gg 链接解析结果。</summary>
    public readonly record struct WkdLink(long Seed, string Version, int Dimension, int Y);

    /// <summary>
    /// 从任意文本中解析 wkd.gg 分享链接（支持完整 URL 或裸 "1.xxx" 令牌）。
    /// 解析失败返回 null（不抛异常，UI 直接提示无效）。
    /// </summary>
    public static WkdLink? TryParse(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        // 抓取 s=1.<payload>；完整 URL 与裸 "1.xxx" 令牌都接受
        var m = System.Text.RegularExpressions.Regex.Match(
            text, @"(?:[?&]s=|^)1\.([A-Za-z0-9_-]+)");
        if (!m.Success) return null;
        var payload = m.Groups[1].Value;
        // 与官方校验一致：字符集受限、长度合法、%4==1 的 base64url 非法
        if (payload.Length > 2048 || payload.Length % 4 == 1) return null;

        byte[] bytes;
        try
        {
            var b64 = payload.Replace('-', '+').Replace('_', '/');
            bytes = Convert.FromBase64String(b64.PadRight(b64.Length + (4 - b64.Length % 4) % 4, '='));
        }
        catch { return null; }
        if (bytes.Length < 3) return null;

        var offset = 0;
        ulong UlebLast = 0;
        try
        {
            byte Next() => offset < bytes.Length ? bytes[offset++] : throw new FormatException();
            ulong Uleb()
            {
                ulong value = 0;
                var shift = 0;
                while (true)
                {
                    var b = Next();
                    value |= (ulong)(b & 127) << shift;
                    if ((b & 128) == 0) return value;
                    shift += 7;
                    if (shift > 63) throw new FormatException();
                }
            }
            // zigzag 解码（读一个 LEB128 存入 UlebLast 再展开）
            long Z()
            {
                UlebLast = Uleb();
                // 不能用 (UlebLast + 1) / 2：seed = long.MinValue 时编码为 ulong.MaxValue，+1 溢出回 0
                return UlebLast % 2 != 0 ? -(long)(UlebLast / 2) - 1 : (long)(UlebLast / 2);
            }

            var flags = Next();
            var versionLength = (int)Uleb();
            if (versionLength is < 1 or > 32) return null;
            var versionBytes = new byte[versionLength];
            for (var i = 0; i < versionLength; i++) versionBytes[i] = Next();
            var version = Encoding.ASCII.GetString(versionBytes);
            if (version.Length == 0 || version == "latest" ||
                !version.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-')) return null;

            var seed = Z();
            var dim = Z();
            var y = Z();
            _ = flags; // 视图 x/z/zoom、高亮、叠加段与导入无关，忽略
            return new WkdLink(seed, version, (int)dim, (int)y);
        }
        catch { return null; }
    }

    /// <summary>
    /// 生成 wkd.gg 分享链接（Java 版，labels on；不带高亮 / 结构叠加 / 3D 段）。
    /// dimension：0 主世界 / −1 下界 / 1 末地（与 cubiomes 一致，wkd.gg 同语义）。
    /// </summary>
    public static string Build(long seed, string version, int dimension, int y, double centerX = 0, double centerZ = 0)
    {
        var bytes = new List<byte> { 0x02 }; // flags：labels on，java，无 selection/overlay/3D
        void Uleb(ulong v)
        {
            do
            {
                var b = (byte)(v & 127);
                v >>= 7;
                bytes.Add((byte)(b | (v != 0 ? 128 : 0)));
            } while (v != 0);
        }
        void Zigzag(long v) => Uleb(v < 0 ? unchecked((ulong)(-(v + 1)) * 2 + 1) : (ulong)v * 2);

        var ver = Encoding.ASCII.GetBytes(version);
        Uleb((ulong)ver.Length);
        bytes.AddRange(ver);
        Zigzag(seed);
        Zigzag(dimension);
        Zigzag(y);
        Zigzag((long)Math.Round(centerX * 1000));
        Zigzag((long)Math.Round(centerZ * 1000));
        Uleb(1_000_000_000); // zoom = 1（2D 全景）
        Uleb(0);             // 高亮 biome：无
        return UrlPrefix + Convert.ToBase64String(bytes.ToArray())
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }
}
