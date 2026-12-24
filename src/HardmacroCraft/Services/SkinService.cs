using System.Net.Http;
using System.IO;
using System.Text;
using System.Text.Json;

namespace HardmacroCraft.Services;

/// <summary>
/// 皮肤头像服务（PCL 式账号头像）：
/// - 微软正版：Mojang sessionserver 取 textures 属性（base64）→ SKIN url → 下载皮肤；
/// - 第三方验证站：按 authlib-injector 规范 GET {API Root}/profiles/{uuid} 同样解析；
/// - 离线账号无皮肤，返回 null（UI 回退为字母头像）。
/// 只负责定位并下载皮肤贴图；裁剪头像（8,8–16,16 的 8×8 头部区域）在 UI 层完成
/// （WPF CroppedBitmap），保证本服务可被 net10.0 无头测试直接调用。
/// </summary>
public static class SkinService
{
    /// <summary>账号的皮肤贴图 URL；无皮肤 / 无网络 / 解析失败返回 null。</summary>
    public static async Task<string?> GetSkinUrlAsync(StoredAccount acc, HttpClient http)
    {
        try
        {
            return acc.Type switch
            {
                "microsoft" => await GetMojangSkinUrlAsync(acc.Uuid, http),
                "authlib" => await GetAuthlibSkinUrlAsync(acc.ServerUrl, acc.Uuid, http),
                _ => null,
            };
        }
        catch
        {
            return null;
        }
    }

    private static async Task<string?> GetMojangSkinUrlAsync(string uuid, HttpClient http)
    {
        if (string.IsNullOrWhiteSpace(uuid)) return null;
        var url = $"https://sessionserver.mojang.com/session/minecraft/profile/{uuid.Replace("-", "")}";
        using var resp = await http.GetAsync(url);
        if (!resp.IsSuccessStatusCode) return null;
        var json = await resp.Content.ReadAsStringAsync();
        return ExtractSkinUrl(json);
    }

    private static async Task<string?> GetAuthlibSkinUrlAsync(string apiRoot, string uuid, HttpClient http)
    {
        if (string.IsNullOrWhiteSpace(apiRoot) || string.IsNullOrWhiteSpace(uuid)) return null;
        var root = apiRoot.TrimEnd('/');
        // 标准 Yggdrasil 路径（authlib-injector 规范 / LittleSkin 等验证站唯一实现）：
        // GET {API Root}/sessionserver/session/minecraft/profile/{uuid}（uuid 不带连字符）
        var standard = await TryGetSkinUrlAsync(
            $"{root}/sessionserver/session/minecraft/profile/{uuid.Replace("-", "")}", http);
        if (standard != null) return standard;
        // 旧版 / 非标准实现兜底：{API Root}/profiles/{uuid}
        return await TryGetSkinUrlAsync($"{root}/profiles/{uuid}", http);
    }

    private static async Task<string?> TryGetSkinUrlAsync(string url, HttpClient http)
    {
        try
        {
            using var resp = await http.GetAsync(url);
            if (!resp.IsSuccessStatusCode) return null;
            return ExtractSkinUrl(await resp.Content.ReadAsStringAsync());
        }
        catch
        {
            return null;
        }
    }

    /// <summary>从 profile json（Mojang / Yggdrasil 通用格式）提取 SKIN url。</summary>
    public static string? ExtractSkinUrl(string profileJson)
    {
        try
        {
            using var doc = JsonDocument.Parse(profileJson);
            if (!doc.RootElement.TryGetProperty("properties", out var props)) return null;
            foreach (var p in props.EnumerateArray())
            {
                if (p.TryGetProperty("name", out var n) && n.GetString() == "textures"
                    && p.TryGetProperty("value", out var v))
                {
                    var decoded = Encoding.UTF8.GetString(Convert.FromBase64String(v.GetString() ?? ""));
                    using var tex = JsonDocument.Parse(decoded);
                    if (tex.RootElement.TryGetProperty("textures", out var t)
                        && t.TryGetProperty("SKIN", out var skin)
                        && skin.TryGetProperty("url", out var u))
                        return u.GetString();
                }
            }
        }
        catch { /* base64 / json 损坏 */ }
        return null;
    }

