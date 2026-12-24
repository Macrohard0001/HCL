using System.Net.Http;
using System.Net.Http.Json;
using System.IO;
using System.Reflection;
using CmlLib.Core;
using CmlLib.Core.Auth;
using CmlLib.Core.ProcessBuilder;
using CmlLib.Core.VersionMetadata;
using CmlLib.Core.VersionLoader;

namespace HardmacroCraft.Services;

/// <summary>
/// 启动核心：封装 CmlLib.Core，统一注入镜像 HttpClient、管理版本安装与启动。
/// </summary>
public class LauncherService : IDisposable
{
    public HttpClient Http { get; }
    private MinecraftLauncher? _launcher;
    private HttpClient? _directHttp;      // 直连官方（镜像失败时回退用）
    private MinecraftLauncher? _directLauncher;

    /// <summary>
    /// 全局安装闸门：CmlLib 的 GameInstallerBase 同一实例同时只允许一个安装任务，
    /// 并发时直接抛 "Already installing"（用户日志中的启动失败根因）。
    /// 此前装载器安装 / 启动补全 / 整合包安装都可能并发，任一任务未结束时再次启动即报错。
    /// 现在所有安装操作统一排队；超过 15 分钟仍未轮到则报友好错误而不是永远卡住。
    /// </summary>
    private static readonly SemaphoreSlim InstallGate = new(1, 1);

    /// <summary>v0.1.1：应用当前版本号（上报 / 校验缓存戳共用，改版本只改这一处）。
    /// 从程序集版本读取（与 csproj &lt;Version&gt; 同源），避免常量忘记随版本号更新
    /// 导致「检查更新」把当前版本误判为旧版、诊断报告版本号过期。</summary>
    public static string LauncherVersion { get; } = ResolveLauncherVersion();

    private static string ResolveLauncherVersion()
    {
        var asm = typeof(LauncherService).Assembly;
        var info = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        var clean = VersionInfo.CleanDisplayVersion(info);
        if (!string.IsNullOrWhiteSpace(clean)) return clean;
        var v = asm.GetName().Version;
        return v != null ? $"{v.Major}.{v.Minor}.{v.Build}" : "0.0.0";
    }

    private static async Task<T> RunInInstallGateAsync<T>(Func<Task<T>> work)
        => await RunInInstallGateAsync(CancellationToken.None, work);

