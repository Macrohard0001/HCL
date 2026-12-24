using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Text.Json;
using CmlLib.Core;

namespace HardmacroCraft.Services;

/// <summary>
/// 整合包安装器：解析并安装 Modrinth .mrpack 整合包。
/// 安装到独立的版本目录（版本隔离），共享 assets / libraries；
/// 随后按依赖自动安装 Fabric / Forge / NeoForge / Quilt 装载器。
/// </summary>
public class ModpackService
{
    private readonly HttpClient _http;

    public ModpackService(HttpClient http) => _http = http;

    // modrinth.index.json 结构
    public class MrpackIndex
    {
        public int FormatVersion { get; set; }
        public string Game { get; set; } = "";
        public string VersionId { get; set; } = "";
        public string Name { get; set; } = "";
        public string? Summary { get; set; }
        public Dictionary<string, string> Dependencies { get; set; } = new();
        public List<MrpackFile> Files { get; set; } = new();
    }

    public class MrpackFile
    {
        public string Path { get; set; } = "";
        public Dictionary<string, string>? Hashes { get; set; }
        public Dictionary<string, string>? Env { get; set; }
        public List<string> Downloads { get; set; } = new();
        public long FileSize { get; set; }
    }

    public record ModpackInfo(string Name, string GameVersion, string? Loader, string? LoaderVersion, int FileCount, long TotalBytes);

    /// <summary>读取 .mrpack 的元信息（不安装）。</summary>
    public static ModpackInfo ReadInfo(string mrpackPath)
    {
        using var zip = ZipFile.OpenRead(mrpackPath);
        var entry = zip.GetEntry("modrinth.index.json")
            ?? throw new InvalidDataException("不是有效的 Modrinth 整合包（缺少 modrinth.index.json）。");
        var index = ParseIndex(entry);
        var (loader, loaderVer) = GetLoader(index.Dependencies);
        return new ModpackInfo(
            string.IsNullOrEmpty(index.Name) ? Path.GetFileNameWithoutExtension(mrpackPath) : index.Name,
            index.Dependencies.GetValueOrDefault("minecraft", "?"),
            loader, loaderVer,
            index.Files.Count,
            index.Files.Sum(f => f.FileSize));
    }

    // modrinth.index.json 实际字段为 camelCase（formatVersion / versionId / fileSize），
    // 必须开启大小写不敏感匹配，否则真实整合包全部解析为空
    private static readonly JsonSerializerOptions MrpackJsonOpts = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    private static MrpackIndex ParseIndex(ZipArchiveEntry entry)
    {
        using var s = entry.Open();
        var index = JsonSerializer.Deserialize<MrpackIndex>(s, MrpackJsonOpts)
            ?? throw new InvalidDataException("modrinth.index.json 解析失败。");
        // JSON 显式写 null 时反序列化会覆盖默认值，这里统一补回空集合防 NRE
        index.Dependencies ??= new();
        index.Files ??= new();
        foreach (var f in index.Files)
        {
            f.Downloads ??= new();
            f.Hashes ??= new();
        }
        return index;
    }

    private static (string? loader, string? version) GetLoader(Dictionary<string, string> deps)
    {
        foreach (var key in new[] { "fabric-loader", "forge", "neoforge", "quilt-loader" })
            if (deps.TryGetValue(key, out var v))
                return (key, v);
        return (null, null);
    }

    public record ModpackInstallProgress(string CurrentFile, int DoneFiles, int TotalFiles, long DoneBytes, long TotalBytes);