    /// <summary>下载皮肤贴图，返回 PNG 字节；失败返回 null（UI 保持字母头像）。</summary>
    public static async Task<byte[]?> DownloadSkinAsync(string skinUrl, HttpClient http)
    {
        try
        {
            using var resp = await http.GetAsync(skinUrl);
            if (!resp.IsSuccessStatusCode) return null;
            var bytes = await resp.Content.ReadAsByteArrayAsync();
            // 简单 PNG 魔数校验，防止错误内容被 BitmapImage 消费
            if (bytes.Length > 8 && bytes[0] == 0x89 && bytes[1] == 0x50) return bytes;
            return null;
        }
        catch
        {
            return null;
        }
    }

    // ==================== v0.16.13 离线头像：mc-heads 按名头部 + 磁盘缓存 ====================
    // 痛点：离线账号此前走 switch 的 _ => null，UI 永远回落"用户名首字"（难看）。
    // mc-heads.net/avatar/{name} 按用户名查 Mojang：撞名正版玩家 → 显示其皮肤头部；
    // 查不到 → 返回 Steve 默认头像。两种情况都直接给出裁好的 8×8 头部 PNG（含盔甲层），
    // UI 层无需再裁剪 —— 与 PCL 的"离线也有头像"体验对齐。

    /// <summary>mc-heads 头像 URL（按用户名；尺寸 8–512 钳制，默认 64）。</summary>
    public static string BuildMcHeadsAvatarUrl(string name, int size = 64)
        => $"https://mc-heads.net/avatar/{Uri.EscapeDataString(name.Trim())}/{Math.Clamp(size, 8, 512)}";

    /// <summary>
    /// 离线账号的现成头部 PNG（已裁剪，可直接显示；7 天磁盘缓存）。
    /// 非离线账号 / 名字为空返回 null（microsoft / authlib 走各自的皮肤贴图链）。
    /// </summary>
    public static async Task<byte[]?> GetHeadPngAsync(StoredAccount acc, HttpClient http, int size = 64)
    {
        if (acc.Type != "offline" || string.IsNullOrWhiteSpace(acc.Name)) return null;
        var key = $"mc-heads-{acc.Name.Trim().ToLowerInvariant()}-{size}";
        return await CachedPngAsync(key, async () =>
        {
            // DownloadSkinAsync 自带 PNG 魔数校验（mc-heads 查不到名字时返回 Steve 头像，恒 200）
            return await DownloadSkinAsync(BuildMcHeadsAvatarUrl(acc.Name, size), http);
        }, TimeSpan.FromDays(7));
    }

    /// <summary>头像磁盘缓存目录（便携 config/cache/avatars/）。</summary>
    public static string AvatarCacheDir => Path.Combine(AppSettings.ConfigDir, "cache", "avatars");

    /// <summary>
    /// 带磁盘缓存的 PNG 获取：命中（TTL 内 + PNG 魔数有效）直接回缓存，否则拉取并落盘。
    /// 任何 IO 异常都不致命 —— 退化为直接拉取（缓存只做加速，不做正确性依赖）。
    /// </summary>
    public static async Task<byte[]?> CachedPngAsync(string key, Func<Task<byte[]?>> fetch, TimeSpan ttl)
    {
        var safe = string.Concat(key.Where(c => char.IsLetterOrDigit(c) || c is '-' or '_' or '.'));
        try
        {
            Directory.CreateDirectory(AvatarCacheDir);
            var file = Path.Combine(AvatarCacheDir, safe + ".png");
            if (File.Exists(file) && DateTime.UtcNow - File.GetLastWriteTimeUtc(file) < ttl)
            {
                var cached = await File.ReadAllBytesAsync(file);
                if (cached.Length > 8 && cached[0] == 0x89 && cached[1] == 0x50) return cached;
            }
            var fresh = await fetch();
            if (fresh != null)
            {
                try { await File.WriteAllBytesAsync(file, fresh); } catch { /* 缓存失败不影响主链 */ }
            }
            return fresh;
        }
        catch
        {
            try { return await fetch(); } catch { return null; }
        }
    }