    /// <summary>v0.1.1：支持取消 —— 等闸门期间用户点「取消」立即退出（以前会干等 15 分钟超时）。
    /// v0.1.12 卡住修复：等待期间每 10 秒输出一条等待日志（此前静默等满 15 分钟，
    /// 用户只看到进度不动以为是死机）；waitLog 为 null 时保持旧行为。</summary>
    private static async Task<T> RunInInstallGateAsync<T>(CancellationToken ct, Func<Task<T>> work, Action<string>? waitLog = null)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (true)
        {
            if (await InstallGate.WaitAsync(TimeSpan.FromSeconds(10), ct)) break;
            if (sw.Elapsed > TimeSpan.FromMinutes(15))
                throw new InvalidOperationException(
                    "另一个安装任务超过 15 分钟仍未结束，本次操作已取消。可到任务中心查看进行中的任务，或重启启动器后重试。");
            waitLog?.Invoke($"[启动] 正在等待另一个安装任务完成（已等待 {sw.Elapsed.TotalSeconds:0} 秒；可在任务中心查看或取消）...");
        }
        try { return await work(); }
        finally { InstallGate.Release(); }
    }

    private static Task RunInInstallGateAsync(Func<Task> work)
        => RunInInstallGateAsync<object?>(async () => { await work(); return null; });

    /// <summary>v0.1.1：Action 版 + 取消令牌（等待闸门期间可取消）。</summary>
    private static Task RunInInstallGateAsync(CancellationToken ct, Func<Task> work)
        => RunInInstallGateAsync<object?>(ct, async () => { await work(); return null; });

    /// <summary>v0.1.14：镜像处理器引用（下载源方案随设置实时切换）。</summary>
    public MirrorHttpHandler? Mirror { get; private set; }

    public LauncherService()
    {
        var mirror = new MirrorHttpHandler();
        Mirror = mirror;
        mirror.Mode = AppSettings.Instance.EffectiveDownloadSource; // auto / mirror / official
        Http = new HttpClient(mirror);
        Http.DefaultRequestHeaders.UserAgent.ParseAdd($"HardmacroCraftLauncher/{LauncherVersion}");
        // 设置保存后实时应用新下载源（PCL 同款：切换下载源立即生效，无需重启）
        AppSettings.Saved += ApplyDownloadSource;
    }

    private void ApplyDownloadSource()
    {
        if (Mirror != null)
            Mirror.Mode = AppSettings.Instance.EffectiveDownloadSource;
    }

    /// <summary>
    /// v0.16.0：执行自定义前/后命令（Prism 同款语义：启动前命令等待完成后游戏才启动，
    /// 退出后命令在退出事件里跑）。经 cmd.exe 执行以支持管道/环境变量；%EXIT% 为游戏退出码。
    /// 失败只记日志，不阻断启动/退出流程。
    /// </summary>
    private static void RunShellCommand(string? command, string tag, Action<string>? onLog)
    {
        if (string.IsNullOrWhiteSpace(command)) return;
        try
        {
            var psi = new System.Diagnostics.ProcessStartInfo("cmd.exe", "/c " + command)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            using var p = System.Diagnostics.Process.Start(psi);
            if (p is null) { onLog?.Invoke($"[{tag}] 命令未能启动: {command}"); return; }
            // 先异步读走 stdout / stderr：子进程输出超过管道缓冲区（约 4KB）时，
            // 若先 WaitForExit 再读会互相阻塞，导致命令被误判为「60 秒超时」
            var outTask = p.StandardOutput.ReadToEndAsync();
            var errTask = p.StandardError.ReadToEndAsync();
            var exited = p.WaitForExit(60_000);
            if (!exited)
            {
                try { p.Kill(entireProcessTree: true); } catch { /* 进程可能已退出 */ }
            }
            Task.WaitAll(new Task[] { outTask, errTask }, 5000);
            var output = outTask.IsCompletedSuccessfully ? outTask.Result.Trim() : "";
            var errOut = errTask.IsCompletedSuccessfully ? errTask.Result.Trim() : "";
            onLog?.Invoke($"[{tag}] 命令{(exited ? "" : "（60 秒超时）")}执行{(exited ? $"完成，退出码 {p.ExitCode}" : "")}: {command}");
            if (output.Length > 0) onLog?.Invoke($"[{tag}] 输出: {output[..Math.Min(output.Length, 400)]}");
            if (errOut.Length > 0) onLog?.Invoke($"[{tag}] 错误输出: {errOut[..Math.Min(errOut.Length, 400)]}");
        }
        catch (Exception ex)
        {
            onLog?.Invoke($"[{tag}] 命令执行失败: {ex.Message}");
        }
    }

    public string RootPath => AppSettings.Instance.GameRoot;

    /// <summary>
    /// 创建 MinecraftLauncher。参数对象私有构造，须用静态工厂 CreateDefault() 初始化
    /// VersionLoader / GameInstaller 等默认组件，再注入镜像 HttpClient 与游戏根目录。
    /// </summary>
    private MinecraftLauncher BuildLauncher(HttpClient? http = null)
    {
        var pType = typeof(MinecraftLauncherParameters);
        var parameters = (MinecraftLauncherParameters)pType
            .GetMethod("CreateDefault", BindingFlags.Public | BindingFlags.Static, Type.EmptyTypes)!
            .Invoke(null, Array.Empty<object>())!;
        // 注意：CreateDefault() 内部会 new MinecraftPath()，其 Windows 默认路径是
        // "appdata 环境变量 + \.minecraft"，变量异常时退化为相对路径（落到盘符根目录）。
        // 必须立即覆盖为我们控制的便携目录，绝不能使用默认值：
        parameters.HttpClient = http ?? Http;
        var ownPath = new MinecraftPath(RootPath);
        parameters.MinecraftPath = ownPath;
        // %APPDATA%\.minecraft 污染根因（fix3）：CreateDefault() 创建的 VersionLoader
        // 绑定在一个一次性的 new MinecraftPath()（= %APPDATA%\.minecraft）上，
        // 每次拉版本清单都会把 version_manifest_v2.json 缓存写进那里并建出目录。
        // 这里显式用我们自己的游戏根目录重建 VersionLoader，清单缓存落回便携目录；
        // UseLocalManifestWhenError：镜像短暂不可达时用上次缓存的清单兜底而不是直接报错。
        parameters.VersionLoader = new MojangJsonVersionLoaderV2(ownPath, http ?? Http)
        {
            UseLocalManifestWhenError = true,
        };
        // v0.15.1：并行下载安装（速度优化）。默认的 BasicGameInstaller 逐文件串行下载，
        // 全量安装（主 jar / 数百个 libraries / 数千个 assets）很慢；ParallelGameInstaller
        // 多连接并行校验 + 下载，并行度按下载线程数设置推导。
        // v0.15.2：并行度上调（64 线程 → 16 并行，8–32 钳制），配合镜像连接池放宽
        //（SocketsHttpHandler MaxConnectionsPerServer=128），对齐 PCL 的多连接下载吞吐。
        var parallel = Math.Clamp(AppSettings.Instance.DownloadThreads / 4, 8, 32);
        parameters.GameInstaller = new DedupGameInstaller(new CmlLib.Core.Installers.ParallelGameInstaller(
            parallel, parallel, 64, http ?? Http));
        // v0.15.2：分目录版本发现（对齐 PCL 版本管理）—— CmlLib 的本地扫描只有
        // versions/{id}/{id}.json 一层；PCL 支持 versions/{目录}/{id}/{id}.json 分目录管理。
        // 自定义 NestedVersionLoader 扫第二层，与 V2（远端清单 + 一层本地）合并。
        var v2Loader = (MojangJsonVersionLoaderV2)parameters.VersionLoader;
        parameters.VersionLoader = new CmlLib.Core.VersionLoader.VersionLoaderCollection
        {
            new NestedVersionLoader(ownPath),
            v2Loader,
        };
        return new MinecraftLauncher(parameters);
    }

    /// <summary>
    /// 安装文件去重包装：旧版资源索引（pre-1.6 / legacy）里同一 hash 会被多个资源名引用，
    /// CmlLib 会生成多条目标路径相同的 GameFile 并并发下载 —— Windows 上同一文件被两个
    /// 下载任务同时打开会报「being used by another process」导致安装失败。按目标路径去重后
    /// 再交给并行安装器（保留首条，其 UpdateTask 一并保留）。
    /// </summary>
    private sealed class DedupGameInstaller : CmlLib.Core.Installers.IGameInstaller
    {
        private readonly CmlLib.Core.Installers.IGameInstaller _inner;
        public DedupGameInstaller(CmlLib.Core.Installers.IGameInstaller inner) => _inner = inner;

        public ValueTask Install(IEnumerable<CmlLib.Core.Files.GameFile> files,
            IProgress<CmlLib.Core.Installers.InstallerProgressChangedEventArgs>? fileProgress,
            IProgress<CmlLib.Core.ByteProgress>? byteProgress, CancellationToken cancellationToken)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var unique = files.Where(f => string.IsNullOrEmpty(f.Path) || seen.Add(f.Path)).ToList();
            return _inner.Install(unique, fileProgress, byteProgress, cancellationToken);
        }
    }

    /// <summary>
    /// v0.15.2：分目录版本加载器（对齐 PCL 版本管理的分目录支持）—— 扫描
    /// versions/{目录}/{id}/{id}.json 第二层嵌套（目录名与版本 id 相同的一层结构
    /// 已由 CmlLib 本地扫描覆盖，跳过避免重复）。发现的版本以 LocalVersionMetadata
    /// 暴露，启动 / 安装 / 删除与根目录版本完全一致。
    /// </summary>
    public class NestedVersionLoader : CmlLib.Core.VersionLoader.IVersionLoader
    {
        private readonly MinecraftPath _path;
        public NestedVersionLoader(MinecraftPath path) => _path = path;

        public ValueTask<CmlLib.Core.VersionMetadata.VersionMetadataCollection> GetVersionMetadatasAsync(
            CancellationToken cancellationToken = default)
        {
            var versions = GetNestedVersionEntries(_path.Versions)
                .Select(e => ToMetadata(e.Id, e.JsonPath));
            var collection = new CmlLib.Core.VersionMetadata.VersionMetadataCollection(versions, null, null);
            return new ValueTask<CmlLib.Core.VersionMetadata.VersionMetadataCollection>(collection);
        }

        internal static CmlLib.Core.VersionMetadata.IVersionMetadata ToMetadata(string id, string jsonPath)
            => new CmlLib.Core.VersionMetadata.LocalVersionMetadata(
                new CmlLib.Core.VersionMetadata.JsonVersionMetadataModel { Id = id, Type = "local" },
                jsonPath);

        /// <summary>纯文件系统扫描（进测试）：枚举 versions 下第二层嵌套的版本 JSON。</summary>
        internal static List<(string Id, string JsonPath, string FolderName, string FolderPath)> GetNestedVersionEntries(
            string? versionsDir)
        {
            var result = new List<(string Id, string JsonPath, string FolderName, string FolderPath)>();
            if (string.IsNullOrEmpty(versionsDir) || !Directory.Exists(versionsDir)) return result;
            foreach (var folder in Directory.GetDirectories(versionsDir))
            {
                var folderName = Path.GetFileName(folder);
                if (string.IsNullOrEmpty(folderName)) continue;
                foreach (var dir in Directory.GetDirectories(folder))
                {
                    var id = Path.GetFileName(dir);
                    if (string.IsNullOrEmpty(id) || id == folderName) continue; // 一层结构留给 CmlLib
                    var json = Path.Combine(dir, id + ".json");
                    if (!File.Exists(json)) continue;
                    result.Add((id, json, folderName, folder));
                }
            }
            return result;
        }
    }

    public MinecraftLauncher Launcher => _launcher ??= BuildLauncher();

    /// <summary>所有可用版本（远程清单 + 本地已装版本）。镜像失败自动回退直连官方。</summary>
    public async Task<IEnumerable<IVersionMetadata>> GetAllVersionsAsync()
    {
        try
        {
            return await Launcher.GetAllVersionsAsync();
        }
        catch (Exception mirrorEx)
        {
            try
            {
                // BMCLAPI 不可达时直连 Mojang 官方清单（v0.16.0：同样走代理出口）
                _directHttp ??= new HttpClient(ProxyHelper.CreateDownloadHandler())
                {
                    Timeout = TimeSpan.FromSeconds(30),
                };
                _directHttp.DefaultRequestHeaders.UserAgent.ParseAdd($"HardmacroCraftLauncher/{LauncherVersion}");
                _directLauncher ??= BuildLauncher(_directHttp);
                return await _directLauncher.GetAllVersionsAsync();
            }
            catch (Exception directEx)
            {
                throw new Exception(
                    $"镜像与官方源均不可达。\n- BMCLAPI 镜像: {mirrorEx.Message}\n- 官方直连: {directEx.Message}");
            }
        }
    }

    public IVersionMetadata? FindLocal(IEnumerable<IVersionMetadata> versions, string name)
        => versions.FirstOrDefault(v => v.Name == name);

    /// <summary>安装原版 / 或安装已经存在于 versions 目录的任意版本（含装载器版本）。</summary>
    public Task InstallAsync(string versionName,
        IProgress<CmlLib.Core.Installers.InstallerProgressChangedEventArgs>? fileProgress,
        IProgress<CmlLib.Core.ByteProgress>? byteProgress, CancellationToken ct = default)
        => RunInInstallGateAsync(() => InstallCoreAsync(versionName, fileProgress, byteProgress, ct));

    /// <summary>不带闸门的安装实现（供已持闸门的调用方复用，避免 SemaphoreSlim 嵌套死锁）。
    /// v0.1.11：网络类异常自动重试 2 次 —— 修复「安装失败： Received an unexpected EOF
    /// or 0 bytes from the transport stream」等一次网络抖动即整体失败的问题
    /// （CmlLib 内置安装器可重入：重试只补缺缺失文件，不会重复下载已完整文件）。
    /// v0.15.1：内置下载停滞看门狗 —— 45 秒无任何进度（字节 / 文件事件）即断开当前
    /// 连接按瞬时网络错误重试，修复镜像 / 官方源偶发挂流导致的「下载游戏卡住」。
    /// 注意：看门狗在**每次重试尝试内部**独立建立 —— 共享的 linked CTS 一旦被看门狗
    /// 取消，后续重试会拿着已取消的令牌秒失败（首版实现踩过的坑，b1.2_01 联网测试抓到）。</summary>
    private Task InstallCoreAsync(string versionName,
        IProgress<CmlLib.Core.Installers.InstallerProgressChangedEventArgs>? fileProgress,
        IProgress<CmlLib.Core.ByteProgress>? byteProgress, CancellationToken ct = default)
    {
        // 停滞时间戳：任一进度事件刷新；跨重试尝试共享，每个尝试开始时重置
        var lastTick = Environment.TickCount64;
        var watchedFile = fileProgress == null ? null
            : new ProgressWatch<CmlLib.Core.Installers.InstallerProgressChangedEventArgs>(
                fileProgress, () => Interlocked.Exchange(ref lastTick, Environment.TickCount64));
        var watchedByte = byteProgress == null ? null
            : new ProgressWatch<CmlLib.Core.ByteProgress>(
                byteProgress, () => Interlocked.Exchange(ref lastTick, Environment.TickCount64));
        long GetTick() => Interlocked.Read(ref lastTick);
        return WithNetRetryAsync(2, attempt =>
            InstallSingleAttemptAsync(versionName, watchedFile, watchedByte, ct,
                () => Interlocked.Exchange(ref lastTick, Environment.TickCount64), GetTick,
                // v0.15.2：看门狗超时按尝试次数放宽（45s → 90s → 135s）—— 阶段末尾的
                // 校验 / 解包没有字节事件，固定 45s 可能误断并形成重试循环
                45_000 * attempt));
    }

    /// <summary>v0.15.2：单次安装尝试（独立 linked CTS + 独立看门狗，停滞即断开重试）。</summary>
    private async Task InstallSingleAttemptAsync(string versionName,
        IProgress<CmlLib.Core.Installers.InstallerProgressChangedEventArgs>? fileProgress,
        IProgress<CmlLib.Core.ByteProgress>? byteProgress,
        CancellationToken ct, Action resetTick, Func<long> getTick, int stallTimeoutMs = 45_000)
    {
        resetTick(); // 重试尝试开始：重置停滞计时
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var watchdog = Task.Run(async () =>
        {
            try
            {
                while (true)
                {
                    await Task.Delay(10_000, linked.Token);
                    if (IsStalled(getTick(), Environment.TickCount64, stallTimeoutMs))
                    {
                        linked.Cancel();
                        return;
                    }
                }
            }
            catch (OperationCanceledException) { /* 正常收尾 */ }
        }, CancellationToken.None);

        try
        {
            await Launcher.InstallAsync(versionName, fileProgress, byteProgress, linked.Token).AsTask();
        }
        catch (OperationCanceledException) when (linked.IsCancellationRequested && !ct.IsCancellationRequested)
        {
            // 看门狗断开（非用户取消）→ 转成超时异常，走既有瞬时错误重试 / 失败提示路径
            throw new TimeoutException($"下载停滞超过 {stallTimeoutMs / 1000} 秒，看门狗已断开当前连接");
        }
        finally
        {
            try { linked.Cancel(); } catch { }
            try { await watchdog; } catch { }
        }
    }

    /// <summary>v0.15.1：停滞判定（纯逻辑，进测试）—— 距上次进度超过 45 秒即视为挂流。</summary>
    internal static bool IsStalled(long lastProgressTick, long nowTick, long timeoutMs = 45_000)
        => nowTick - lastProgressTick > timeoutMs;

    /// <summary>v0.15.1：进度包装 —— 转发原始 IProgress 并喂狗（刷新停滞时间戳）。</summary>
    private sealed class ProgressWatch<T> : IProgress<T>
    {
        private readonly IProgress<T> _inner;
        private readonly Action _touch;
        public ProgressWatch(IProgress<T> inner, Action touch) { _inner = inner; _touch = touch; }
        public void Report(T value)
        {
            _touch();
            _inner?.Report(value);
        }
    }

    /// <summary>
    /// v0.1.11：网络类异常重试包装（指数退避）。仅对「瞬时网络错误」重试 ——
    /// EOF / 传输流中断 / 超时 / 连接重置等；校验失败、404 等确定性错误不重试。
    /// </summary>
    internal static async Task<T> WithNetRetryAsync<T>(int retries, Func<int, Task<T>> work, Action<string>? log = null)
    {
        Exception? last = null;
        for (var attempt = 1; attempt <= retries + 1; attempt++)
        {
            try
            {
                return await work(attempt);
            }
            catch (OperationCanceledException)
            {
                throw; // 用户取消不重试
            }
            catch (Exception ex) when (attempt <= retries && IsTransientNetError(ex))
            {
                last = ex;
                log?.Invoke($"[重试] 网络异常（第 {attempt}/{retries + 1} 次尝试）：{ex.Message}，稍后自动重试...");
                await Task.Delay(TimeSpan.FromMilliseconds(1200 * attempt));
            }
        }
        throw last!;
    }

    /// <summary>v0.1.11：无返回值任务的重试包装（CmlLib InstallAsync 返回 ValueTask，包装成 Task）。</summary>
    internal static Task WithNetRetryAsync(int retries, Func<int, Task> work, Action<string>? log = null)
        => WithNetRetryAsync<object?>(retries, async i => { await work(i); return null; }, log);

    /// <summary>判断是否为可重试的瞬时网络错误（EOF / 传输流中断 / 超时 / 连接类）。</summary>
    public static bool IsTransientNetError(Exception ex)
    {
        if (ex is IOException or System.Net.Http.HttpRequestException or TimeoutException) return true;
        var msg = ex.Message;
        return msg.Contains("EOF", StringComparison.OrdinalIgnoreCase)
            || msg.Contains("transport stream", StringComparison.OrdinalIgnoreCase)
            || msg.Contains("timed out", StringComparison.OrdinalIgnoreCase)
            || msg.Contains("timeout", StringComparison.OrdinalIgnoreCase)
            || msg.Contains("connection", StringComparison.OrdinalIgnoreCase)
            || msg.Contains("连接", StringComparison.Ordinal)
            || msg.Contains("超时", StringComparison.Ordinal);
    }

    /// <summary>Forge 版本列表：BMCLAPI JSON 优先（国内直连 files.minecraftforge.net 常超时，
    /// "模组加载器获取失败"根因），失败回退 CmlLib 官方 HTML 抓取。</summary>
    public async Task<string[]> ForgeVersionsAsync(string mcVersion)
    {
        try
        {
            var json = await Http.GetStringAsync($"{ForgeMirror.BaseUrl}/forge/minecraft/{Uri.EscapeDataString(mcVersion)}");
            return ForgeMirror.ParseBmclapiVersionList(json);
        }
        catch { /* 镜像不可达 → 回退官方源 */ }
        var vers = await new CmlLib.Core.Installer.Forge.ForgeInstaller(Launcher, Http)
            .GetForgeVersions(mcVersion);
        return vers.Select(v => v.ForgeVersionName).Reverse().ToArray();
    }

    /// <summary>
    /// Forge 安装：直接构造 ForgeVersion 走 BMCLAPI maven 直链安装器（不再二次抓官方 HTML），
    /// 失败（如老版本分支命名差异）时回退 CmlLib 官方流程。支持进度与取消。
    /// </summary>
    public Task ForgeInstallAsync(string mcVersion, string forgeVersion,
        IProgress<CmlLib.Core.Installers.InstallerProgressChangedEventArgs>? fileProgress = null,
        IProgress<CmlLib.Core.ByteProgress>? byteProgress = null, CancellationToken ct = default)
        => RunInInstallGateAsync(async () =>
        {
            var options = new CmlLib.Core.Installer.Forge.ForgeInstallOptions
            {
                CancellationToken = ct,
                FileProgress = fileProgress,
                ByteProgress = byteProgress,
            };
            var fv = ForgeMirror.BuildForgeVersion(mcVersion, forgeVersion);
            var installer = new CmlLib.Core.Installer.Forge.ForgeInstaller(Launcher, Http);
            try
            {
                await WithNetRetryAsync(2, _ => installer.Install(fv, options));
            }
            catch (Exception) when (ct.IsCancellationRequested)
            {
                throw new OperationCanceledException(ct);
            }
            catch
            {
                // BMCLAPI 直链 404（老版本分支路径差异）等 → 官方流程兜底（内部自抓 HTML 列表）
                await WithNetRetryAsync(1, _ => installer.Install(mcVersion, forgeVersion));
            }
        });

    /// <summary>
    /// NeoForge 安装（v0.1.5 自研管线）：不再依赖 CmlLib NeoForgeInstaller（其版本目录
    /// 不含 1.20.1 专属 artifact net/neoforged/forge，且旧版 mapper 遇到 26.x 新版本线
    /// 会抛 FormatException 导致全部版本拉取失败）。
    /// 统一构造 ForgeVersion + 安装器直链，走 ForgeInstaller 的 V12 安装引擎：
    /// - 1.20.1：artifact net/neoforged/forge，文件名 forge-1.20.1-{v}-installer.jar
    /// - 1.20.2+：artifact net/neoforged/neoforge，文件名 neoforge-{v}-installer.jar
    /// 安装出的版本目录名为 &lt;mc&gt;-forge-&lt;v&gt;（V12 引擎命名规则），可在安装时自定义重命名。
    /// </summary>
    public Task NeoForgeInstallAsync(string mcVersion, string neoVersion,
        IProgress<CmlLib.Core.Installers.InstallerProgressChangedEventArgs>? fileProgress = null,
        IProgress<CmlLib.Core.ByteProgress>? byteProgress = null, CancellationToken ct = default)
        => RunInInstallGateAsync(async () =>
        {
            var full = NeoForgeCatalog.InstallerArtifact(mcVersion, neoVersion, out var installerUrl);
            var fv = new CmlLib.Core.Installer.Forge.Versions.ForgeVersion(mcVersion, neoVersion)
            {
                Files = new[]
                {
                    new ForgeVersionFile
                    {
                        Type = "installer",
                        DirectUrl = installerUrl,
                    },
                },
            };
            _ = full; // artifact 命名仅用于日志排查
            var installer = new CmlLib.Core.Installer.Forge.ForgeInstaller(Launcher, Http);
            var options = new CmlLib.Core.Installer.Forge.ForgeInstallOptions
            {
                CancellationToken = ct,
                FileProgress = fileProgress,
                ByteProgress = byteProgress,
            };
            try
            {
                await WithNetRetryAsync(2, _ => installer.Install(fv, options));
            }
            catch (Exception) when (ct.IsCancellationRequested)
            {
                throw new OperationCanceledException(ct);
            }
        });

    public async Task<string[]> NeoForgeVersionsAsync(string mcVersion)
    {
        // v0.1.5：自研目录源（官方 maven 双 artifact + 自研映射过滤），失败回退 CmlLib（仅覆盖 1.20.2+）
        try
        {
            var list = await NeoForgeCatalog.GetVersionsAsync(Http, mcVersion);
            if (list.Length > 0) return list;
        }
        catch { /* 官方源不可达 → 回退 */ }
        var vers = await new CmlLib.Core.Installer.NeoForge.NeoForgeInstaller(Launcher, Http)
            .GetNeoForgeVersions(mcVersion);
        return vers.Select(v => v.NeoForgeVersionName).ToArray();
    }

    /// <summary>
    /// NeoForge 官方 maven 版本目录（v0.1.5 自研，静态纯函数便于无头测试）：
    /// - 目录 1：https://maven.neoforged.net/api/maven/versions/releases/net/neoforged/neoforge（1.20.2+）
    /// - 目录 2：…/net/neoforged/forge（1.20.1 专属，版本名形如 1.20.1-47.1.106）
    /// 版本名 → MC 版本映射规则（与 NeoForge 官方一致）：
    /// - 20.x.y / 21.x.y → MC 1.x.y（如 21.1.265 → 1.21.1）
    /// - 26.x.y.z（2026 起新版本线）→ MC x.y.z（如 26.3.0.101 → 26.3）
    /// - 0.&lt;快照名&gt;.&lt;build&gt;（愚人节快照特例，全部 -beta）→ MC 快照名
    /// 过滤：beta 后缀仅在无正式版时保留；结果按语义降序（最新在前）。
    /// </summary>
    public static class NeoForgeCatalog
    {
        private const string MavenBase = "https://maven.neoforged.net/api/maven/versions/releases";
        private static readonly object _cacheLock = new();
        private static (string Neo, string Forge, DateTimeOffset At)? _cache;

        private static async Task<string> FetchCatalogAsync(HttpClient http, string artifact)
        {
            return await http.GetStringAsync($"{MavenBase}/net/neoforged/{artifact}");
        }

        /// <summary>拉取（带 10 分钟缓存）并返回按 MC 版本过滤、语义降序的 NeoForge 版本名。</summary>
        public static async Task<string[]> GetVersionsAsync(HttpClient http, string mcVersion)
        {
            string neoJson, forgeJson;
            lock (_cacheLock)
            {
                if (_cache is { } c && DateTimeOffset.UtcNow - c.At < TimeSpan.FromMinutes(10))
                {
                    neoJson = c.Neo;
                    forgeJson = c.Forge;
                    goto have;
                }
            }
            neoJson = await FetchCatalogAsync(http, "neoforge");
            try { forgeJson = await FetchCatalogAsync(http, "forge"); }
            catch { forgeJson = "[]"; }
            lock (_cacheLock)
                _cache = (neoJson, forgeJson, DateTimeOffset.UtcNow);
        have:
            var target = NormalizeMc(mcVersion);
            var all = new List<string>();
            if (target == "1.20.1")
            {
                // 1.20.1 专属 artifact：版本名 1.20.1-47.1.x（剥离前缀显示），无前缀的孤立条目跳过（安装器路径不规则）
                foreach (var name in ParseVersions(forgeJson))
                {
                    if (name.StartsWith("1.20.1-", StringComparison.Ordinal))
                        all.Add(name["1.20.1-".Length..]);
                }
            }
            else
            {
                foreach (var name in ParseVersions(neoJson))
                {
                    if (MapCatalogVersionToMc(name) == target)
                        all.Add(name);
                }
            }
            return SortDescending(all);
        }

        /// <summary>解析目录 JSON 的 versions 数组。</summary>
        public static string[] ParseVersions(string json)
        {
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != System.Text.Json.JsonValueKind.Object
                || !doc.RootElement.TryGetProperty("versions", out var arr)
                || arr.ValueKind != System.Text.Json.JsonValueKind.Array)
                throw new Exception("NeoForge 版本目录格式异常。");
            return arr.EnumerateArray()
                .Select(v => v.GetString())
                .Where(v => !string.IsNullOrWhiteSpace(v))
                .Cast<string>()
                .ToArray();
        }

        /// <summary>目录版本名 → MC 版本名（无法识别返回 null，宽容跳过而不是抛异常）。</summary>
        public static string? MapCatalogVersionToMc(string versionName)
        {
            if (string.IsNullOrWhiteSpace(versionName)) return null;
            var name = versionName;
            if (name.StartsWith("neoforge-", StringComparison.Ordinal))
                name = name["neoforge-".Length..];
            // 愚人节快照特例：0.25w14craftmine.3-beta → MC 25w14craftmine
            if (name.StartsWith("0.", StringComparison.Ordinal))
            {
                var parts = name.Split('.');
                return parts.Length >= 2 && parts[1].Length > 0 && parts[1].Any(char.IsLetter)
                    ? parts[1] : null;
            }
            // 取前导数字段：20.4.51 → [20,4,51]；26.3.0.101 → [26,3,0,101]
            var n = 0;
            while (n < name.Length && (char.IsDigit(name[n]) || name[n] == '.')) n++;
            var segStr = name[..n].Split('.');
            if (segStr.Length < 2 || segStr.Any(s => s.Length == 0 || !int.TryParse(s, out _)))
                return null;
            var seg = segStr.Select(int.Parse).ToArray();
            if (seg[0] is 20 or 21 && seg.Length >= 3)
                return NormalizeMc($"1.{seg[0]}.{seg[1]}");
            if (seg[0] >= 26 && seg.Length >= 4)
                return NormalizeMc($"{seg[0]}.{seg[1]}.{seg[2]}");
            return null;
        }

        /// <summary>MC 版本名规范化：1.21.0 → 1.21（与官方目录映射对齐）。</summary>
        public static string NormalizeMc(string mc)
        {
            var parts = mc.Split('.');
            if (parts.Length == 3 && parts[2] == "0")
                return string.Join('.', parts.Take(2));
            return mc;
        }

        /// <summary>构造安装器直链；mc==1.20.1 时 artifact 为 net/neoforged/forge，否则 net/neoforged/neoforge。</summary>
        public static string InstallerArtifact(string mcVersion, string neoVersion, out string installerUrl)
        {
            if (NormalizeMc(mcVersion) == "1.20.1")
            {
                var full = $"1.20.1-{neoVersion}";
                installerUrl = $"https://maven.neoforged.net/releases/net/neoforged/forge/{full}/forge-{full}-installer.jar";
                return full;
            }
            installerUrl = $"https://maven.neoforged.net/releases/net/neoforged/neoforge/{neoVersion}/neoforge-{neoVersion}-installer.jar";
            return neoVersion;
        }

        /// <summary>语义降序：正式版永远排在 beta 之后列出的条目前面，各自内部按版本号降序。</summary>
        public static string[] SortDescending(List<string> versions)
        {
            static int[] Key(string v)
            {
                var head = v.Split('-')[0];
                var seg = head.Split('.');
                var keys = new int[6];
                for (var i = 0; i < 6; i++)
                    if (i < seg.Length && int.TryParse(seg[i], out var x)) keys[i] = x;
                return keys;
            }
            return versions
                .OrderBy(v => v.EndsWith("-beta", StringComparison.Ordinal)) // 正式版在前（false < true），beta 全部垫底
                .ThenByDescending(Key, Comparer<int[]>.Create((a, b) =>
                {
                    for (var i = 0; i < a.Length; i++)
                        if (a[i] != b[i]) return a[i].CompareTo(b[i]);
                    return 0;
                }))
                .ToArray();
        }
    }

    public Task FabricInstallAsync(string mcVersion, string? loaderVersion, CancellationToken ct = default)
        => RunInInstallGateAsync(ct, async () =>
        {
            var ins = new CmlLib.Core.ModLoaders.FabricMC.FabricInstaller(Http);
            if (loaderVersion == null)
                await ins.Install(mcVersion, new MinecraftPath(RootPath));
            else
                await ins.Install(mcVersion, loaderVersion, new MinecraftPath(RootPath));
        });

    public async Task<string[]> FabricLoadersAsync(string mcVersion)
    {
        var loaders = await new CmlLib.Core.ModLoaders.FabricMC.FabricInstaller(Http).GetLoaders(mcVersion);
        return loaders.Select(l => l.Version).ToArray();
    }

    public Task QuiltInstallAsync(string mcVersion, string? loaderVersion, CancellationToken ct = default)
        => RunInInstallGateAsync(ct, async () =>
        {
            var ins = new CmlLib.Core.ModLoaders.QuiltMC.QuiltInstaller(Http);
            if (loaderVersion == null)
                await ins.Install(mcVersion, new MinecraftPath(RootPath));
            else
                await ins.Install(mcVersion, loaderVersion, new MinecraftPath(RootPath));
        });

    public async Task<string[]> QuiltLoadersAsync(string mcVersion)
    {
        var loaders = await new CmlLib.Core.ModLoaders.QuiltMC.QuiltInstaller(Http).GetLoaders(mcVersion);
        return loaders.Select(l => l.Version).ToArray();
    }

    // ---------- Legacy Fabric（冷门装载器：为 1.3 - 1.13 等旧版本提供 Fabric 风格加载器） ----------
    private const string LegacyFabricMeta = "https://meta.legacyfabric.net/v2";

    /// <summary>Legacy Fabric 元数据不含 Mojang 域名，走直连（与 Fabric / Quilt meta 一致）。</summary>
    private static HttpClient HttpForMeta => new() { Timeout = TimeSpan.FromSeconds(30) };

    public async Task<string[]> LegacyFabricLoadersAsync(string mcVersion)
    {
        using var http = HttpForMeta;
        var json = await http.GetFromJsonAsync<System.Text.Json.JsonElement>(
            $"{LegacyFabricMeta}/versions/loader/{Uri.EscapeDataString(mcVersion)}");
        return json.EnumerateArray()
            .Select(e => e.GetProperty("version").GetString() ?? "")
            .Where(v => v.Length > 0)
            .ToArray();
    }

    public Task LegacyFabricInstallAsync(string mcVersion, string? loaderVersion, CancellationToken ct = default)
        => RunInInstallGateAsync(ct, async () =>
        {
            // 无指定版本时取 API 返回的第一个（最新）
            if (loaderVersion == null)
            {
                var list = await LegacyFabricLoadersAsync(mcVersion);
                loaderVersion = list.FirstOrDefault()
                    ?? throw new Exception($"Legacy Fabric 没有 {mcVersion} 可用的加载器版本。");
            }
            using var http = HttpForMeta;
            var profile = await http.GetStringAsync(
                $"{LegacyFabricMeta}/versions/loader/{Uri.EscapeDataString(mcVersion)}/{Uri.EscapeDataString(loaderVersion)}/profile/json");
            // profile 为继承原版的完整版本 JSON（inheritsFrom = mcVersion），落盘后走常规安装补全库
            var id = $"legacy-fabric-{loaderVersion}-{mcVersion}";
            var dir = Path.Combine(RootPath, "versions", id);
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, id + ".json"), profile);
            // 本方法已持有安装闸门，这里必须走不带闸的核心实现（避免嵌套死锁）
            await InstallCoreAsync(id, null, null, ct);
        });

    // ---------- LiteLoader（冷门装载器：1.5 - 1.12 时代的 Mod 加载器） ----------
    public async Task<string[]> LiteLoaderVersionsAsync(string mcVersion)
    {
        var loaders = await new CmlLib.Core.ModLoaders.LiteLoader.LiteLoaderInstaller(Http)
            .GetAllLiteLoaders();
        return loaders.Where(l => l.BaseVersion == mcVersion)
            .Select(l => l.Version)
            .ToArray();
    }

    public Task LiteLoaderInstallAsync(string mcVersion, string? loaderVersion, CancellationToken ct = default)
        => RunInInstallGateAsync(ct, async () =>
        {
            var ins = new CmlLib.Core.ModLoaders.LiteLoader.LiteLoaderInstaller(Http);
            var loaders = (await ins.GetAllLiteLoaders()).Where(l => l.BaseVersion == mcVersion).ToArray();
            var loader = loaderVersion == null
                ? loaders.LastOrDefault()
                : loaders.FirstOrDefault(l => l.Version == loaderVersion)
                    ?? throw new Exception($"LiteLoader {loaderVersion} 不适用于 {mcVersion}。");
            if (loader == null)
                throw new Exception($"LiteLoader 没有 {mcVersion} 可用的版本。");
            var baseVersion = await Launcher.GetVersionAsync(mcVersion);
            await ins.Install(loader, baseVersion, new MinecraftPath(RootPath));
        });

    /// <summary>
    /// Forge 镜像（BMCLAPI）：版本列表 JSON 解析与安装器直链构造。
    /// 独立静态类便于单元测试（国内直连 files.minecraftforge.net 常超时）。
    /// </summary>
    public static class ForgeMirror
    {
        public const string BaseUrl = "https://bmclapi2.bangbang93.com";

        /// <summary>解析 BMCLAPI /forge/minecraft/{mc} 的 JSON 数组 → Forge 版本名（升序，与官方 HTML 顺序一致）。</summary>
        public static string[] ParseBmclapiVersionList(string json)
        {
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != System.Text.Json.JsonValueKind.Array)
                throw new Exception("BMCLAPI Forge 版本列表格式异常。");
            return doc.RootElement.EnumerateArray()
                .Select(e => e.TryGetProperty("version", out var v) ? v.GetString() : null)
                .Where(v => !string.IsNullOrWhiteSpace(v))
                .Cast<string>()
                .Distinct()
                .ToArray();
        }

        /// <summary>构造直连 BMCLAPI maven 安装器的 ForgeVersion（免去二次抓官方 HTML）。</summary>
        public static CmlLib.Core.Installer.Forge.Versions.ForgeVersion BuildForgeVersion(string mcVersion, string forgeVersion)
        {
            var key = $"{mcVersion}-{forgeVersion}";
            return new CmlLib.Core.Installer.Forge.Versions.ForgeVersion(mcVersion, forgeVersion)
            {
                Files = new[]
                {
                    new ForgeVersionFile
                    {
                        Type = "installer",
                        DirectUrl = $"{BaseUrl}/maven/net/minecraftforge/forge/{key}/{key}-installer.jar",
                    },
                },
            };
        }
    }

    /// <summary>
    /// 构造游戏目录。开启版本隔离时，存档 / mod / 资源包 / 截图等放入
    /// versions/&lt;id&gt;/，而 assets / libraries / versions 共享基础目录（与 PCL 版本隔离一致）。
    /// v0.1.6：版本独立设置可按版本覆盖全局隔离开关。
    /// </summary>
    public MinecraftPath BuildGamePath(string versionName)
    {
        var root = AppSettings.Instance.GameRoot;
        if (!VersionSettingsStore.EffectiveIsolation(versionName, AppSettings.Instance.VersionIsolation))
            return new MinecraftPath(root);

        var isoDir = Path.Combine(root, "versions", versionName);
        Directory.CreateDirectory(isoDir);
        var iso = new MinecraftPath(isoDir)
        {
            Library = Path.Combine(root, "libraries"),
            Assets = Path.Combine(root, "assets"),
            Versions = Path.Combine(root, "versions"),
            Runtime = Path.Combine(root, "runtime"),
            Resource = Path.Combine(root, "resources"),
        };
        return iso;
    }

    /// <summary>
    /// v0.1.10 游戏窗口大小解析（纯函数，对齐 PCL）：
    /// - "custom"：使用自定义宽高（非法值回落 1280×720）；
    /// - "match-launcher"：与启动器窗口一致（启动器尺寸不可用时回落默认）；
    /// - 其余（default）：1280×720。
    /// </summary>
    public static (int Width, int Height) ResolveWindowSize(
        string? mode, int customWidth, int customHeight, (double W, double H) launcherSize)
    {
        const int defW = 1280, defH = 720;
        switch (mode)
        {
            case "custom":
            {
                var w = customWidth > 0 ? customWidth : defW;
                var h = customHeight > 0 ? customHeight : defH;
                return (Math.Clamp(w, 100, 16384), Math.Clamp(h, 100, 16384));
            }
            case "match-launcher" when launcherSize.W >= 100 && launcherSize.H >= 100:
                return ((int)Math.Round(launcherSize.W), (int)Math.Round(launcherSize.H));
            default:
                return (defW, defH);
        }
    }

    /// <summary>读取启动器主窗口当前大小（DIP；不可用时返回 (0,0)，由 ResolveWindowSize 回落）。</summary>
    private static (double W, double H) LauncherWindowSize()
    {
#if !HCL_HEADLESS
        try
        {
            var win = System.Windows.Application.Current?.MainWindow;
            if (win == null) return (0, 0);
            if (!win.Dispatcher.CheckAccess())
                return win.Dispatcher.Invoke(() => (win.ActualWidth, win.ActualHeight));
            return (win.ActualWidth, win.ActualHeight);
        }
        catch { return (0, 0); }
#else
        return (0, 0); // 无头测试环境：无 WPF，按不可用处理
#endif
    }

    /// <summary>
    /// 启动游戏并返回进程包装（附输出事件）。
    /// authlibServer 不为空时，自动注入 authlib-injector（第三方验证站登录，PCL 同款）。
    /// offlineSkinPath 不为空时（离线账号 + 自定义皮肤），优先走本地 Yggdrasil（v0.16.18，
    /// slim 模型完整支持），失败回退 jar 默认贴图补丁
    /// 默认贴图（PCL 式离线皮肤）：必须在 InstallAsync 之后打补丁，否则会被文件校验重下洗掉。
    /// </summary>
    public async Task<CmlLib.Core.ProcessBuilder.ProcessWrapper> LaunchAsync(
        string versionName, MSession session,
        IProgress<CmlLib.Core.Installers.InstallerProgressChangedEventArgs>? fileProgress,
        IProgress<CmlLib.Core.ByteProgress>? byteProgress,
        Action<string>? onLog, string? authlibServer = null, string? javaPathOverride = null,
        string? offlineSkinPath = null, string? quickServer = null, Action<int>? onStage = null,
        CancellationToken ct = default, string? offlineSkinModel = null)
    {
        var option = new MLaunchOption
        {
            Path = BuildGamePath(versionName),
            Session = session,
            VersionType = "HardmacroCraft",
            GameLauncherName = "HardmacroCraft",
            GameLauncherVersion = LauncherVersion,
        };

        // fix6：游戏内存自动检测（PCL 同款「自动分配」）。自动模式下每次启动按当前
        // 物理内存计算推荐值；手动模式用设置页滑杆值。超出物理内存时警告但不阻断启动。
        // v0.1.6：版本独立设置可按版本覆盖内存模式与分配值。
        var totalMb = SystemInfo.TotalPhysicalMemoryMb;
        var verMem = VersionSettingsStore.Get(versionName);
        var memAuto = verMem?.MemoryAuto ?? AppSettings.Instance.MemoryAuto;
        var memMb = memAuto
            ? (int)SystemInfo.RecommendedMemoryMb(totalMb)
            : verMem?.MemoryMb > 0 ? verMem.MemoryMb : AppSettings.Instance.MemoryMb;
        option.MaximumRamMb = memMb;
        // fix7（PCL 对齐）：初始内存 -Xms 自动设为 min(2GB, 分配值)，加快堆预热且避免反复扩容
        option.MinimumRamMb = Math.Min(memMb, 2048);
        onLog?.Invoke($"[启动] 游戏内存 {memMb}MB" +
            (memAuto
                ? $"（自动检测，物理内存 {totalMb}MB）"
                : (verMem?.MemoryAuto == false ? "（版本设置手动指定）" : "（手动设置）")));
        var memWarn = SystemInfo.CheckAllocatedMemory(memMb);
        if (memWarn != null) onLog?.Invoke("[警告] " + memWarn);

        // fix6：主页「快速进服」（PCL 同款）—— 启动后直接连入服务器（host 或 host:port）
        if (!string.IsNullOrWhiteSpace(quickServer))
        {
            var (serverIp, serverPort) = ParseServerAddress(quickServer);
            if (serverIp != null)
            {
                option.ServerIp = serverIp;
                if (serverPort > 0) option.ServerPort = serverPort;
                onLog?.Invoke($"[启动] 快速进服 {serverIp}" + (serverPort > 0 ? $":{serverPort}" : ""));
            }
            else
            {
                onLog?.Invoke($"[警告] 服务器地址无法解析（{quickServer}），已忽略，正常启动。");
            }
        }
        // Java：调用方解析好的路径（自动安装/自动挑选结果）优先，其次用户手填路径；
        // fix5：手填支持文件夹 / java.exe，自动递归解析为 javaw.exe
        // v0.1.6：版本独立 Java 路径优先（显式用户选择）；其次调用方传入的路径；最后全局设置
        var verJava = VersionSettingsStore.Get(versionName)?.JavaPath;
        var userJavaRaw = !string.IsNullOrWhiteSpace(verJava) ? verJava
            : javaPathOverride ?? AppSettings.Instance.JavaPath;
        if (!string.IsNullOrWhiteSpace(verJava))
            onLog?.Invoke($"[启动] 使用版本独立 Java: {verJava}");
        var userJava = JavaManager.ResolveJavaPath(userJavaRaw);
        if (userJava == null && !string.IsNullOrWhiteSpace(userJavaRaw))
            onLog?.Invoke($"[警告] 设置中的 Java 路径无效（{userJavaRaw}），改用自动选择。");
        if (!string.IsNullOrWhiteSpace(userJava))
            option.JavaPath = userJava;

        // Java 自动管理（PCL 同款）：按版本需要自动挑选托管 Java
        var autoJava = JavaManager.PickJavaFor(versionName, AppSettings.Instance.GameRoot,
            userJava, AppSettings.Instance.AutoJavaSelect);
        if (autoJava != null)
        {
            option.JavaPath = autoJava;
            onLog?.Invoke($"[启动] 已自动选择 Java: {autoJava}");
        }

        // 游戏窗口分辨率（v0.1.10 对齐 PCL：默认 1280×720 / 与启动器窗口一致 / 自定义；
        // 版本独立设置的窗口模式覆盖全局设置；全屏开关注入 --fullscreen）
        var verWindow = VersionSettingsStore.Get(versionName);
        var windowMode = !string.IsNullOrWhiteSpace(verWindow?.WindowMode)
            ? verWindow.WindowMode
            : AppSettings.Instance.GameWindowSizeMode;
        var (gw, gh) = ResolveWindowSize(
            windowMode,
            verWindow is { WindowWidth: > 0 } ? verWindow.WindowWidth : AppSettings.Instance.GameWidth,
            verWindow is { WindowHeight: > 0 } ? verWindow.WindowHeight : AppSettings.Instance.GameHeight,
            LauncherWindowSize());
        option.ScreenWidth = gw;
        option.ScreenHeight = gh;
        onLog?.Invoke($"[启动] 游戏窗口 {gw}×{gh}" + (windowMode switch
        {
            "match-launcher" => "（与启动器窗口大小一致）",
            "custom" => "（自定义）",
            _ => "（默认 1280×720，可在设置中调整）",
        }));

        // fix7：启动前游戏选项补丁（PCL 同款可选）—— 跳过初始屏幕 / 游戏语言
        try
        {
            GameOptions.ApplyForVersion(AppSettings.Instance.GameRoot, versionName,
                VersionSettingsStore.EffectiveIsolation(versionName, AppSettings.Instance.VersionIsolation),
                AppSettings.Instance.GameLang, AppSettings.Instance.SkipOnboarding);
            if (AppSettings.Instance.SkipOnboarding)
                onLog?.Invoke("[启动] 已跳过初始屏幕（onboardAccessibility=false）");
            if (!string.IsNullOrWhiteSpace(AppSettings.Instance.GameLang))
                onLog?.Invoke($"[启动] 游戏语言已设为 {AppSettings.Instance.GameLang}");
        }
        catch (Exception gex)
        {
            onLog?.Invoke("[警告] 游戏选项写入失败（不影响启动）: " + gex.Message);
        }

        // 第三方验证站：下载（幂等）authlib-injector.jar 并以 -javaagent 注入
        if (!string.IsNullOrWhiteSpace(authlibServer))
        {
            var jar = await Services.AuthlibService.EnsureAgentJarAsync(AppSettings.ConfigDir, Http, onLog);
            option.ExtraJvmArguments = new[] { new CmlLib.Core.ProcessBuilder.MArgument($"-javaagent:{jar}={authlibServer}") };
            onLog?.Invoke($"已注入 authlib-injector: {authlibServer}");
        }

        // fix8（PCL 同款）：默认 JVM 优化参数开关 + 用户自定义参数（自定义在后、优先生效）。
        // v0.1.6：版本独立设置里填了自定义 JVM 参数时按版本覆盖全局。
        var verJvmArgs = VersionSettingsStore.Get(versionName)?.CustomJvmArgs;
        var customJvmArgs = !string.IsNullOrWhiteSpace(verJvmArgs) ? verJvmArgs : AppSettings.Instance.CustomJvmArgs;
        var jvmExtra = LaunchArgs.BuildJvmExtra(AppSettings.Instance.JvmOptimize, customJvmArgs);
        if (jvmExtra.Count > 0)
        {
            var merged = new List<CmlLib.Core.ProcessBuilder.MArgument>(option.ExtraJvmArguments ?? Array.Empty<CmlLib.Core.ProcessBuilder.MArgument>());
            merged.AddRange(jvmExtra.Select(a => new CmlLib.Core.ProcessBuilder.MArgument(a)));
            option.ExtraJvmArguments = merged.ToArray();
            if (AppSettings.Instance.JvmOptimize)
                onLog?.Invoke($"[启动] JVM 优化参数已启用（G1GC / Forge 兼容 / Log4Shell 缓解）");
            if (LaunchArgs.ParseArgs(customJvmArgs).Count > 0)
                onLog?.Invoke($"[启动] 已应用 {LaunchArgs.ParseArgs(customJvmArgs).Count} 个自定义 JVM 参数" +
                    (verJvmArgs != null ? "（版本独立设置）" : ""));
        }

        // fix8（PCL 的“游戏参数”）：自定义游戏参数（如 --demo）附加在游戏命令行末尾
        var gameExtra = LaunchArgs.BuildGameExtra(AppSettings.Instance.CustomGameArgs);
        if (gameExtra.Count > 0)
        {
            option.ExtraGameArguments = gameExtra.Select(a => new CmlLib.Core.ProcessBuilder.MArgument(a)).ToArray();
            onLog?.Invoke($"[启动] 已应用 {gameExtra.Count} 个自定义游戏参数");
        }

        // fix8（PCL 同款）：全屏启动 —— 忽略窗口分辨率设置，游戏以全屏打开
        option.FullScreen = AppSettings.Instance.GameFullscreen;
        if (option.FullScreen) onLog?.Invoke("[启动] 全屏启动（--fullscreen）");

        // 先安装文件（jar / assets / libraries），再构建并启动进程。
        // 过全局安装闸门：装载器安装等任务未结束时排队等待（而不是抛 Already installing），
        // 用户可在日志里看到等待原因；v0.1.1 起排队期间可取消。
        // v0.1.1 校验缓存：上次启动成功校验过的版本直接跳过补全（以前每次启动都对全部
        // 2800+ 文件重新算哈希，看起来像"每次都重新补全所有游戏文件"）。
        onLog?.Invoke("[启动] 检查游戏文件（jar / assets / libraries）...");
        onStage?.Invoke(2); // fix7：阶段回调 → 主页显示「正在补全游戏文件【2/3】」
        var stampOk = !AppSettings.Instance.VerifyFilesEveryLaunch
                      && VerifyStamp.IsValid(AppSettings.Instance.GameRoot, versionName);
        if (stampOk)
        {
            onLog?.Invoke("[启动] 游戏文件已校验过，快速启动（跳过补全）。重新校验可在设置中开启，或删除 config/verify-cache/。");
        }
        else
        {
            await RunInInstallGateAsync<object?>(ct, async () =>
            {
                // v0.1.1 多线程预取：CmlLib 内置安装器逐个下载，2800+ 个资源文件串行极慢；
                // 先按设置页线程数并发预取（已完整的自动跳过），失败不中断（内置安装器兜底）。
                try
                {
                    await PrefetchGameFilesAsync(option.Path, versionName, onLog, fileProgress, byteProgress, ct);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception pex)
                {
                    onLog?.Invoke("[启动] 多线程预取中断，改由内置安装器继续: " + pex.Message);
                }
                await Launcher.InstallAsync(versionName, fileProgress, byteProgress, ct).AsTask();
                return null;
            }, (Action<string>?)onLog);
            VerifyStamp.Write(AppSettings.Instance.GameRoot, versionName);
        }

        // 离线皮肤（v0.16.18，PCL SE 式）：本地 Yggdrasil 服务 + authlib-injector 注入 ——
        // profile 的 textures.metadata.model 传达纤细/经典模型，游戏按对应骨架渲染；
        // 服务启动或 jar 下载失败时回退 jar 默认贴图补丁（v0.16.13 方案，classic 布局）。
        // 两路径都只在安装完成/校验之后进行，失败只记日志，绝不阻断启动。
        LocalYggdrasilService? localYg = null;
        if (!string.IsNullOrWhiteSpace(offlineSkinPath) && File.Exists(offlineSkinPath))
        {
            try
            {
                var skinBytes = File.ReadAllBytes(offlineSkinPath);
                if (SkinService.IsSkinPng(skinBytes))
                {
                    var uuidNoDash = (session.UUID ?? "").Replace("-", "");
                    if (uuidNoDash.Length == 32)
                    {
                        localYg = LocalYggdrasilService.Start(session.Username, session.UUID,
                            offlineSkinPath, offlineSkinModel);
                        var jarYg = await Services.AuthlibService.EnsureAgentJarAsync(AppSettings.ConfigDir, Http, onLog);
                        // 追加而不是覆盖：保留前面已注入的 JVM 优化 / 自定义参数（此前直接赋值会把它们全部丢掉）
                        var ygArgs = new List<CmlLib.Core.ProcessBuilder.MArgument>(
                            option.ExtraJvmArguments ?? Array.Empty<CmlLib.Core.ProcessBuilder.MArgument>());
                        ygArgs.Add(new CmlLib.Core.ProcessBuilder.MArgument($"-javaagent:{jarYg}={localYg.ApiRoot}"));
                        option.ExtraJvmArguments = ygArgs.ToArray();
                        // 本地 Yggdrasil 方案参照 PCL SE 的实现思路（authlib-injector 白名单 127.0.0.1）
                        onLog?.Invoke($"[皮肤] 已启用本地皮肤服务（模型 {offlineSkinModel ?? "classic"}，纤细模型完整支持）：{localYg.ApiRoot}");
                    }
                    else
                    {
                        onLog?.Invoke("[皮肤] 离线 UUID 缺失，回退 jar 贴图补丁注入。");
                    }
                }
            }
            catch (Exception yex)
            {
                // 服务已启动但后续步骤失败（如 authlib-injector 下载失败）：停掉服务并回退 jar 补丁
                try { localYg?.Dispose(); } catch { }
                localYg = null;
                onLog?.Invoke("[皮肤] 本地皮肤服务启动失败，回退 jar 贴图补丁：" + yex.Message);
            }
        }

        // jar 默认贴图补丁（v0.16.13 回退路径；Yggdrasil 已生效时跳过）：CmlLib 对 client jar
        // 做 SHA1 校验，补丁必须落在校验之后才不会被重新下载覆盖。
        if (localYg == null && !string.IsNullOrWhiteSpace(offlineSkinPath) && File.Exists(offlineSkinPath))
        {
            try
            {
                var skinBytes = File.ReadAllBytes(offlineSkinPath);
                if (SkinService.IsSkinPng(skinBytes))
                {
                    var jarPath = SkinService.ResolveMainJarPath(
                        option.Path.Versions ?? Path.Combine(AppSettings.Instance.GameRoot, "versions"), versionName);
                    if (jarPath != null)
                    {
                        var entries = SkinService.PatchJarDefaultSkin(jarPath, skinBytes);
                        onLog?.Invoke($"[皮肤] 离线皮肤已注入 {Path.GetFileName(jarPath)}（{entries.Count} 处默认贴图，仅本机单机可见）");
                    }
                    else
                    {
                        onLog?.Invoke("[皮肤] 未找到版本主 jar，本次跳过离线皮肤注入。");
                    }
                }
                else
                {
                    onLog?.Invoke("[皮肤] 皮肤文件不是有效的 64×64 / 64×32 PNG，已跳过注入。");
                }
            }
            catch (Exception sex)
            {
                onLog?.Invoke("[皮肤] 离线皮肤注入失败（不影响启动）: " + sex.Message);
            }
        }

        onLog?.Invoke("[启动] 游戏文件就绪，正在创建游戏进程...");
        onStage?.Invoke(3); // fix7：阶段回调 → 主页显示「正在启动游戏【3/3】」
        // v0.1.12 卡住修复：创建进程阶段每 30 秒输出一次心跳日志（拉取版本/库清单慢时
        // 用户能看到“仍在推进”而不是以为卡死），且取消令牌立即生效（不再无限干等）。
        System.Diagnostics.Process process;
        try
        {
            var createTask = Launcher.CreateProcessAsync(versionName, option).AsTask();
            var swCreate = System.Diagnostics.Stopwatch.StartNew();
            while (true)
            {
                var done = await Task.WhenAny(createTask, Task.Delay(TimeSpan.FromSeconds(30), ct));
                if (done == createTask) break;
                if (ct.IsCancellationRequested) throw new OperationCanceledException(ct);
                onLog?.Invoke($"[启动] 正在构建启动参数 / 校验环境（已等待 {swCreate.Elapsed.TotalSeconds:0} 秒；网络慢时会更久）...");
            }
            process = await createTask; // 传播创建阶段的真实异常
        }
        catch
        {
            // 进程未创建成功：停掉本地皮肤服务，避免端口泄漏
            try { localYg?.Dispose(); } catch { }
            throw;
        }
        var wrapper = new ProcessWrapper(process);
        // ===== v0.16.10：启动前自动备份存档（可选安全网；线程池执行，失败不阻断启动） =====
        if (AppSettings.Instance.AutoBackupSavesOnLaunch)
        {
            await System.Threading.Tasks.Task.Run(() =>
            {
                try
                {
                    var zips = SaveBackupService.BackupAll();
                    SaveBackupService.PruneKeepN(SaveBackupService.BackupDir(),
                        AppSettings.Instance.AutoBackupKeepCount);
                    if (zips.Count > 0)
                        onLog?.Invoke($"[备份] 存档已自动备份 {zips.Count} 份（保留最近 {Math.Max(1, AppSettings.Instance.AutoBackupKeepCount)} 份）：{string.Join("、", zips.Select(System.IO.Path.GetFileName))}");
                }
                catch (Exception ex) { onLog?.Invoke($"[备份] 自动备份失败（不影响启动）：{ex.Message}"); }
            });
        }
        // ===== v0.16.0：启动前命令（Prism 同款；线程池执行避免阻塞 UI 上下文，失败不阻断启动） =====
        await System.Threading.Tasks.Task.Run(() => RunShellCommand(AppSettings.Instance.PreLaunchCommand, "启动前", onLog));
        // v0.16.0：游戏时长统计（HMCL/PCL2 同款）——进程退出即落账 + 执行退出后命令
        var startedUtc = DateTime.UtcNow;
        wrapper.Exited += (_, _) =>
        {
            try
            {
                var secs = (DateTime.UtcNow - startedUtc).TotalSeconds;
                PlayTimeStore.AddSession(versionName, secs);
                onLog?.Invoke($"[统计] 本次游玩 {TimeSpan.FromSeconds(secs):hh\\:mm\\:ss}，已累计：{PlayTimeStore.Format(PlayTimeStore.GetTotalSeconds(versionName))}");
            }
            catch { /* 统计失败不影响退出流程 */ }
            try
            {
                localYg?.Dispose(); // v0.16.18：游戏退出即停本地皮肤服务，释放端口
                onLog?.Invoke("[皮肤] 本地皮肤服务已关闭。");
            }
            catch { /* 服务停止失败不影响退出流程 */ }
            try
            {
                var code = wrapper.Process?.HasExited == true ? wrapper.Process.ExitCode : -1;
                RunShellCommand(AppSettings.Instance.PostExitCommand.Replace("%EXIT%", code.ToString()), "退出后", onLog);
            }
            catch { /* 后命令异常不影响退出流程 */ }
        };
        if (onLog != null)
        {
            wrapper.OutputReceived += (_, line) => onLog(line ?? "");
            // 游戏退出事件：把退出码写回日志（Exited 在线程池触发，onLog 内部已做 UI 封送）
            wrapper.Exited += (_, _) =>
            {
                try
                {
                    var code = wrapper.Process?.HasExited == true ? wrapper.Process.ExitCode : -1;
                    onLog($"[启动] 游戏已退出，退出代码 {code}");
                }
                catch
                {
                    onLog("[启动] 游戏已退出");
                }
            };
        }
        try
        {
            wrapper.StartWithEvents();
        }
        catch
        {
            // 进程启动失败：停掉本地皮肤服务，避免端口泄漏
            try { localYg?.Dispose(); } catch { }
            throw;
        }
        return wrapper;
    }

    /// <summary>
    /// v0.1.1 多线程预取：把 client jar / libraries / assets 里缺失的文件列出来，
    /// 用 DownloadEngine 按「设置 → 下载线程数」并发预下载。
    /// - 已完整的文件自动跳过（sha1 / 大小校验）；
    /// - 远古版（virtual / resources 映射资源索引）结构特殊，直接交给内置安装器；
    /// - 任何失败都不阻断启动（CmlLib 内置安装器会接着补）。
    /// </summary>
    private async Task PrefetchGameFilesAsync(
        MinecraftPath path, string versionName, Action<string>? onLog,
        IProgress<CmlLib.Core.Installers.InstallerProgressChangedEventArgs>? fileProgress,
        IProgress<CmlLib.Core.ByteProgress>? byteProgress, CancellationToken ct)
    {
        var threads = Math.Clamp(AppSettings.Instance.DownloadThreads, 1, 256);
        if (threads <= 1) return; // 单线程：直接用内置安装器，行为与旧版一致

        var mv = await Launcher.GetVersionAsync(versionName, ct);
        var items = new List<DownloadEngine.BatchItem>();

        // 1) client jar（主 jar；MainJarId 与版本 id 可能不同）
        var client = mv.Client;
        var jarId = !string.IsNullOrEmpty(mv.MainJarId) ? mv.MainJarId : mv.Id;
        var jarPath = !string.IsNullOrEmpty(client?.Path) ? client.Path : $"{jarId}/{jarId}.jar";
        if (!string.IsNullOrEmpty(client?.Url))
        {
            var jarDest = System.IO.Path.Combine(path.Versions, jarPath.Replace('/', System.IO.Path.DirectorySeparatorChar));
            if (!File.Exists(jarDest))
                items.Add(new DownloadEngine.BatchItem
                {
                    Url = client!.Url, Dest = jarDest, DisplayName = jarId + ".jar",
                    Sha1 = string.IsNullOrEmpty(client.Sha1) ? null : client.Sha1, Size = client.Size,
                });
        }

        // 2) libraries（整条 inheritsFrom 链；跳过纯服务端库； natives-windows 一并预取）
        var libs = new List<CmlLib.Core.Version.MLibrary>();
        for (CmlLib.Core.Version.IVersion? cur = mv; cur != null; cur = cur.ParentVersion)
            libs.AddRange(cur.Libraries);
        foreach (var lib in libs)
        {
            if (lib.IsServerRequired) continue;
            var artifact = lib.Artifact;
            if (!string.IsNullOrEmpty(artifact?.Url) && !string.IsNullOrEmpty(artifact.Path))
            {
                var dest = System.IO.Path.Combine(path.Library, artifact.Path.Replace('/', System.IO.Path.DirectorySeparatorChar));
                if (!File.Exists(dest))
                    items.Add(new DownloadEngine.BatchItem
                    {
                        Url = artifact.Url, Dest = dest,
                        DisplayName = "libraries/" + artifact.Path,
                        Sha1 = string.IsNullOrEmpty(artifact.Sha1) ? null : artifact.Sha1, Size = artifact.Size,
                    });
            }
            if (lib.Natives != null && lib.Natives.TryGetValue("windows", out var nw)
                && lib.Classifiers != null && lib.Classifiers.TryGetValue(nw, out var nat)
                && !string.IsNullOrEmpty(nat?.Url) && !string.IsNullOrEmpty(nat.Path))
            {
                var dest = System.IO.Path.Combine(path.Library, nat.Path.Replace('/', System.IO.Path.DirectorySeparatorChar));
                if (!File.Exists(dest))
                    items.Add(new DownloadEngine.BatchItem
                    {
                        Url = nat.Url, Dest = dest,
                        DisplayName = "libraries/" + nat.Path,
                        Sha1 = string.IsNullOrEmpty(nat.Sha1) ? null : nat.Sha1, Size = nat.Size,
                    });
            }
        }

        // 3) assets（资源索引 + 全部资源对象；远古版 virtual 索引（legacy/pre-1.6）结构特殊，跳过交给内置安装器）
        var assetIndex = mv.AssetIndex;
        var isLegacyAssetIndex = assetIndex != null && (assetIndex.Id == "legacy" || assetIndex.Id == "pre-1.6");
        if (!string.IsNullOrEmpty(assetIndex?.Url) && !isLegacyAssetIndex)
        {
            var indexDest = System.IO.Path.Combine(path.Assets, "indexes", assetIndex.Id + ".json");
            if (!File.Exists(indexDest))
            {
                items.Add(new DownloadEngine.BatchItem
                {
                    Url = assetIndex.Url, Dest = indexDest, DisplayName = "assets/indexes/" + assetIndex.Id + ".json",
                    Sha1 = string.IsNullOrEmpty(assetIndex.Sha1) ? null : assetIndex.Sha1, Size = assetIndex.Size,
                });
            }
            if (File.Exists(indexDest))
            {
                try
                {
                    using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(indexDest));
                    if (doc.RootElement.TryGetProperty("objects", out var objects))
                    {
                        foreach (var obj in objects.EnumerateObject())
                        {
                            if (obj.Value.ValueKind != System.Text.Json.JsonValueKind.Object) continue;
                            var hash = obj.Value.TryGetProperty("hash", out var h) ? h.GetString() : null;
                            var size = obj.Value.TryGetProperty("size", out var sz) && sz.TryGetInt64(out var s) ? s : 0;
                            if (string.IsNullOrEmpty(hash) || hash.Length < 2) continue;
                            var dest = System.IO.Path.Combine(path.Assets, "objects", hash[..2], hash);
                            if (File.Exists(dest)) continue;
                            items.Add(new DownloadEngine.BatchItem
                            {
                                Url = "https://resources.download.minecraft.net/" + hash[..2] + "/" + hash,
                                Dest = dest, DisplayName = "assets/objects/" + hash[..2] + "/" + hash,
                                Sha1 = hash, Size = size,
                            });
                        }
                    }
                }
                catch (Exception aex)
                {
                    onLog?.Invoke("[启动] 资源索引解析失败（交给内置安装器）: " + aex.Message);
                }
            }
        }

        if (items.Count == 0) return;
        // v0.1.11：文案对齐主流启动器下载分段（「分析缺失文件」→「下载游戏文件」）
        onLog?.Invoke($"[启动] 分析缺失文件完成：待下载 {items.Count} 个文件（{threads} 线程）...");

        var prog = new Progress<DownloadEngine.BatchProgress>(p =>
        {
            byteProgress?.Report(new CmlLib.Core.ByteProgress(p.TotalBytes, p.DoneBytes));
            fileProgress?.Report(new CmlLib.Core.Installers.InstallerProgressChangedEventArgs(
                p.TotalFiles, p.DoneFiles, p.CurrentFile, CmlLib.Core.Installers.InstallerEventType.Queued));
        });
        await DownloadEngine.DownloadBatchAsync(Http, items, threads, prog,
            null, ct); // 不逐文件写日志（2800 行会刷屏）；文件名经 fileProgress 进度行显示
        onLog?.Invoke("[启动] 游戏文件下载完成。");
    }

    /// <summary>
    /// 解析服务器地址（fix6 快速进服）：支持「host」「host:port」「[IPv6]:port」；
    /// 无端口时端口返回 0（游戏用默认 25565）；host 为空时 ip 返回 null。
    /// </summary>
    public static (string? ip, int port) ParseServerAddress(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return (null, 0);
        var s = input.Trim();
        // [IPv6]:port
        if (s.StartsWith("["))
        {
            var close = s.IndexOf(']');
            if (close > 1)
            {
                var ip = s[1..close];
                var port = 0;
                if (close + 2 <= s.Length && s[close + 1] == ':')
                    int.TryParse(s[(close + 2)..], out port);
                return (string.IsNullOrWhiteSpace(ip) ? null : ip, port);
            }
            return (null, 0);
        }
        // host:port —— 仅按「恰好 1 个冒号」切分（裸 IPv6 字面量有多个冒号，不在此列）
        var colon = s.LastIndexOf(':');
        if (colon > 0 && s.Count(c => c == ':') == 1)
        {
            var host = s[..colon].Trim();
            var p = s[(colon + 1)..].Trim();
            if (int.TryParse(p, out var port) && port is > 0 and <= 65535 && host.Length > 0)
                return (host, port);
            return (null, 0); // 有冒号但端口非法 → 整体视为无效（避免把坏地址当 host 传给游戏）
        }
        // 纯主机名（无冒号）：冒号开头/结尾的残缺输入视为无效
        return s[0] == ':' || s[^1] == ':' ? (null, 0) : (s, 0);
    }

    /// <summary>
    /// 解析 JVM 自定义参数（fix8 起委托至 LaunchArgs.ParseArgs，单一事实来源）：
    /// 空白分隔；支持双引号包裹含空格的参数（PCL 行为）；引号本身会被剥除；空串返回空列表。
    /// </summary>
    public static List<string> ParseJvmArgs(string? input) => LaunchArgs.ParseArgs(input);

    /// <summary>
    /// 已安装版本 = versions 目录下的每个子文件夹（root 为空时用配置的游戏根目录）。
    /// v0.1.10：过滤装载器依赖的纯原版底座（被 inheritsFrom 引用且无所有权标记）——
    /// 修复「装一个带装载器的版本，列表却出现两个」的问题（PCL 同款隐藏规则）。
    /// </summary>
    public IReadOnlyList<string> GetInstalledVersions(string? root = null)
    {
        return GetInstalledVersionEntries(root).Select(e => e.Name).ToList();
    }

    /// <summary>v0.15.2：版本条目（分目录管理用）—— 名称 + 所在目录信息 + 尺寸 / 修改时间。</summary>
    public sealed record InstalledVersionEntry(
        string Name, string FolderName, string FolderPath, string JsonPath,
        long SizeMb, DateTime LastWrite);

    /// <summary>
    /// v0.15.2：扫描已装版本（含分目录嵌套，对齐 PCL 版本管理）——
    /// 一层 versions/{id}/{id}.json + 二层 versions/{目录}/{id}/{id}.json。
    /// 返回条目带所在目录 / 目录大小 / 最后修改时间，供版本管理页分组与信息展示。
    /// </summary>
    public IReadOnlyList<InstalledVersionEntry> GetInstalledVersionEntries(string? root = null)
    {
        var gameRoot = root ?? AppSettings.Instance.GameRoot;
        var dir = Path.Combine(gameRoot, "versions");
        if (!Directory.Exists(dir)) return Array.Empty<InstalledVersionEntry>();
        var hiddenBases = VersionInfo.GetHiddenBaseVersions(gameRoot);
        var entries = new List<InstalledVersionEntry>();

        void AddFromDir(string id, string versionDir, string folderName, string folderPath)
        {
            if (hiddenBases.Contains(id)) return;
            if (VersionSettingsStore.IsHidden(id)) return; // v0.16.11：隐藏版本（PCL 同款）不进列表
            long sizeMb;
            DateTime lastWrite;
            try
            {
                var size = new DirectoryInfo(versionDir).EnumerateFiles("*", SearchOption.AllDirectories)
                    .Sum(f => f.Length);
                sizeMb = size / (1024 * 1024);
                lastWrite = Directory.GetLastWriteTime(versionDir);
            }
            catch { sizeMb = 0; lastWrite = default; }
            entries.Add(new InstalledVersionEntry(id, folderName, folderPath,
                Path.Combine(versionDir, id + ".json"), sizeMb, lastWrite));
        }

        foreach (var d in Directory.GetDirectories(dir))
        {
            var name = Path.GetFileName(d);
            if (name == null) continue;
            if (Directory.GetFiles(d, name + ".json").Length > 0)
                AddFromDir(name, d, "", ""); // 一层结构（根目录版本）
            // 二层嵌套（分目录管理）
            foreach (var e in NestedVersionLoader.GetNestedVersionEntries(dir)
                         .Where(x => x.FolderPath == d))
            {
                var versionDir = Path.Combine(e.FolderPath, e.Id);
                AddFromDir(e.Id, versionDir, e.FolderName, e.FolderPath);
            }
        }
        return entries
            .OrderBy(e => e.FolderName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public void DeleteVersion(string versionName)
    {
        // v0.15.2：兼容分目录版本 —— 先找根目录版本目录，不存在再扫二层嵌套
        var rootDir = Path.Combine(AppSettings.Instance.GameRoot, "versions", versionName);
        string? dirToDelete = Directory.Exists(rootDir)
            ? rootDir
            : NestedVersionLoader.GetNestedVersionEntries(
                    Path.Combine(AppSettings.Instance.GameRoot, "versions"))
                .Where(e => e.Id == versionName)
                .Select(e => Path.Combine(e.FolderPath, e.Id))
                .FirstOrDefault();
        if (dirToDelete != null && Directory.Exists(dirToDelete))
            Directory.Delete(dirToDelete, true);
        VerifyStamp.Invalidate(AppSettings.Instance.GameRoot, versionName);
        // v0.1.6：版本独立设置一并清理
        VersionSettingsStore.Delete(versionName);
    }

    /// <summary>
    /// v0.1.6：给本启动器安装的版本打所有权标记（hcl.json）—— 版本列表据此显示
    /// 「由哪种启动器创建」的图标。安装前传入版本目录名快照，安装后自动找到新增的版本目录。
    /// explicitName 非空（安装后改名过）时优先使用。
    /// v0.1.10：多个新增目录时优先选 json 含 inheritsFrom 的（装载器版本）——
    /// 装载器安装会连带创建原版底座目录，此前按字母序标记会把标记错打到底座上。静默失败。
    /// </summary>
    public void MarkNewestVersionOwned(IEnumerable<string> versionDirsBefore, string? explicitName = null)
    {
        try
        {
            var versionsRoot = Path.Combine(AppSettings.Instance.GameRoot, "versions");
            if (!Directory.Exists(versionsRoot)) return;
            var before = versionDirsBefore.ToHashSet(StringComparer.OrdinalIgnoreCase);
            var candidates = Directory.GetDirectories(versionsRoot).Select(Path.GetFileName)
                .Where(n => n != null && !before.Contains(n))
                .Cast<string>()
                .ToList();
            string? target = explicitName != null && Directory.Exists(Path.Combine(versionsRoot, explicitName))
                ? explicitName
                // 装载器版本：安装器拷贝的 version.json 含 inheritsFrom
                : candidates.FirstOrDefault(c => VersionInfo.JsonHasInheritsFrom(
                        Path.Combine(versionsRoot, c, c + ".json")))
                    ?? candidates.FirstOrDefault();
            if (target != null) VersionInfo.WriteOwnedMarker(Path.Combine(versionsRoot, target));
        }
        catch { /* 仅影响图标 */ }
    }

    /// <summary>把版本目录内的 json/jar 文件名与 json 中的 id 字段改为新版本名。</summary>
    private static void PatchVersionFiles(string versionDir, string oldName, string newName)
    {
        foreach (var f in Directory.GetFiles(versionDir))
        {
            var name = Path.GetFileName(f);
            if (name == oldName + ".json")
                File.Move(f, Path.Combine(versionDir, newName + ".json"));
            else if (name == oldName + ".jar")
                File.Move(f, Path.Combine(versionDir, newName + ".jar"));
        }
        var jsonFile = Path.Combine(versionDir, newName + ".json");
        if (File.Exists(jsonFile))
        {
            try
            {
                var node = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(jsonFile));
                if (node != null)
                {
                    node["id"] = newName;
                    File.WriteAllText(jsonFile, node.ToJsonString(new System.Text.Json.JsonSerializerOptions
                    {
                        WriteIndented = true,
                        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
                    }));
                }
            }
            catch { /* json 结构异常时保留原样 */ }
        }
    }

    /// <summary>
    /// 清理历史版本污染的 %APPDATA%\.minecraft 空壳：旧版把版本清单缓存
    /// version_manifest_v2.json 写进了 CreateDefault() 一次性默认路径（fix3 根因修复前的残留），
    /// 部分旧版本还会把 Mojang Java 运行时下载到那里的 runtime\ 子目录（fix7 用户反馈）。
    /// 若该目录仅含这两类无用户数据的内容（见 IsPollutedAppdataShell 白名单）则整目录删除；
    /// 含任何其他文件则视为真实游戏目录，一律不动。
    /// </summary>
    public static void CleanupPollutedAppDataShell(Action<string>? log = null)
    {
        try
        {
            var appdata = Environment.GetEnvironmentVariable("APPDATA");
            if (string.IsNullOrWhiteSpace(appdata)) return;
            var shell = Path.Combine(appdata, ".minecraft");
            if (!Directory.Exists(shell)) return;

            var files = Directory.GetFiles(shell, "*", SearchOption.AllDirectories);
            var rel = files.Select(f => Path.GetRelativePath(shell, f)).ToArray();
            if (!AppSettings.IsPollutedAppdataShell(rel))
            {
                log?.Invoke("[清理] %APPDATA%\\.minecraft 含真实游戏数据（存档 / 设置等），未改动。");
                return;
            }
            Directory.Delete(shell, true);
            log?.Invoke("[清理] 已删除历史版本在 %APPDATA% 产生的 .minecraft 空壳（仅含清单缓存 / Java 运行时残留，均无用户数据）。");
        }
        catch (Exception ex)
        {
            log?.Invoke("[清理] %APPDATA% 检查失败（不影响使用）: " + ex.Message);
        }
    }

    /// <summary>重命名版本（连同隔离目录内的存档 / mods 一起改名）。</summary>
    public void RenameVersion(string oldName, string newName)
    {
        if (string.IsNullOrWhiteSpace(newName) || newName == oldName) return;
        if (newName.Any(c => Path.GetInvalidFileNameChars().Contains(c)))
            throw new ArgumentException("版本名包含非法字符。");
        var root = AppSettings.Instance.GameRoot;
        var src = Path.Combine(root, "versions", oldName);
        var dst = Path.Combine(root, "versions", newName);
        if (!Directory.Exists(src)) throw new DirectoryNotFoundException("版本不存在: " + oldName);
        if (Directory.Exists(dst)) throw new IOException("目标版本名已存在: " + newName);
        Directory.Move(src, dst);
        PatchVersionFiles(dst, oldName, newName);
        MigrateVersionMeta(oldName, newName, move: true);
        VerifyStamp.Invalidate(root, oldName);
        if (AppSettings.Instance.LastVersion == oldName)
        {
            AppSettings.Instance.LastVersion = newName;
            AppSettings.Instance.Save();
        }
    }

    /// <summary>复制版本（用于以某版本为模板创建新版本）。</summary>
    public void CopyVersion(string oldName, string newName)
    {
        if (string.IsNullOrWhiteSpace(newName) || newName == oldName) return;
        if (newName.Any(c => Path.GetInvalidFileNameChars().Contains(c)))
            throw new ArgumentException("版本名包含非法字符。");
        var root = AppSettings.Instance.GameRoot;
        var src = Path.Combine(root, "versions", oldName);
        var dst = Path.Combine(root, "versions", newName);
        if (!Directory.Exists(src)) throw new DirectoryNotFoundException("版本不存在: " + oldName);
        if (Directory.Exists(dst)) throw new IOException("目标版本名已存在: " + newName);
        Directory.CreateDirectory(dst);
        foreach (var dir in Directory.GetDirectories(src, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(dir.Replace(src, dst));
        foreach (var file in Directory.GetFiles(src, "*", SearchOption.AllDirectories))
            File.Copy(file, file.Replace(src, dst), true);
        PatchVersionFiles(dst, oldName, newName);
        MigrateVersionMeta(oldName, newName, move: false);
    }

    /// <summary>重命名 / 复制版本时迁移版本独立设置与最近启动记录（失败不影响版本操作）。</summary>
    private static void MigrateVersionMeta(string oldName, string newName, bool move)
    {
        try
        {
            var vs = VersionSettingsStore.Get(oldName);
            if (vs != null)
            {
                VersionSettingsStore.Save(newName, vs);
                if (move) VersionSettingsStore.Delete(oldName);
            }
        }
        catch { /* 设置迁移失败不影响版本改名 */ }
        if (!move) return;
        try
        {
            var recent = AppSettings.Instance.RecentVersions;
            if (recent.RemoveAll(v => v == oldName) > 0)
            {
                recent.Insert(0, newName);
                if (recent.Count > 6) recent.RemoveRange(6, recent.Count - 6);
                AppSettings.Instance.Save();
            }
        }
        catch { /* 最近启动记录迁移失败不影响版本改名 */ }
    }

    public void Dispose()
    {
        // MinecraftLauncher 在 CmlLib 4 中不实现 IDisposable，仅释放 HttpClient
        try { Http.Dispose(); } catch { }
    }
}
