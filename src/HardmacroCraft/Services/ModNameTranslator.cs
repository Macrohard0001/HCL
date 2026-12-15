using System.IO;
using System.Text.Json;

namespace HardmacroCraft.Services;

/// <summary>
/// v0.20.0：流行 mod 中文译名词典（内置精选数据，Assets/Data/mod-names-zh.json）。
/// 键 = Modrinth slug（小写）或英文标题（小写），值 = 中文译名；未收录不显示。
/// 纯静态可无头测试：Parse / Match 不依赖 WPF。
/// </summary>
public static class ModNameTranslator
{
    private static Dictionary<string, string>? _map;

    /// <summary>查询译名：slug 优先，标题兜底（均不区分大小写）。未收录返回 null。</summary>
    public static string? Lookup(string? slug, string? title)
    {
        var map = GetMap();
        if (map.Count == 0) return null;
        if (Match(map, slug, title) is { } name) return name;
        return null;
    }

    /// <summary>无头可测的匹配逻辑。</summary>
    public static string? Match(Dictionary<string, string> map, string? slug, string? title)
    {
        if (map.Count == 0) return null;
        if (!string.IsNullOrWhiteSpace(slug) && map.TryGetValue(slug.Trim().ToLowerInvariant(), out var a)) return a;
        if (!string.IsNullOrWhiteSpace(title) && map.TryGetValue(title.Trim().ToLowerInvariant(), out var b)) return b;
        return null;
    }

    /// <summary>解析词典 JSON（跳过 _comment 等元数据键；值非字符串的键忽略）。</summary>
    public static Dictionary<string, string> Parse(string json)
    {
        var map = new Dictionary<string, string>();
        using var doc = JsonDocument.Parse(json);
        foreach (var p in doc.RootElement.EnumerateObject())
        {
            if (p.Name.StartsWith("_")) continue; // _comment 等元数据
            if (p.Value.ValueKind == JsonValueKind.String)
                map[p.Name.ToLowerInvariant()] = p.Value.GetString() ?? "";
        }
        return map;
    }

    /// <summary>加载内置词典（pack 资源优先，落盘文件兜底；失败返回空词典不致命）。</summary>
    public static Dictionary<string, string> GetMap()
    {
        if (_map != null) return _map;
        try
        {
            var asm = typeof(ModNameTranslator).Assembly;
            using var stream = asm.GetManifestResourceStream("HardmacroCraft.Assets.Data.mod-names-zh.json");
            if (stream != null)
                using (var reader = new StreamReader(stream))
                    _map = Parse(reader.ReadToEnd());
            else
                _map = Parse(File.ReadAllText(Path.Combine(
                    AppContext.BaseDirectory, "Assets", "Data", "mod-names-zh.json")));
        }
        catch
        {
            _map = new Dictionary<string, string>();
        }
        return _map;
    }
}