    // ==================== v0.16.13 程序化默认脸（Steve / Alex 像素脸） ====================
    // 此前默认脸走 pack URI 加载 /Assets/steve.jpg（8×8 PNG 伪装 jpg）——真机上偶发
    // 异常导致整条头像链 catch 回落"用户名首字"。改为纯色数组程序化生成：零资源
    // 依赖、可无头测试、永不抛异常，颜色布局贴近原版 Steve / Alex 脸部贴图。

    /// <summary>按 UUID 奇偶规则返回 8×8 像素脸的 ARGB 色阵（64 项，行优先）。</summary>
    public static int[] ProceduralFaceColors(string? uuid)
        => PicksAlexDefault(uuid) ? AlexFaceColors : SteveFaceColors;

    // 便捷色号（ARGB）
    private const int C_HairBrown = unchecked((int)0xFF3F2D23); // Steve 深棕发
    private const int C_HairOrange = unchecked((int)0xFF9C5530); // Alex 橙棕发
    private const int C_SkinSteve = unchecked((int)0xFFC68863);
    private const int C_SkinAlex = unchecked((int)0xFFC8A27C);
    private const int C_EyeWhite = unchecked((int)0xFFFFFFFF);
    private const int C_Purple = unchecked((int)0xFF4A3B8C); // Steve 紫瞳
    private const int C_Green = unchecked((int)0xFF4E7A3E);  // Alex 绿瞳
    private const int C_Nose = unchecked((int)0xFFAD7A5C);
    private const int C_Mouth = unchecked((int)0xFF8E5F42);

    /// <summary>Steve 8×8 脸（行优先：发/发/额/额/眼/鼻/嘴/颏）。</summary>
    public static readonly int[] SteveFaceColors = BuildFace(C_HairBrown, C_SkinSteve, C_Purple);

    /// <summary>Alex 8×8 脸（同布局，橙发 / 绿瞳 / 浅肤）。</summary>
    public static readonly int[] AlexFaceColors = BuildFace(C_HairOrange, C_SkinAlex, C_Green);

    private static int[] BuildFace(int hair, int skin, int iris)
    {
        // 行 0-1 头发；行 2-3 额头；行 4 眼（白+瞳对称）；行 5 鼻影；行 6 嘴；行 7 下巴
        int[] px = new int[64];
        for (var x = 0; x < 8; x++)
        {
            px[0 * 8 + x] = hair;
            px[1 * 8 + x] = hair;
            px[2 * 8 + x] = skin;
            px[3 * 8 + x] = skin;
            // 眼睛行：x1,x6 眼白；x2,x5 瞳（对称，与原版一致）
            px[4 * 8 + x] = x switch { 1 or 6 => C_EyeWhite, 2 or 5 => iris, _ => skin };
            // 鼻影行：x3,x4 略深
            px[5 * 8 + x] = x is 3 or 4 ? C_Nose : skin;
            // 嘴行：x3,x4 深
            px[6 * 8 + x] = x is 3 or 4 ? C_Mouth : skin;
            px[7 * 8 + x] = skin;
        }
        return px;
    }

    // ==================== 默认头像（PCL 式 Steve / Alex 回退） ====================
    // 原版规则：账号 UUID 的 Java hashCode 为奇数 → Alex（纤细），偶数 → Steve（宽臂）。
    // 无皮肤账号（离线 / 未上传皮肤的正版）的头像即由此选择，与游戏内默认皮肤一致。

