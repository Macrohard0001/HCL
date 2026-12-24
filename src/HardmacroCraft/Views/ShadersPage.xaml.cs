using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using HardmacroCraft.Services;

namespace HardmacroCraft.Views;

/// <summary>
/// v0.1.13 光影包下载页（PCL 同款独立页，Modrinth shader 分类）：
/// - 进入页面默认显示推荐内容（按下载量排序的热门光影包，PCL 式）；
/// - 目标版本下拉框决定安装目录（版本隔离时 versions/&lt;版本&gt;/shaderpacks，否则根 shaderpacks）；
/// - 下载经任务中心登记（含速度与当前文件，任务卡片 / 详情页展示）；
/// - 底部状态为容器内旋转加载指示器 + 文本（不再放进度条）。
/// </summary>
public partial class ShadersPage : Page
{
    /// <summary>v0.15.0：当前页结果（PCL 式翻页，只展示当前页）。</summary>
    private List<ModrinthService.SearchHit> _pageHits = new();
    private int _page = 1;
    private int _totalHits;
    private bool _busy;
    private bool _recommendLoaded; // 推荐内容只在首次进入时拉取一次

    public ShadersPage()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            RefreshVersions();
            if (!_recommendLoaded)
            {
                _recommendLoaded = true;
                // 默认推荐内容：空关键词 + 下载量排序（PCL 式推荐列表）
                _ = SearchCoreAsync(reset: true, indexOverride: "downloads", recommend: true);
            }
        };
    }

    private string SortIndex => "downloads"; // 光影包页固定按下载量推荐（PCL 推荐同款口径）

    private void RefreshVersions()
    {
        var versions = App.LauncherService.GetInstalledVersions();
        CmbVersion.ItemsSource = versions;
        if (versions.Count > 0)
            CmbVersion.SelectedItem = versions.Contains(AppSettings.Instance.LastVersion)
                ? AppSettings.Instance.LastVersion : versions[^1];
    }

    private string TargetDir()
    {
        var version = CmbVersion.SelectedItem as string;
        var isolation = VersionSettingsStore.EffectiveIsolation(
            version, AppSettings.Instance.VersionIsolation);
        return ModTargetDir.Resolve(AppSettings.Instance.GameRoot, version, "shader", isolation);
    }

    private void Log(string s)
    {
        // v0.15.0：底部常驻提示行移除（PCL 式）—— 状态文本只在有话要说时短暂出现
        Dispatcher.Invoke(() =>
        {
            TxtStatus.Text = s;
            TxtStatus.Visibility = string.IsNullOrEmpty(s) ? Visibility.Collapsed : Visibility.Visible;
        });
    }

    private void SetBusy(bool on, bool isPaging = false)
    {
        Dispatcher.Invoke(() =>
        {
            _busy = on;
            // v0.15.0：加载指示器页面居中（与 Mod 页同款过渡层）
            PnlSearching.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            if (on) TxtSearching.Text = isPaging ? S("S.Mod.LoadingMore") : S("S.Mod.Searching");
            BtnSearch.IsEnabled = !on;
            LstResults.IsEnabled = !on;
        });
    }

    /// <summary>读语言键的统一小助手（缺省空串，与 ModsPage 同款）。</summary>
    private static string S(string key) => App.Current?.TryFindResource(key) as string ?? "";

    private async void TxtQuery_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) await SearchAsync();
    }

    private async void BtnSearch_Click(object sender, RoutedEventArgs e) => await SearchAsync();

    private void Pager_Go(int page) => _ = SearchCoreAsync(gotoPage: page);

    private async void CmbVersion_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded) return;
        var v = CmbVersion.SelectedItem as string;
        if (!string.IsNullOrEmpty(v) && AppSettings.Instance.LastVersion != v)
        {
            AppSettings.Instance.LastVersion = v;
            try { AppSettings.Instance.Save(); } catch { }
        }
    }

    private async Task SearchAsync() => await SearchCoreAsync(reset: true);

    private async Task SearchCoreAsync(bool reset = false, int? gotoPage = null, string? indexOverride = null, bool recommend = false)
    {
        if (_busy) return;
        try
        {
            _busy = true;
            SetBusy(true, isPaging: gotoPage is not null && gotoPage != 1);
            var page = Math.Max(1, gotoPage ?? 1);
            var index = indexOverride ?? SortIndex;
            Log(recommend
                ? App.Current.TryFindResource("S.Sh.LoadingRecommend") as string ?? "正在获取推荐光影包..."
                : App.Current.TryFindResource("S.Sh.Searching") as string ?? "正在搜索...");
            var offset = PclPager.OffsetOf(page, PclPager.SearchPageSize);
            var (hits, total) = await App.Modrinth.SearchAsync(
                TxtQuery.Text ?? "", "shader", index, offset);
            _page = page;
            _totalHits = total;
            _pageHits = hits.ToList();

            LstResults.ItemsSource = _pageHits.Select(h => new
            {
                h.Title,
                h.Description,
                IconUrl = string.IsNullOrEmpty(h.IconUrl) ? null : h.IconUrl,
                AuthorText = string.IsNullOrEmpty(h.Author) ? "" : "@" + h.Author,
                Badges = ModsPage.BuildBadges(h),
                Hit = h,
            }).ToList();

            PnlEmpty.Visibility = _pageHits.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (_pageHits.Count == 0)
                TxtEmpty.Text = string.Format(
                    App.Current.TryFindResource("S.Mod.NoResults") as string ?? "没有找到与 {0} 相关的结果。",
                    TxtQuery.Text ?? "");

            UpdatePager();
        }
        catch (Exception ex)
        {
            Log(string.Format(
                App.Current.TryFindResource("S.Sh.SearchFail") as string ?? "搜索失败: {0}",
                ex.Message));
        }
        finally
        {
            SetBusy(false);
        }
    }

    /// <summary>v0.15.0：PCL 式翻页条（总页数 > 1 时显示）。</summary>
    private void UpdatePager()
    {
        var totalPages = PclPager.TotalPages(_totalHits, PclPager.SearchPageSize);
        if (totalPages <= 1)
        {
            PnlPager.Visibility = Visibility.Collapsed;
            TxtTotal.Text = _totalHits > 0 ? string.Format(S("S.Pg.Total"), _totalHits) : "";
            return;
        }
        PnlPager.Visibility = Visibility.Visible;
        PagerBar.Build(PnlPager, PclPager.BuildButtons(_page, totalPages), Pager_Go);
        TxtTotal.Text = string.Format(S("S.Pg.PageOf"), _page, totalPages) + " · " + string.Format(S("S.Pg.Total"), _totalHits);
    }

    // ---------- 安装：下载主文件到目标版本的 shaderpacks 目录 ----------
    private async void BtnInstall_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        if ((sender as FrameworkElement)?.DataContext is not { } tag) return;
        var hit = tag.GetType().GetProperty("Hit")!.GetValue(tag) as ModrinthService.SearchHit;
        if (hit == null) return;
        await InstallAsync(hit);
    }

    private async Task InstallAsync(ModrinthService.SearchHit hit)
    {
        var dir = TargetDir();
        Directory.CreateDirectory(dir);
        SetBusy(true);
        // 任务与令牌提到 try 外：catch 分支需要引用它们写终态
        var task = DownloadTaskService.Instance.StartCancellable(
            string.Format(App.Current.TryFindResource("S.Sh.TaskTitle") as string ?? "光影包下载：{0}", hit.Title), "");
        var dlCt = DownloadTaskService.Instance.TokenFor(task);
        try
        {
            Log($"{App.Current.TryFindResource("S.Sh.Fetching") as string ?? "获取版本列表"}: {hit.Title}...");
            var versions = await App.Modrinth.GetVersionsAsync(hit.Slug);
            // 光影包本体基本与游戏版本解耦：优先主文件最新的 release
            var primary = versions
                .OrderByDescending(v => v.VersionType == "release")
                .ThenByDescending(v => v.DatePublished)
                .FirstOrDefault(v => v.Files.FirstOrDefault(f => f.Primary != null) != null)
                ?? versions.FirstOrDefault()
                ?? throw new Exception(App.Current.TryFindResource("S.Sh.NoVersion") as string ?? "该光影包没有可下载的版本。");
            var file = primary.Files.FirstOrDefault(f => f.Primary != null)
                ?? primary.Files.FirstOrDefault()
                ?? throw new Exception(App.Current.TryFindResource("S.Sh.NoVersion") as string ?? "该版本没有可下载的文件。");

            var dest = SafeFileName.Combine(dir, file.Filename);
            if (File.Exists(dest))
            {
                Log(((App.Current.TryFindResource("S.Sh.AlreadyExists") as string) ?? "已存在（跳过下载）") + ": " + file.Filename);
                DownloadTaskService.Instance.Complete(task, file.Filename);
                return;
            }

            task.Detail = file.Filename;
            task.TotalBytes = file.Size;

            long done = 0;
            var meter = new SpeedMeter();
            var progress = new Progress<long>(delta => Dispatcher.Invoke(() =>
            {
                done += delta;
                var speed = meter.Observe(done);
                task.SetProgress(file.Size > 0 ? done * 100.0 / file.Size : -1,
                    file.Filename, speed, done, file.Size);
                Log($"{file.Filename} · {SpeedMeter.FormatBytes(done)}/{SpeedMeter.FormatBytes(file.Size)} · {SpeedMeter.FormatSpeed(speed)}");
            }));

            Log($"{App.Current.TryFindResource("S.Sh.Downloading") as string ?? "下载"} {file.Filename} → {dir}");
            await App.Modrinth.DownloadAsync(file.Url, dest, progress, dlCt, file.Size, file.Sha1);
            DownloadTaskService.Instance.Complete(task, file.Filename);
            Log(((App.Current.TryFindResource("S.Sh.InstallDone") as string) ?? "下载完成") + ": " + dest);
        }
        catch (OperationCanceledException) when (dlCt.IsCancellationRequested)
        {
            DownloadTaskService.Instance.Cancel(task, "已取消");
            Log(App.Current.TryFindResource("S.Sh.Canceled") as string ?? "下载已取消。");
        }
        catch (Exception ex)
        {
            DownloadTaskService.Instance.Fail(task, ex.Message);
            Log((App.Current.TryFindResource("S.Sh.InstallFail") as string ?? "安装失败: ") + ex.Message);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void BtnOpenDir_Click(object sender, RoutedEventArgs e)
    {
        var dir = TargetDir();
        Directory.CreateDirectory(dir);
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", dir)
            {
                UseShellExecute = true,
            });
        }
        catch { /* Linux 调试环境无 explorer 时忽略 */ }
    }

    // ---------- 详情页（PCL 式：单击结果行进入，返回按钮回列表，与 ModsPage 同款） ----------

    private ModrinthService.SearchHit? _detailHit;
    private string _detailUrl = "";

    /// <summary>单击结果行 → 详情页（安装按钮点击不触发，与 ModsPage 同款判定）。</summary>
    private void LstResults_PreviewMouseUp(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject d &&
            (FindAncestor<System.Windows.Controls.Button>(d) != null ||
             FindAncestor<System.Windows.Controls.CheckBox>(d) != null)) return;
        if (_busy) return;
        var item = LstResults.SelectedItem;
        var hit = item?.GetType().GetProperty("Hit")?.GetValue(item) as ModrinthService.SearchHit;
        if (hit != null) _ = OpenDetailAsync(hit);
    }

    private static T? FindAncestor<T>(DependencyObject d) where T : DependencyObject
    {
        while (d != null && d is not T) d = System.Windows.Media.VisualTreeHelper.GetParent(d);
        return d as T;
    }

    private async Task OpenDetailAsync(ModrinthService.SearchHit hit)
    {
        _detailHit = hit;
        PnlEmpty.Visibility = Visibility.Collapsed;
        PnlDetail.Visibility = Visibility.Visible;
        ImgDetailIcon.Visibility = Visibility.Collapsed;
        IcoDetailFallback.Visibility = Visibility.Visible;
        TxtDetailTitle.Text = hit.Title;
        TxtDetailAuthor.Text = string.IsNullOrEmpty(hit.Author) ? "" : "@" + hit.Author;
        TxtDetailBadges.Text = string.Join("  ·  ", ModsPage.BuildBadges(hit));
        TxtDetailBody.Text = S("S.Mod.DetailLoading");
        _detailUrl = $"https://modrinth.com/project/{hit.Slug}";
        try
        {
            var detail = await App.Modrinth.GetProjectAsync(
                string.IsNullOrEmpty(hit.Slug) ? hit.ProjectId : hit.Slug);
            if (!ReferenceEquals(_detailHit, hit)) return; // 用户已切换到别的详情
            TxtDetailTitle.Text = detail.Title;
            TxtDetailAuthor.Text = string.IsNullOrEmpty(detail.Author) ? "" : "@" + detail.Author;
            TxtDetailBody.Text = string.IsNullOrWhiteSpace(detail.Body)
                ? S("S.Mod.DetailNoDesc") : detail.Body;
            if (!string.IsNullOrEmpty(detail.IconUrl))
            {
                // 图标加载失败只隐藏图标，不再吞掉整次详情（与 ModsPage 同款）
                try
                {
                    var bmp = new System.Windows.Media.Imaging.BitmapImage();
                    bmp.BeginInit();
                    bmp.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                    bmp.UriSource = new Uri(detail.IconUrl);
                    bmp.EndInit();
                    bmp.Freeze();
                    ImgDetailIcon.Source = bmp;
                    ImgDetailIcon.Visibility = Visibility.Visible;
                    IcoDetailFallback.Visibility = Visibility.Collapsed;
                }
                catch { }
            }
            if (!string.IsNullOrEmpty(detail.WebUrl)) _detailUrl = detail.WebUrl;
        }
        catch (Exception ex)
        {
            if (ReferenceEquals(_detailHit, hit))
                TxtDetailBody.Text = S("S.Mod.DetailFail") + ex.Message;
        }
    }

    private void BtnDetailBack_Click(object sender, RoutedEventArgs e)
    {
        _detailHit = null;
        PnlDetail.Visibility = Visibility.Collapsed;
        if (_pageHits.Count == 0) PnlEmpty.Visibility = Visibility.Visible;
    }

    private void BtnDetailOpenWeb_Click(object sender, RoutedEventArgs e)
    {
        if (_detailUrl.Length == 0) return;
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(_detailUrl) { UseShellExecute = true }); }
        catch (Exception ex) { Log("打开网页失败: " + ex.Message); }
    }
}
