using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Media;
using CmlLib.Core.Auth;
using HardmacroCraft.Services;
using Wpf.Ui.Controls;

namespace HardmacroCraft.Views;

/// <summary>
/// PCL 式装载器选择弹窗：点击版本行的「安装」按钮后弹出，
/// 选择加载器（原版 / Forge / NeoForge / Fabric / Quilt / Legacy Fabric / LiteLoader）与版本后安装。
/// fix3：安装过程显示详细进度（文件数 / 字节 / 速度）、支持取消与后台安装
/// （后台 = 关闭弹窗任务继续，进度在任务中心可见），窗口关闭不再导致
/// 任务中心永远显示"安装中"。
/// </summary>
public partial class LoaderPickerWindow : FluentWindow
{
    /// <summary>装载器选项行。</summary>
    public record LoaderRow(
        string Id, string Name, string Desc, ImageSource Icon,
        bool Recommended = false, bool Legacy = false)
    {
        public System.Windows.Visibility RecommendedVisibility
            => Recommended ? Visibility.Visible : Visibility.Collapsed;
        public System.Windows.Visibility LegacyVisibility
            => Legacy ? Visibility.Visible : Visibility.Collapsed;
    }

    private readonly string _mcVersion;
    private readonly List<LoaderRow> _rows;
    private readonly Dictionary<string, ImageSource> _icons;
    private bool _installing;
    private bool _backgrounded;   // 后台模式：窗口关闭，任务继续，UI 回调只更新任务中心
    private CancellationTokenSource? _cts;
    private DownloadTaskService.TaskItem? _centerTask;
    // v0.1.11：PCL 式默认版本名 —— 选加载器 / 加载器版本时自动预填（用户改过后不再覆盖）
    private bool _nameEdited;
    private bool _updatingName;

    /// <summary>按当前加载器选择刷新默认版本名（用户手动改过则跳过）。</summary>
    private void UpdateDefaultName()
    {
        if (_nameEdited || _installing) return;
        var row = Selected;
        if (row == null) return;
        var loaderVersion = SelectedLoaderVersion;
        if (loaderVersion == FindRes("S.Dl.LoaderLatest")) loaderVersion = null;
        var name = VersionNaming.DefaultName(_mcVersion, row.Id, loaderVersion);
        if (string.IsNullOrEmpty(name) || TxtVersionName.Text == name) return;
        _updatingName = true;
        TxtVersionName.Text = name;
        _updatingName = false;
    }

    /// <summary>v0.15.1：当前加载器已拉取的版本列表（降序，第一个 = 最新），供推荐备注用。</summary>
    private string[] _loaderVersions = Array.Empty<string>();

    /// <summary>
    /// v0.1.14：加载器版本兼容说明（随加载器 / 版本选择实时刷新）——
    /// 显示该 MC 版本所需的 Java 大版本与可用范围（PCL 安装页同款信息位），
    /// 用户装错 Java 的「启动即崩」在安装前就能看到。
    /// v0.15.1：同时备注当前游戏版本支持的加载器版本范围与推荐版本（PCL 下拉框旁的
    /// 推荐信息位）——「推荐 最新版」= 列表第一个（最新），「最早支持」= 列表最后一个。
    /// </summary>
    private void UpdateCompatHint()
    {
        if (TxtLoaderCompat == null) return;
        var row = Selected;
        if (row == null) { TxtLoaderCompat.Text = ""; return; }
        try
        {
            var min = JavaManager.RequiredJavaMajorByName(_mcVersion);
            var max = Math.Max(min, JavaManager.MaxSupportedJavaMajor(_mcVersion));
            var javaText = min >= max
                ? string.Format(FindRes("S.Dl.CompatJavaOnly") ?? "需要 Java {0}", min)
                : string.Format(FindRes("S.Dl.CompatJavaRange") ?? "需要 Java {0}+，可使用 Java {0}–{1}", min, max);
            var recommend = "";
            if (row.Id != "vanilla" && _loaderVersions.Length > 0)
            {
                // 「最新版」= 列表第一项（推荐）；最早支持 = 列表最后一项
                recommend = string.Format(
                    FindRes("S.Dl.CompatRecommend") ?? "，推荐 {0}（最早 {1}）",
                    _loaderVersions[0], _loaderVersions[^1]);
            }
            TxtLoaderCompat.Text = string.Format(
                FindRes("S.Dl.CompatLine") ?? "{0} · 仅适用于 Minecraft {1} · {2}",
                row.Name + recommend, _mcVersion, javaText);
        }
        catch { TxtLoaderCompat.Text = ""; }
    }