    /// <summary>UUID 是否应使用 Alex 默认皮肤（Java UUID.hashCode 奇偶，与原版客户端一致）。</summary>
    public static bool PicksAlexDefault(string? uuid)
    {
        try
        {
            var hex = (uuid ?? "").Replace("-", "");
            if (hex.Length != 32) return false;
            var most = Convert.ToInt64(hex[..16], 16);
            var least = Convert.ToInt64(hex[16..], 16);
            long hilo = most ^ least;
            var hash = (int)(hilo >> 32) ^ (int)hilo; // Java UUID.hashCode()
            return Math.Abs(hash % 2) == 1;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>默认头像资源路径（WPF pack URI 相对路径），PicksAlexDefault ? alex : steve。</summary>
    public static string DefaultFacePath(string? uuid)
        => PicksAlexDefault(uuid) ? "/Assets/alex.jpg" : "/Assets/steve.jpg";

    // ==================== 离线皮肤（PCL 式本机注入） ====================
    // 原理与 PCL 一致：离线玩家没有服务端身份，客户端渲染默认皮肤（Steve/Alex）。
    // 启动前把用户 PNG 写入游戏 jar 内的默认皮肤贴图条目，即可"本地伪装"。
    // 仅本机单机可见；正版玩家与皮肤站玩家不受影响（走各自的贴图 URL）。

    /// <summary>jar 内默认皮肤贴图条目：覆盖新旧两代布局，全部替换以保证
    /// 无论客户端按 UUID 选中宽臂（Steve）还是纤细（Alex）模型都能显示自定义皮肤。</summary>
    public static readonly string[] DefaultSkinEntries =
    {
        "textures/entity/player/wide/steve.png", // 1.19.3+ 宽臂默认
        "textures/entity/player/slim/alex.png",  // 1.19.3+ 纤细默认
        "textures/entity/steve.png",             // 1.19.3 之前宽臂默认
        "textures/entity/alex.png",              // 1.19.3 之前纤细默认
    };

    /// <summary>校验皮肤 PNG：PNG 魔数 + 尺寸为 64×64 或 64×32（旧版布局）。</summary>
    public static bool IsSkinPng(byte[]? png)
    {
        if (png == null || png.Length < 24) return false;
        if (png[0] != 0x89 || png[1] != 0x50 || png[2] != 0x4E || png[3] != 0x47) return false;
        // IHDR 宽高位于固定偏移：8(签名)+8(chunk头)+4 → 宽@16 高@20（大端）
        int w = (png[16] << 24) | (png[17] << 16) | (png[18] << 8) | png[19];
        int h = (png[20] << 24) | (png[21] << 16) | (png[22] << 8) | png[23];
        return (w == 64 && h == 64) || (w == 64 && h == 32);
    }

    /// <summary>
    /// 把自定义皮肤写入游戏 jar 的默认皮肤贴图条目。
    /// 只替换 jar 中实际存在的条目，其余条目原样保留；jar 不存在 / 非 zip 抛异常。
    /// 返回实际替换的条目名列表（用于日志与测试）。
    /// </summary>
    public static List<string> PatchJarDefaultSkin(string jarPath, byte[] skinPng)
    {
        using var fs = new FileStream(jarPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        using var zip = new System.IO.Compression.ZipArchive(fs, System.IO.Compression.ZipArchiveMode.Update);
        var patched = new List<string>();
        foreach (var entry in DefaultSkinEntries)
        {
            var existing = zip.GetEntry(entry);
            if (existing == null) continue;
            existing.Delete();
            var created = zip.CreateEntry(entry, System.IO.Compression.CompressionLevel.NoCompression);
            using var os = created.Open();
            os.Write(skinPng, 0, skinPng.Length);
            patched.Add(entry);
        }
        return patched;
    }

    /// <summary>
    /// 解析某版本实际使用的主 jar 路径（client jar）：
    /// versions/&lt;id&gt;/&lt;id&gt;.jar；Forge/OptiFine 等加载器版本通过 inheritsFrom 逐级回溯到根原版 jar。
    /// 本地解析，不联网；找不到返回 null。
    /// </summary>
    public static string? ResolveMainJarPath(string versionsDir, string versionId)
    {
        var cur = versionId;
        for (var i = 0; i < 10 && !string.IsNullOrEmpty(cur); i++)
        {
            var jar = Path.Combine(versionsDir, cur, cur + ".jar");
            if (File.Exists(jar)) return jar;
            // 沿 inheritsFrom 链向上找（与 CmlLib ClientFileExtractor 的 MainJarId 行为一致）
            var json = Path.Combine(versionsDir, cur, cur + ".json");
            if (!File.Exists(json)) return null;
            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(json));
                if (!doc.RootElement.TryGetProperty("inheritsFrom", out var p)) return null;
                cur = p.GetString();
            }
            catch { return null; }
        }
        return null;
    }
}