    /// <summary>
    /// 完整安装流程：下载整合包内容 → 安装装载器 → 返回实际可启动的版本 ID。
    /// v1.7.0 起文件下载走 DownloadEngine（并发 + sha1 校验 + 重试 + 断点续传），
    /// 彻底修复之前直接流拷贝导致的半截文件 / 静默损坏。
    /// </summary>
    public async Task<string> InstallAsync(string mrpackPath, string versionName,
        LauncherService launcher, IProgress<ModpackInstallProgress> progress,
        Action<string> log, CancellationToken ct = default)
    {
        using var zip = ZipFile.OpenRead(mrpackPath);
        var entry = zip.GetEntry("modrinth.index.json")
            ?? throw new InvalidDataException("不是有效的 Modrinth 整合包。");
        var index = ParseIndex(entry);
        var mcVersion = index.Dependencies.GetValueOrDefault("minecraft")
            ?? throw new InvalidDataException("整合包未声明 Minecraft 版本。");

        // 1. 安装原版前置（jar / assets / libraries）
        log($"[整合包] 安装 Minecraft {mcVersion} 前置文件...");
        await launcher.InstallAsync(mcVersion, null, null, ct);

        // 2. 安装装载器（版本 JSON 落在共享 versions 目录）
        var versionsDir = Path.Combine(launcher.RootPath, "versions");
        var before = Directory.Exists(versionsDir)
            ? Directory.GetDirectories(versionsDir).ToHashSet() : new HashSet<string>();
        var (loader, loaderVer) = GetLoader(index.Dependencies);
        switch (loader)
        {
            case "fabric-loader":
                log($"[整合包] 安装 Fabric Loader {loaderVer}...");
                await new CmlLib.Core.ModLoaders.FabricMC.FabricInstaller(_http)
                    .Install(mcVersion, loaderVer!, new MinecraftPath(launcher.RootPath));
                break;
            case "quilt-loader":
                log($"[整合包] 安装 Quilt Loader {loaderVer}...");
                await new CmlLib.Core.ModLoaders.QuiltMC.QuiltInstaller(_http)
                    .Install(mcVersion, loaderVer!, new MinecraftPath(launcher.RootPath));
                break;
            case "forge":
                log($"[整合包] 安装 Forge {loaderVer}（需要 Java，耗时较长）...");
                await launcher.ForgeInstallAsync(mcVersion, loaderVer!, null, null, ct);
                break;
            case "neoforge":
                log($"[整合包] 安装 NeoForge {loaderVer}...");
                await launcher.NeoForgeInstallAsync(mcVersion, loaderVer!, null, null, ct);
                break;
            default:
                log("[整合包] 无装载器依赖，纯原版整合包。");
                break;
        }

        // 3. 确定最终版本目录：整合包文件必须落在实际启动的版本目录里。
        //    此前文件固定下载到 versions/<整合包名>，而启动的是装载器版本目录（fabric-loader-…），
        //    两者不一致 → 装完 mods / config / overrides 全部不生效；装载器目录已存在时
        //    还会返回不存在的版本名。这里把装载器版本重命名 / 并入整合包名目录。
        var launchVersion = versionName;
        if (loader == null)
        {
            // 纯原版整合包：直接使用原版版本目录（无装载器版本可改名）
            launchVersion = mcVersion;
        }
        else
        {
            var newDirs = Directory.Exists(versionsDir)
                ? Directory.GetDirectories(versionsDir).Where(d => !before.Contains(d)).ToList()
                : new List<string>();
            var newVersion = newDirs.FirstOrDefault(d =>
                    VersionInfo.JsonHasInheritsFrom(Path.Combine(d, Path.GetFileName(d) + ".json")))
                ?? newDirs.FirstOrDefault()
                ?? FindLoaderVersionDir(versionsDir, mcVersion, loader, loaderVer);
            if (newVersion != null)
            {
                var loaderId = Path.GetFileName(newVersion);
                if (!string.Equals(loaderId, versionName, StringComparison.OrdinalIgnoreCase))
                {
                    var targetDir = Path.Combine(versionsDir, versionName);
                    if (!Directory.Exists(targetDir))
                        launcher.RenameVersion(loaderId, versionName);
                    else
                        MergeVersionDir(newVersion, targetDir, loaderId, versionName);
                }
            }
            else
            {
                log($"[整合包] 警告：未找到装载器版本目录，整合包文件将安装到版本 [{versionName}]。");
            }
        }

        // 4. 下载整合包文件（跳过客户端不需要的文件）
        //    目标目录 = 该版本的隔离游戏目录（mods / resourcepacks / shaderpacks 互不污染）
        var gameDir = Path.GetFullPath(launcher.BuildGamePath(launchVersion).BasePath);
        Directory.CreateDirectory(gameDir);
        var files = index.Files
            .Where(f => f.Env == null || f.Env.GetValueOrDefault("client", "required") != "unsupported")
            .ToList();
        var totalBytes = files.Sum(f => f.FileSize);
        log($"[整合包] 下载 {files.Count} 个文件（{totalBytes / 1024 / 1024} MB）...");

        var items = new List<DownloadEngine.BatchItem>();
        var gameDirPrefix = gameDir.EndsWith(Path.DirectorySeparatorChar) ? gameDir : gameDir + Path.DirectorySeparatorChar;
        foreach (var f in files)
        {
            if (string.IsNullOrWhiteSpace(f.Path)) continue;
            var dest = Path.GetFullPath(Path.Combine(gameDir, f.Path.Replace('/', Path.DirectorySeparatorChar)));
            if (!dest.StartsWith(gameDirPrefix, StringComparison.OrdinalIgnoreCase))
                continue; // 防路径穿越
            items.Add(new DownloadEngine.BatchItem
            {
                Url = f.Downloads.FirstOrDefault()
                    ?? throw new InvalidOperationException($"{f.Path} 无可用下载链接。"),
                Dest = dest,
                DisplayName = f.Path,
                Sha1 = f.Hashes?.GetValueOrDefault("sha1"),
                Size = f.FileSize,
            });
        }

        // 4 线程并发；进度上报到页面（当前文件 / 完成数 / 总字节）
        var batchProgress = new Progress<DownloadEngine.BatchProgress>(p =>
            progress?.Report(new ModpackInstallProgress(p.CurrentFile, p.DoneFiles, p.TotalFiles, p.DoneBytes, p.TotalBytes)));
        await DownloadEngine.DownloadBatchAsync(_http, items, 4, batchProgress, s => log($"[整合包] {s}"), ct);

        // 4.5) 解压 overrides/ 与 client-overrides/（整合包自带的配置 / 脚本 / 默认存档等）
        var overrides = ExtractOverrides(zip, gameDir, gameDirPrefix);
        if (overrides > 0) log($"[整合包] 已解压覆盖文件 {overrides} 个（overrides / client-overrides）。");

        log($"[整合包] 完成！在启动页选择版本 [{launchVersion}] 即可游玩。");
        return launchVersion;
    }