    public LoaderPickerWindow(string mcVersion)
    {
        InitializeComponent();
        FluentDialog.ApplyMetroChrome(this);
        // v0.1.11：用户手动改过版本名后不再自动预填；程序赋值不触发 _nameEdited
        TxtVersionName.TextChanged += (_, _) =>
        {
            if (!_updatingName) _nameEdited = TxtVersionName.Text.Length > 0;
        };
        // v0.1.11：切换加载器版本时同步刷新默认版本名（PCL 同款）
        CmbLoaderVersion.SelectionChanged += (_, _) => { UpdateDefaultName(); UpdateCompatHint(); };
        _mcVersion = mcVersion;
        // fix7：Esc 关闭窗口（PCL 同款）
        PreviewKeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Escape) Close(); };
        Title = (FindResource("S.Dl.LoaderTitleText") as string ?? "选择加载器") + " - " + mcVersion;
        TxtTitle.Text = string.Format(FindResource("S.Dl.LoaderTitle") as string ?? "选择加载器 - {0}", mcVersion);

        // pack URI 图标在弹窗中也走应用资源，无须重新加载
        _icons = new Dictionary<string, ImageSource>
        {
            ["vanilla"] = LoadIcon("/Assets/grass.jpg"),
            ["forge"] = LoadIcon("/Assets/Anvil.jpg"),
            ["neoforge"] = LoadIcon("/Assets/NeoForge.jpg"),
            ["fabric"] = LoadIcon("/Assets/Fabric.jpg"),
            ["quilt"] = LoadIcon("/Assets/Quilt.jpg"),
            ["legacyfabric"] = LoadIcon("/Assets/Fabric.jpg"),
            ["liteloader"] = LoadIcon("/Assets/Anvil.jpg"),
            ["forbric"] = LoadIcon("/Assets/Fabric.jpg"),
        };

        _rows = new List<LoaderRow>
        {
            new("vanilla", FindRes("S.Dl.LoaderVanilla"), FindRes("S.Dl.LoaderVanillaDesc"), _icons["vanilla"], Recommended: true),
            new("forge", "Forge", FindRes("S.Dl.LoaderForgeDesc"), _icons["forge"]),
            new("neoforge", "NeoForge", FindRes("S.Dl.LoaderNeoDesc"), _icons["neoforge"]),
            new("fabric", "Fabric", FindRes("S.Dl.LoaderFabricDesc"), _icons["fabric"]),
            new("quilt", "Quilt", FindRes("S.Dl.LoaderQuiltDesc"), _icons["quilt"]),
            new("legacyfabric", "Legacy Fabric", FindRes("S.Dl.LoaderLegacyDesc"), _icons["legacyfabric"], Legacy: true),
            new("liteloader", "LiteLoader", FindRes("S.Dl.LoaderLiteDesc"), _icons["liteloader"], Legacy: true),
            // fix5：Forbric（混合加载器：同一实例同时跑 Fabric / Forge / NeoForge 模组）
            new("forbric", "Forbric", FindRes("S.Dl.LoaderForbricDesc"), _icons["forbric"]),
        };
        LstLoaders.ItemsSource = _rows;
        LstLoaders.SelectedIndex = 0;

        // 标题栏 X 关闭：安装中不终止任务，转为后台安装（任务中心可见），
        // 避免"关窗后任务仍占着安装锁，再次启动报 Already installing"的老问题。
        Closing += (_, _) =>
        {
            if (_installing && !_backgrounded) _backgrounded = true;
        };
    }

    private static System.Windows.Media.Imaging.BitmapImage LoadIcon(string path)
        => new(new Uri("pack://application:,,," + path));
    private string FindRes(string key) => FindResource(key) as string ?? key;

    private LoaderRow? Selected => LstLoaders.SelectedItem as LoaderRow;

    /// <summary>v0.1.11：切换加载器版本时同步刷新默认版本名（PCL 同款）。</summary>
    private string? SelectedLoaderVersion
        => (CmbLoaderVersion.SelectedItem as System.Windows.Controls.ComboBoxItem)?.Content as string
           ?? CmbLoaderVersion.SelectedItem as string;

    // ---------- 加载器版本 ----------
    private async void LstLoaders_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (_installing) return;
        var row = Selected;
        if (row == null) return;
        // 先清掉上一个加载器的版本列表与兼容说明（避免默认版本名 / 推荐版本串到新加载器）
        _loaderVersions = Array.Empty<string>();
        CmbLoaderVersion.ItemsSource = null;
        CmbLoaderVersion.Items.Clear();
        BtnInstall.IsEnabled = true;
        UpdateDefaultName(); // v0.1.11：切加载器时同步预填默认版本名（原版 = MC 版本号）
        UpdateCompatHint();  // v0.1.14：兼容说明随加载器切换刷新

        // 原版不需要加载器版本；Forbric 走独立安装器（无镜像版本列表）
        CmbLoaderVersion.IsEnabled = row.Id is not ("vanilla" or "forbric");
        if (row.Id == "vanilla")
        {
            TxtStatus.Text = "";
            return;
        }
        if (row.Id == "forbric")
        {
            // Forbric 0.3.1 目前仅支持 Minecraft 26.2
            var ok = _mcVersion == "26.2";
            BtnInstall.IsEnabled = ok;
            BtnInstall.Visibility = Visibility.Visible;
            BtnBackground.Visibility = Visibility.Collapsed;
            BtnCancel.Visibility = Visibility.Collapsed;
            PbInstall.Visibility = Visibility.Collapsed;
            TxtStatus.Text = ok
                ? FindRes("S.Dl.ForbricHint")
                : string.Format(FindRes("S.Dl.ForbricOnly26"), _mcVersion);
            return;
        }

        TxtStatus.Text = FindRes("S.Dl.LoaderFetching");
        BtnInstall.IsEnabled = false;
        try
        {
            var vers = row.Id switch
            {
                "forge" => await App.LauncherService.ForgeVersionsAsync(_mcVersion),
                "neoforge" => await App.LauncherService.NeoForgeVersionsAsync(_mcVersion),
                "fabric" => await App.LauncherService.FabricLoadersAsync(_mcVersion),
                "quilt" => await App.LauncherService.QuiltLoadersAsync(_mcVersion),
                "legacyfabric" => await App.LauncherService.LegacyFabricLoadersAsync(_mcVersion),
                "liteloader" => await App.LauncherService.LiteLoaderVersionsAsync(_mcVersion),
                "forbric" => Array.Empty<string>(),
                _ => Array.Empty<string>(),
            };
            if (vers.Length == 0)
            {
                _loaderVersions = Array.Empty<string>();
                TxtStatus.Text = string.Format(FindRes("S.Dl.LoaderNone"), row.Name, _mcVersion);
                return;
            }
            _loaderVersions = vers;
            // v0.15.1：每个加载器版本带备注（tooltip）—— 最新 = 推荐，最老 = 最早支持（PCL 同款信息位）
            var tipLatest = FindRes("S.Dl.LoaderTipLatest");
            var tipOldest = FindRes("S.Dl.LoaderTipOldest");
            var items = new List<object>
            {
                new System.Windows.Controls.ComboBoxItem
                {
                    Content = FindRes("S.Dl.LoaderLatest"),
                    ToolTip = string.Format(tipLatest, vers[0]),
                },
            };
            for (var i = 0; i < vers.Length; i++)
            {
                items.Add(new System.Windows.Controls.ComboBoxItem
                {
                    Content = vers[i],
                    ToolTip = i == vers.Length - 1 ? tipOldest : null,
                });
            }
            CmbLoaderVersion.ItemsSource = items;
            CmbLoaderVersion.SelectedIndex = 0;
            TxtStatus.Text = string.Format(FindRes("S.Dl.LoaderFetched"), vers.Length);
            BtnInstall.IsEnabled = true;
            UpdateDefaultName();
        }
        catch (Exception ex)
        {
            // 版本列表拉取失败：仍允许尝试安装（默认最新），给出提示
            TxtStatus.Text = FindRes("S.Dl.LoaderFetchFail") + ex.Message;
            _loaderVersions = Array.Empty<string>();
            CmbLoaderVersion.ItemsSource = new[] { FindRes("S.Dl.LoaderLatest") };
            CmbLoaderVersion.SelectedIndex = 0;
            // Forge / NeoForge 必须指定版本，拉不到列表就不能盲装；其余可默认最新
            BtnInstall.IsEnabled = row.Id is "forge" or "neoforge" ? false : true;
        }
    }

    // ---------- 安装（fix3：详细进度 + 取消 + 后台） ----------
    private async void BtnInstall_Click(object sender, RoutedEventArgs e)
    {
        var row = Selected;
        if (row == null || _installing) return;
        if (CmbLoaderVersion.IsEnabled && SelectedLoaderVersion == null) return;

        _installing = true;
        _cts = new CancellationTokenSource();
        var versionsBefore = new HashSet<string>(App.LauncherService.GetInstalledVersions()); // fix5：自定义版本名用
        BtnInstall.IsEnabled = false;
        BtnInstall.Visibility = Visibility.Collapsed;
        BtnBackground.Visibility = Visibility.Visible;
        BtnCancel.Visibility = Visibility.Visible;
        PbInstall.Visibility = Visibility.Visible;
        PbInstall.IsIndeterminate = false;
        PbInstall.Value = 0;
        TxtStatus.Text = string.Format(FindRes("S.Dl.LoaderInstalling"), row.Name, _mcVersion);

        var loaderVersion = SelectedLoaderVersion;
        if (loaderVersion == FindRes("S.Dl.LoaderLatest")) loaderVersion = null;

        _centerTask = DownloadTaskService.Instance.StartCancellableKeyed(
            $"loader-install:{row.Id}:{_mcVersion}",
            $"安装 {row.Name} {_mcVersion}" + (loaderVersion != null ? " (" + loaderVersion + ")" : ""),
            FindRes("S.Task.CheckingFiles"));
        // fix7：统一使用任务中心任务的取消源 —— 窗口取消按钮与任务中心「取消」等效
        _cts = null;
        var ct = DownloadTaskService.Instance.TokenFor(_centerTask);
        var meter = new SpeedMeter();

        // v0.15.2：失败重试（PCL 同款「重试」）—— 无 UI 后台重跑安装流程（窗口可能已关），
        // 复用同 Key 任务：失败态任务已不活跃，StartCancellableKeyed 会建新任务并重置状态
        var installKey = $"loader-install:{row.Id}:{_mcVersion}";
        var installTitle = $"安装 {row.Name} {_mcVersion}" + (loaderVersion != null ? " (" + loaderVersion + ")" : "");
        var versionsBeforeRetry = versionsBefore;
        var rowRetry = row;
        var loaderVersionRetry = loaderVersion;
        _centerTask.RetryAction = () =>
        {
            _ = Task.Run(() => RunHeadlessRetryAsync(rowRetry, loaderVersionRetry, installKey, installTitle, versionsBeforeRetry));
        };

        // 详细进度（fix3）：文件数百分比 + 字节 / 速度；后台模式只更新任务中心
        // v0.15.1：进度同时写入任务的 SpeedBps / CurrentFile / 字节数 —— 此前安装链路只走
        // Update()（只更新百分比与 Detail），任务中心卡片与详情页的「下载速度」「正在下载」
        // 两行对游戏 / 装载器安装永远空白；文案对齐 PCL（「正在下载文件（x/y）：名称」）。
        var fileProgress = new Progress<CmlLib.Core.Installers.InstallerProgressChangedEventArgs>(p =>
            Dispatcher.Invoke(() =>
            {
                var pct = p.TotalTasks > 0 ? p.ProgressedTasks * 100.0 / p.TotalTasks : -1;
                var text = $"正在下载文件（{p.ProgressedTasks}/{p.TotalTasks}）：{p.Name}";
                if (pct >= 0)
                {
                    PbInstall.IsIndeterminate = false;
                    PbInstall.Value = pct;
                }
                if (!_backgrounded) TxtStatus.Text = text;
                DownloadTaskService.Instance.Update(_centerTask, Math.Max(pct, 0), text);
                _centerTask.SetProgress(Math.Max(pct, 0), p.Name);
            }));
        var byteProgress = new Progress<CmlLib.Core.ByteProgress>(p =>
            Dispatcher.Invoke(() =>
            {
                // v0.15.2：速度恒计 —— 此前 TotalBytes<=0（聚合器未汇总出总量 / 阶段 2
                // 多文件聚合）时直接 return，详情页「下载速度」整段安装几乎全程空白
                var speed = meter.Observe(p.ProgressedBytes);
                if (p.TotalBytes <= 0)
                {
                    var spdText = SpeedMeter.FormatSpeed(speed);
                    if (!_backgrounded) TxtStatus.Text = spdText;
                    DownloadTaskService.Instance.Update(_centerTask, -1, spdText);
                    _centerTask.SetProgress(-1, null, speed, p.ProgressedBytes, p.TotalBytes);
                    return;
                }
                var pct = p.ProgressedBytes * 100.0 / p.TotalBytes;
                var eta = SpeedMeter.FormatEta(p.TotalBytes - p.ProgressedBytes, speed);
                var text = $"{SpeedMeter.FormatBytes(p.ProgressedBytes)} / {SpeedMeter.FormatBytes(p.TotalBytes)}"
                           + $" · {SpeedMeter.FormatSpeed(speed)}"
                           + (eta.Length > 0 ? " · " + eta : "");
                if (pct > 0)
                {
                    PbInstall.IsIndeterminate = false;
                    PbInstall.Value = pct;
                }
                if (!_backgrounded) TxtStatus.Text = text;
                DownloadTaskService.Instance.Update(_centerTask, pct, text);
                _centerTask.SetProgress(pct, null, speed, p.ProgressedBytes, p.TotalBytes);
            }));

        try
        {
            // v0.1.10：安装阶段文案对齐 PCL 的分段提示
            _centerTask.AppendLog($"开始安装 {row.Name} {_mcVersion}" +
                (loaderVersion != null ? "（装载器版本 " + loaderVersion + "）" : ""));
            _centerTask.AppendLog("阶段 1/2：下载装载器安装器并运行处理链...");
            switch (row.Id)
            {
                case "vanilla":
                    await App.LauncherService.InstallAsync(_mcVersion, fileProgress, byteProgress, ct);
                    break;
                case "forge":
                    await App.LauncherService.ForgeInstallAsync(_mcVersion, loaderVersion!, fileProgress, byteProgress, ct);
                    break;
                case "neoforge":
                    // v0.1.5：NeoForge 安装也接上详细进度（此前只有任务级状态）
                    await App.LauncherService.NeoForgeInstallAsync(_mcVersion, loaderVersion!, fileProgress, byteProgress, ct);
                    break;
                case "fabric":
                    await App.LauncherService.FabricInstallAsync(_mcVersion, loaderVersion, ct);
                    break;
                case "quilt":
                    await App.LauncherService.QuiltInstallAsync(_mcVersion, loaderVersion, ct);
                    break;
                case "legacyfabric":
                    await App.LauncherService.LegacyFabricInstallAsync(_mcVersion, loaderVersion, ct);
                    break;
                case "liteloader":
                    await App.LauncherService.LiteLoaderInstallAsync(_mcVersion, loaderVersion, ct);
                    break;
                case "forbric":
                    await InstallForbricAsync(ct);
                    break;
            }

            // v0.1.9（对齐 PCL 的下载行为）：装载器装好后立刻把该版本的全部游戏文件
            // （原版主 jar / libraries / assets）下载到位 —— 此前只有原版直装会下载，
            // Forge / Fabric 等要等首次启动才补全，用户装完点启动还要等一次大下载。
            if (row.Id is not ("vanilla" or "forbric"))
            {
                var installedId = App.LauncherService.GetInstalledVersions()
                    .FirstOrDefault(v => !versionsBefore.Contains(v));
                if (installedId != null)
                {
                    _centerTask.AppendLog("阶段 2/2：下载游戏必要文件（主文件 / 支持库 / 资源文件，装完即可直接启动）...");
                    if (!_backgrounded)
                        TxtStatus.Text = FindRes("S.Dl.GameFiles");
                    DownloadTaskService.Instance.Update(_centerTask, 0, FindRes("S.Dl.GameFiles"));
                    await App.LauncherService.InstallAsync(installedId, fileProgress, byteProgress, ct);
                }
            }

            // fix5：自定义版本名称（PCL 同款）——安装成功后重命名新增的版本目录
            var customName = TxtVersionName.Text?.Trim();
            if (row.Id != "forbric" && !string.IsNullOrEmpty(customName))
            {
                var newId = App.LauncherService.GetInstalledVersions()
                    .FirstOrDefault(v => !versionsBefore.Contains(v));
                if (newId != null && newId != customName)
                {
                    App.LauncherService.RenameVersion(newId, customName);
                    if (!_backgrounded)
                        TxtStatus.Text = string.Format(FindRes("S.Dl.VersionNameDone"), newId, customName);
                }
            }

            // v0.1.6：本启动器安装的版本写入所有权标记 → 版本列表/首页下拉框据此显示来源图标
            App.LauncherService.MarkNewestVersionOwned(versionsBefore,
                row.Id != "forbric" && !string.IsNullOrEmpty(customName) ? customName : null);
            DownloadTaskService.Instance.Complete(_centerTask!, FindRes("S.Dl.LoaderDone"));
            _centerTask = null;
            if (_backgrounded) return; // 后台模式：任务中心已标记完成，窗口已关，无事可做
            TxtStatus.Text = string.Format(FindRes("S.Dl.LoaderDone2"), row.Name, _mcVersion);
            PbInstall.IsIndeterminate = false;
            PbInstall.Value = 100;
            await Task.Delay(700);
            DialogResult = true;
            Close();
        }
        catch (OperationCanceledException)
        {
            DownloadTaskService.Instance.Cancel(_centerTask!, FindRes("S.Dl.Canceled"));
            _centerTask = null;
            if (_backgrounded) return;
            PbInstall.Visibility = Visibility.Collapsed;
            TxtStatus.Text = FindRes("S.Dl.Canceled");
            RestoreIdleUi();
        }
        catch (Exception ex)
        {
            Services.BootLogger.Error($"装载器安装失败 {row.Name} {_mcVersion}: " + Services.BootLogger.Format(ex));
            DownloadTaskService.Instance.Fail(_centerTask!, "安装失败: " + ex.Message);
            _centerTask = null;
            if (_backgrounded) return;
            PbInstall.Visibility = Visibility.Collapsed;
            TxtStatus.Text = FindRes("S.Dl.LoaderFail") + ex.Message;
            RestoreIdleUi();
        }
        finally
        {
            _installing = false;
            _cts?.Dispose();
            _cts = null;
        }
    }

    // ---------- Forbric（fix5）：下载官方安装器并拉起，装好后版本列表出现 26.2-forbric ----------
    private const string ForbricVersion = "0.3.1-beta2";

    /// <summary>
    /// v0.15.2：任务失败后的无 UI 重试（PCL 同款「重试」）—— 不开窗口、不弹完成对话框，
    /// 直接重跑安装 + 阶段 2 游戏文件下载，全程只更新任务中心；失败后仍带 RetryAction。
    /// </summary>
    private async Task RunHeadlessRetryAsync(LoaderRow row, string? loaderVersion,
        string key, string title, HashSet<string> versionsBefore)
    {
        var task = DownloadTaskService.Instance.StartCancellableKeyed(key, title, FindRes("S.Task.CheckingFiles"));
        var ct = DownloadTaskService.Instance.TokenFor(task);
        var meter = new SpeedMeter();
        var fileProgress = new Progress<CmlLib.Core.Installers.InstallerProgressChangedEventArgs>(p =>
        {
            var pct = p.TotalTasks > 0 ? p.ProgressedTasks * 100.0 / p.TotalTasks : -1;
            DownloadTaskService.Instance.Update(task, Math.Max(pct, 0),
                $"正在下载文件（{p.ProgressedTasks}/{p.TotalTasks}）：{p.Name}");
            task.SetProgress(Math.Max(pct, 0), p.Name);
        });
        var byteProgress = new Progress<CmlLib.Core.ByteProgress>(p =>
        {
            var speed = meter.Observe(p.ProgressedBytes);
            var pct = p.TotalBytes > 0 ? p.ProgressedBytes * 100.0 / p.TotalBytes : -1;
            DownloadTaskService.Instance.Update(task, pct,
                p.TotalBytes > 0
                    ? $"{SpeedMeter.FormatBytes(p.ProgressedBytes)} / {SpeedMeter.FormatBytes(p.TotalBytes)} · {SpeedMeter.FormatSpeed(speed)}"
                    : SpeedMeter.FormatSpeed(speed));
            task.SetProgress(pct, null, speed, p.ProgressedBytes, p.TotalBytes);
        });
        try
        {
            task.AppendLog("阶段 1/2：下载装载器安装器并运行处理链...");
            switch (row.Id)
            {
                case "vanilla":
                    await App.LauncherService.InstallAsync(_mcVersion, fileProgress, byteProgress, ct);
                    break;
                case "forge":
                    await App.LauncherService.ForgeInstallAsync(_mcVersion, loaderVersion!, fileProgress, byteProgress, ct);
                    break;
                case "neoforge":
                    await App.LauncherService.NeoForgeInstallAsync(_mcVersion, loaderVersion!, fileProgress, byteProgress, ct);
                    break;
                case "fabric":
                    await App.LauncherService.FabricInstallAsync(_mcVersion, loaderVersion, ct);
                    break;
                case "quilt":
                    await App.LauncherService.QuiltInstallAsync(_mcVersion, loaderVersion, ct);
                    break;
                case "legacyfabric":
                    await App.LauncherService.LegacyFabricInstallAsync(_mcVersion, loaderVersion, ct);
                    break;
                case "liteloader":
                    await App.LauncherService.LiteLoaderInstallAsync(_mcVersion, loaderVersion, ct);
                    break;
                default:
                    throw new InvalidOperationException("该装载器类型不支持任务中心重试，请在下载页重新安装");
            }

            if (row.Id is not ("vanilla" or "forbric"))
            {
                var installedId = App.LauncherService.GetInstalledVersions()
                    .FirstOrDefault(v => !versionsBefore.Contains(v));
                if (installedId != null)
                {
                    task.AppendLog("阶段 2/2：下载游戏必要文件（主文件 / 支持库 / 资源文件，装完即可直接启动）...");
                    DownloadTaskService.Instance.Update(task, 0, FindRes("S.Dl.GameFiles"));
                    await App.LauncherService.InstallAsync(installedId, fileProgress, byteProgress, ct);
                }
            }

            App.LauncherService.MarkNewestVersionOwned(versionsBefore, null);
            DownloadTaskService.Instance.Complete(task, FindRes("S.Dl.LoaderDone"));
            Services.MemoryManager.OptimizeAfterHeavyOp();
        }
        catch (OperationCanceledException)
        {
            DownloadTaskService.Instance.Cancel(task, FindRes("S.Dl.Canceled"));
        }
        catch (Exception ex)
        {
            Services.BootLogger.Error($"装载器重试失败 {row.Name} {_mcVersion}: " + Services.BootLogger.Format(ex));
            DownloadTaskService.Instance.Fail(task, "安装失败: " + ex.Message);
            task.RetryAction = () =>
                _ = Task.Run(() => RunHeadlessRetryAsync(row, loaderVersion, key, title, versionsBefore));
        }
    }

    private async Task InstallForbricAsync(CancellationToken ct)
    {
        TxtStatus.Text = FindRes("S.Dl.ForbricDownloading");
        PbInstall.IsIndeterminate = true;
        var dir = Path.Combine(AppSettings.Instance.GameRoot, "forbric");
        Directory.CreateDirectory(dir);
        var jarPath = Path.Combine(dir, $"forbric-kernel-installer-{ForbricVersion}.jar");
        var batPath = Path.Combine(dir, "Forbric-Installer.bat");
        var github = $"https://github.com/Ray-T-r/Minecraft-Forbric-mod-loader/releases/download/v{ForbricVersion}";
        // 直连 + 镜像前缀兑底（GitHub 直连在国内不稳定）
        string[] prefixes = { "", "https://gh-proxy.com/", "https://ghproxy.net/" };
        await DownloadForbricFileAsync(jarPath, $"{github}/forbric-kernel-installer-{ForbricVersion}.jar", prefixes, ct);
        await DownloadForbricFileAsync(batPath, $"{github}/Forbric-Installer.bat", prefixes, ct);
        PbInstall.IsIndeterminate = false;
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(batPath)
        {
            UseShellExecute = true,
            WorkingDirectory = dir,
        });
    }

    private static async Task DownloadForbricFileAsync(string dest, string url, string[] prefixes, CancellationToken ct)
    {
        if (File.Exists(dest) && new FileInfo(dest).Length > 0) return;
        Exception? last = null;
        foreach (var prefix in prefixes)
        {
            try
            {
                using var resp = await App.LauncherService.Http.GetAsync(prefix + url,
                    HttpCompletionOption.ResponseHeadersRead, ct);
                resp.EnsureSuccessStatusCode();
                await using var src = await resp.Content.ReadAsStreamAsync(ct);
                await using var fs = new FileStream(dest, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true);
                await src.CopyToAsync(fs, ct);
                return;
            }
            catch (Exception ex)
            {
                last = ex;
                try { File.Delete(dest); } catch { }
            }
        }
        throw new Exception(url + " → " + last?.Message);
    }

    /// <summary>安装结束（失败 / 取消）后恢复可再次安装的界面状态。</summary>
    private void RestoreIdleUi()
    {
        BtnInstall.Visibility = Visibility.Visible;
        BtnInstall.IsEnabled = true;
        BtnBackground.Visibility = Visibility.Collapsed;
        BtnCancel.Visibility = Visibility.Collapsed;
        PbInstall.Value = 0;
    }

    // ---------- 取消 ----------
    private void BtnCancel_Click(object sender, RoutedEventArgs e)
    {
        if (!_installing) return;
        _centerTask?.RequestCancel(); // fix7：统一走任务中心取消源（_cts 已并入任务）
        try { _cts?.Cancel(); } catch { }
        TxtStatus.Text = FindRes("S.Dl.Canceling");
        BtnCancel.IsEnabled = false;
    }

    // ---------- 后台安装（fix3）：关窗任务继续，任务中心看进度 ----------
    private void BtnBackground_Click(object sender, RoutedEventArgs e)
    {
        if (!_installing) return;
        _backgrounded = true;
        DialogResult = null;
        Close();
    }

    private void BtnClose_Click(object sender, RoutedEventArgs e)
    {
        if (_installing)
        {
            // 安装中点「关闭」= 转后台（任务继续，不弹确认）
            _backgrounded = true;
        }
        DialogResult = _installing ? null : false;
        Close();
    }
}