    /// <summary>装载器版本目录已存在（安装器原地更新、未新建目录）时按命名规则 / inheritsFrom 找回它。</summary>
    private static string? FindLoaderVersionDir(string versionsDir, string mcVersion, string loader, string? loaderVer)
    {
        if (!Directory.Exists(versionsDir)) return null;
        var exact = loader switch
        {
            "fabric-loader" when !string.IsNullOrEmpty(loaderVer) => $"fabric-loader-{loaderVer}-{mcVersion}",
            "quilt-loader" when !string.IsNullOrEmpty(loaderVer) => $"quilt-loader-{loaderVer}-{mcVersion}",
            _ when !string.IsNullOrEmpty(loaderVer) => $"{mcVersion}-forge-{loaderVer}",
            _ => null,
        };
        if (exact != null)
        {
            var dir = Path.Combine(versionsDir, exact);
            if (File.Exists(Path.Combine(dir, exact + ".json"))) return dir;
        }
        var keyword = loader switch
        {
            "fabric-loader" => "fabric-loader",
            "quilt-loader" => "quilt-loader",
            _ => "forge",
        };
        return Directory.GetDirectories(versionsDir)
            .Where(d =>
            {
                var n = Path.GetFileName(d);
                if (!n.Contains(keyword, StringComparison.OrdinalIgnoreCase)) return false;
                var json = Path.Combine(d, n + ".json");
                if (!File.Exists(json)) return false;
                try
                {
                    using var doc = JsonDocument.Parse(File.ReadAllText(json));
                    return doc.RootElement.TryGetProperty("inheritsFrom", out var p) && p.GetString() == mcVersion;
                }
                catch { return false; }
            })
            .OrderByDescending(Directory.GetLastWriteTimeUtc)
            .FirstOrDefault();
    }

    /// <summary>把装载器版本目录并入已存在的同名整合包目录（保留 mods / 存档等，覆盖版本 json / jar 并修正 id）。</summary>
    private static void MergeVersionDir(string srcDir, string dstDir, string srcId, string dstId)
    {
        foreach (var dir in Directory.GetDirectories(srcDir, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(dir.Replace(srcDir, dstDir));
        foreach (var file in Directory.GetFiles(srcDir, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(srcDir, file);
            var targetRel = rel == srcId + ".json" ? dstId + ".json"
                : rel == srcId + ".jar" ? dstId + ".jar" : rel;
            var target = Path.Combine(dstDir, targetRel);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, overwrite: true);
        }
        // 新装载器版本没有独立 jar（如 Fabric 继承原版）时清掉旧版本残留的同名 jar，避免被误当主 jar
        if (!File.Exists(Path.Combine(srcDir, srcId + ".jar")))
        {
            try { File.Delete(Path.Combine(dstDir, dstId + ".jar")); } catch { /* 忽略 */ }
        }
        var jsonFile = Path.Combine(dstDir, dstId + ".json");
        if (File.Exists(jsonFile))
        {
            try
            {
                var node = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(jsonFile));
                if (node != null)
                {
                    node["id"] = dstId;
                    File.WriteAllText(jsonFile, node.ToJsonString(new JsonSerializerOptions
                    {
                        WriteIndented = true,
                        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
                    }));
                }
            }
            catch { /* json 结构异常时保留原样 */ }
        }
        try { Directory.Delete(srcDir, recursive: true); } catch { /* 清理失败不影响使用 */ }
    }

    /// <summary>
    /// 解压整合包内 overrides/ 与 client-overrides/ 到游戏目录（去掉前缀，zip-slip 防护）。
    /// 返回实际写出的文件数。
    /// </summary>
    private static int ExtractOverrides(ZipArchive zip, string gameDir, string gameDirPrefix)
    {
        var count = 0;
        foreach (var entry in zip.Entries)
        {
            var norm = entry.FullName.Replace('\\', '/');
            string? rel = null;
            if (norm.StartsWith("overrides/", StringComparison.OrdinalIgnoreCase))
                rel = norm["overrides/".Length..];
            else if (norm.StartsWith("client-overrides/", StringComparison.OrdinalIgnoreCase))
                rel = norm["client-overrides/".Length..];
            if (string.IsNullOrEmpty(rel) || rel.EndsWith('/')) continue;
            if (rel.Contains("..")) continue;
            var target = Path.GetFullPath(Path.Combine(gameDir, rel.Replace('/', Path.DirectorySeparatorChar)));
            if (!target.StartsWith(gameDirPrefix, StringComparison.OrdinalIgnoreCase)) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            using var es = entry.Open();
            using var fs = File.Create(target);
            es.CopyTo(fs);
            count++;
        }
        return count;
    }

}
