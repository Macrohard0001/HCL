using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using HardmacroCraft.Services;
using Microsoft.Web.WebView2.Core;

namespace HardmacroCraft.Views.Tools;

/// <summary>
/// v0.16.7：种子地图工具（独立窗口版，自 ToolsPage 迁移）。
/// v0.16.21：对齐 wkd.gg 世界探索器 —— 三维度 / Y 层滑条 / 结构开关（可行性过滤）/
/// 出生点标记 / 定位最近结构 / 导出 PNG 水印；史莱姆区块保留（仅主世界）。
/// </summary>
public partial class SeedMapTool : UserControl
{
    private const int ChunkPx = 4;                 // 史莱姆模式底图每区块像素
    private const uint SlimeColor = 0xFF3CA84C;    // BGRA：史莱姆绿
    private const uint BaseColor = 0xFF2A2A2A;     // BGRA：底格深灰
    private const uint FarmColor = 0xFFFFB900;     // BGRA：最佳挂机点高亮（黄）
    private const double ZoomMin = 1.0, ZoomMax = 16.0;
    private const int SpawnMarkerColor = unchecked((int)0xFF20E0FF);

    private long _seed;
    private int _seedRadius = 40;
    private bool[,] _seedMap = new bool[0, 0];
    private int _farmX = int.MinValue, _farmZ, _farmSize;
    private bool _panning;
    private Point _dragStart;
    private System.Windows.Vector _transStart;
    // 生物群系模式状态
    private bool _biomeMode = true;
    private int _dim = CubiomesEngine.DimOverworld;
    private int _biomeRadiusBlocks;   // 方块半径
    private int[]? _biomeGrid;        // scale=4 生物群系网格（光标零成本查询）
    private int _biomeHalf;           // biome 网格半径
    private int _biomeY = 64;
    private (int X, int Z)? _spawn;   // 出生点（方块坐标）
    private (int X, int Z)? _findHit; // 最近结构定位结果（方块坐标）
    private string _findName = "";
    private long _lastRenderSeed = long.MinValue; // v0.16.22：定位结果跟随种子
    private bool _skipViewReset;                  // v0.16.22：定位聚焦时保留用户视图
    // v0.20.8：小窗 / 沉浸模式与设置面板状态
    private bool _mini, _immersive, _applyingSeedSettings;
    private double _savedW, _savedH;
    private Window? Win => Window.GetWindow(this);

    public SeedMapTool()
    {
        InitializeComponent();
        // v0.20.8：回显种子地图设置（网页版语言 / 默认进网页模式）
        _applyingSeedSettings = true;
        CmbWebLang.SelectedIndex = AppSettings.Instance.SeedWebLang switch
        {
            "zh" => 1,
            "en" => 2,
            _ => 0,
        };
        ChkWebDefault.IsChecked = AppSettings.Instance.SeedWebDefault;
        _applyingSeedSettings = false;
        TxtSeed.KeyDown += TxtSeed_KeyDown;
        Loaded += (_, _) =>
        {
            RefreshStructurePanel();
            // v0.20.6：打开工具即默认网页版；v0.20.8 起可在设置里关闭默认进入
            if (_webDefaultTried) return;
            _webDefaultTried = true;
            if (!AppSettings.Instance.SeedWebDefault) return;
            SeedMapHost.Visibility = Visibility.Visible;
            _ = EnterWebExplorerAsync(userInitiated: false);
        };
        ChkSpawn.Visibility = Visibility.Collapsed; // 生成后才显示（无地图时无意义）
        SidePanel.Visibility = Visibility.Collapsed;
    }

    /// <summary>v0.20.8：种子框回车直接生成（对齐探索器输入习惯）。</summary>
    private void TxtSeed_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            BtnGenerate_Click(this, new RoutedEventArgs());
            e.Handled = true;
        }
    }

    // ---------- v0.20.8：小窗 / 沉浸模式 ----------

    /// <summary>小窗模式：收起模式行 / 图例 / 侧栏，窗口缩到 680×540 挂机；再点还原。</summary>
    private void BtnMini_Click(object sender, RoutedEventArgs e)
    {
        var win = Win;
        if (win is null) return;
        if (_immersive) ToggleImmersive(); // 互斥：先进沉浸则先退出
        _mini = !_mini;
        if (_mini)
        {
            _savedW = win.ActualWidth; _savedH = win.ActualHeight;
            win.Width = 680; win.Height = 540;
        }
        else
        {
            if (_savedW > 0) win.Width = _savedW;
            if (_savedH > 0) win.Height = _savedH;
        }
        ApplyChrome();
    }

    /// <summary>沉浸模式：只留地图（含标题栏以下全部收起，边距归零）；再点退出。</summary>
    private void BtnImmersive_Click(object sender, RoutedEventArgs e) => ToggleImmersive();

    private void ToggleImmersive()
    {
        _immersive = !_immersive;
        if (_immersive && _mini) { _mini = false; if (_savedW > 0 && Win is { } w2) { w2.Width = _savedW; w2.Height = _savedH; } }
        ApplyChrome();
    }

    /// <summary>按当前模式状态重算各区域可见性（与 Mode_Changed / 网页切换共用）。</summary>
    private void ApplyChrome()
    {
        RootGrid.Margin = _immersive ? new Thickness(0) : new Thickness(16, 10, 16, 8);
        TopBar.Visibility = _immersive ? Visibility.Collapsed : Visibility.Visible;
        ModeBar.Visibility = _immersive ? Visibility.Collapsed : Visibility.Visible;
        BottomBar.Visibility = _immersive ? Visibility.Collapsed : Visibility.Visible;
        var hostVisible = SeedMapHost.Visibility == Visibility.Visible;
        SidePanel.Visibility = !_immersive && !_mini && hostVisible ? Visibility.Visible : Visibility.Collapsed;
        BtnMini.Visibility = BtnImmersive.Visibility = hostVisible ? Visibility.Visible : Visibility.Collapsed;
    }

    // ---------- v0.20.8：种子地图设置（网页版语言 / 默认模式） ----------

    private void BtnSettings_Click(object sender, RoutedEventArgs e)
    {
        // v0.20.10：悬浮按钮与顶栏按钮共用 —— 弹窗跟随鼠标位置（两种模式下都能正确定位）
        SeedSettingsPopup.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
        SeedSettingsPopup.IsOpen = !SeedSettingsPopup.IsOpen;
    }

    private void CmbWebLang_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_applyingSeedSettings || CmbWebLang.SelectedItem is not ComboBoxItem it || it.Tag is not string lang) return;
        AppSettings.Instance.SeedWebLang = lang;
        AppSettings.Instance.Save();
        ApplyWebLang();
    }

    private void ChkWebDefault_Changed(object sender, RoutedEventArgs e)
    {
        if (_applyingSeedSettings) return;
        AppSettings.Instance.SeedWebDefault = ChkWebDefault.IsChecked == true;
        AppSettings.Instance.Save();
    }

    /// <summary>v0.20.10：网页模式 = 撑满窗口（工具栏全部收起、边距归零），
    /// 地图右上角只留悬浮「设置」与「返回原生地图」两个按钮。</summary>
    private void SetWebChrome(bool web)
    {
        var hide = web ? Visibility.Collapsed : Visibility.Visible;
        TopBar.Visibility = hide;
        ModeBar.Visibility = hide;
        BottomBar.Visibility = hide;
        RootGrid.Margin = web ? new Thickness(0) : new Thickness(16, 10, 16, 8);
        PnlWebOverlay.Visibility = web ? Visibility.Visible : Visibility.Collapsed;
        if (!web) ApplyChrome(); // 回原生模式时按小窗 / 沉浸状态恢复
    }

    /// <summary>网页版语言应用：ExecuteScriptAsync 对任意已加载文档生效（在线原站 / 镜像页均可）；
    /// 仅跳过自研内置页（本身就是中文）。关闭汉化时清掉注入定时器恢复英文。</summary>
    private void ApplyWebLang()
    {
        if (WvExplorer.CoreWebView2 is null || IsLocalExplorerPage()) return;
        var lang = AppSettings.Instance.SeedWebLang;
        _ = lang == "zh"
            ? WvExplorer.CoreWebView2.ExecuteScriptAsync(WebLangScript)
            : WvExplorer.CoreWebView2.ExecuteScriptAsync(
                "if(window.__hmLangTimer){clearInterval(window.__hmLangTimer);window.__hmLangTimer=0;}");
    }

    /// <summary>
    /// 汉化注入脚本：按"整词精确匹配"替换文本节点（UI 菜单 / 群系 / 结构名约 110 条），
    /// 定时器兜底处理地图上动态生成的标签；切回跟随站点时清掉定时器。
    /// </summary>
    private static string WebLangScript
    {
        get
        {
            var dict = new Dictionary<string, string>
            {
                // 顶栏 / 菜单
                ["Overworld"] = "主世界", ["Nether"] = "下界", ["The End"] = "末地",
                ["Soon"] = "即将上线", ["Host seed"] = "托管种子", ["Affiliate"] = "推广",
                ["Biomes"] = "群系", ["Structures"] = "结构", ["Loot"] = "战利品",
                ["Find"] = "查找", ["Pins"] = "图钉", ["Display"] = "显示",
                ["Go to"] = "前往", ["Slime Base"] = "史莱姆基地", ["blocks"] = "方块",
                ["Getting 3D ready"] = "正在准备 3D",
                ["This happens once. The map keeps working meanwhile."] = "仅首次需要，地图同时可正常使用。",
                // 群系（常见）
                ["Grove"] = "雪林", ["Birch Forest"] = "白桦森林", ["Old Growth Birch Forest"] = "原始白桦森林",
                ["Forest"] = "森林", ["Flower Forest"] = "繁花森林", ["Dark Forest"] = "黑森林",
                ["Plains"] = "平原", ["Sunflower Plains"] = "向日葵平原", ["Desert"] = "沙漠",
                ["Savanna"] = "热带草原", ["Savanna Plateau"] = "热带草原高原", ["Jungle"] = "丛林",
                ["Bamboo Jungle"] = "竹林", ["Sparse Jungle"] = "稀疏丛林", ["Taiga"] = "针叶林",
                ["Snowy Taiga"] = "积雪针叶林", ["Snowy Plains"] = "雪原", ["Ice Spikes"] = "冰刺之地",
                ["Swamp"] = "沼泽", ["Mangrove Swamp"] = "红树林沼泽", ["Badlands"] = "恶地",
                ["Wooded Badlands"] = "疏林恶地", ["Eroded Badlands"] = "风蚀恶地", ["Cherry Grove"] = "樱花林地",
                ["Meadow"] = "草甸", ["Lush Caves"] = "繁茂洞穴", ["Dripstone Caves"] = "溶洞",
                ["Deep Dark"] = "深暗之域", ["Windswept Hills"] = "风袭丘陵", ["Windswept Forest"] = "风袭森林",
                ["Windswept Gravelly Hills"] = "风袭砾石丘陵", ["Stony Shore"] = "石岸", ["Beach"] = "海滩",
                ["Snowy Beach"] = "积雪海滩", ["River"] = "河流", ["Frozen River"] = "冻河",
                ["Ocean"] = "海洋", ["Warm Ocean"] = "温水海洋", ["Lukewarm Ocean"] = "温和海洋",
                ["Cold Ocean"] = "冷水海洋", ["Frozen Ocean"] = "冻洋", ["Deep Ocean"] = "深海",
                ["Mushroom Fields"] = "蘑菇岛", ["Snowy Slopes"] = "雪坡", ["Frozen Peaks"] = "冰封山峰",
                ["Stony Peaks"] = "裸岩山峰", ["Jagged Peaks"] = "尖峭山峰",
                ["Old Growth Pine Taiga"] = "原始松木针叶林", ["Old Growth Spruce Taiga"] = "原始云杉针叶林",
                // 结构
                ["Village"] = "村庄", ["Pillager Outpost"] = "掠夺者前哨站", ["Desert Pyramid"] = "沙漠神殿",
                ["Jungle Temple"] = "丛林神庙", ["Witch Hut"] = "女巫小屋", ["Igloo"] = "雪屋",
                ["Ocean Monument"] = "海底神殿", ["Woodland Mansion"] = "林地府邸", ["Ruined Portal"] = "废弃传送门",
                ["Ancient City"] = "远古城市", ["Trail Ruins"] = "古迹废墟", ["Trial Chamber"] = "试炼密室",
                ["Stronghold"] = "要塞", ["Mineshaft"] = "废弃矿井", ["Nether Fortress"] = "下界要塞",
                ["Bastion Remnant"] = "堡垒遗迹", ["Nether Fossil"] = "下界化石", ["End City"] = "末地城",
            };
            var json = System.Text.Json.JsonSerializer.Serialize(dict);
            return
                "(() => {" +
                "const dict = " + json + ";" +
                "if(window.__hmLangTimer){clearInterval(window.__hmLangTimer);window.__hmLangTimer=0;}" +
                "const walk=(root)=>{const w=document.createTreeWalker(root,NodeFilter.SHOW_TEXT);" +
                "let n;while((n=w.nextNode())){const t=n.nodeValue;if(!t)continue;const k=t.trim();" +
                "const v=dict[k];if(v){n.nodeValue=t.replace(k,v);}}};"
                 +
                "const run=()=>{try{walk(document.body);}catch(e){}};" +
                "run();window.__hmLangTimer=setInterval(run,1200);" +
                "})();";
        }
    }

    private HmStructures.Entry[] CurrentStructures => _dim switch
    {
        CubiomesEngine.DimNether => HmStructures.Nether,
        CubiomesEngine.DimEnd => HmStructures.End,
        _ => HmStructures.Overworld,
    };

    // ---------- 模式 / 维度 / 覆盖层 ----------

    /// <summary>世界探索器模式切换：生物群系显示维度 + 侧栏；史莱姆仅主世界。</summary>
    private void Mode_Changed(object sender, RoutedEventArgs e)
    {
        if (TxtLegend is null) return; // XAML 初始化期间触发
        _biomeMode = RbBiome.IsChecked == true;
        var dimVisible = _biomeMode ? Visibility.Visible : Visibility.Collapsed;
        LblDimension.Visibility = dimVisible;
        RbOver.Visibility = dimVisible;
        RbNether.Visibility = dimVisible;
        RbEnd.Visibility = dimVisible;
        SidePanel.Visibility = SeedMapHost.Visibility == Visibility.Visible ? Visibility.Visible : Visibility.Collapsed;
        if (_mini || _immersive) ApplyChrome(); // v0.20.8：小窗 / 沉浸模式下保持折叠
        TxtLegend.Text = (string?)(_biomeMode
            ? TryFindResource("S.Tool.BiomeLegend")
            : TryFindResource("S.Tool.SeedLegend")) ?? "";
        if (SeedMapHost.Visibility == Visibility.Visible && _seed != 0)
            BtnGenerate_Click(this, new RoutedEventArgs());
    }

    /// <summary>维度切换：重建结构开关面板 + 重新渲染。</summary>
    private void Dim_Changed(object sender, RoutedEventArgs e)
    {
        if (TxtLegend is null) return;
        _dim = RbNether.IsChecked == true ? CubiomesEngine.DimNether
            : RbEnd.IsChecked == true ? CubiomesEngine.DimEnd
            : CubiomesEngine.DimOverworld;
        SldY.Maximum = _dim == CubiomesEngine.DimNether ? 127 : 320;
        SldY.Minimum = _dim == CubiomesEngine.DimOverworld ? -64 : 0;
        if (SldY.Value > SldY.Maximum || SldY.Value < SldY.Minimum) SldY.Value = _dim switch
        {
            CubiomesEngine.DimNether => 64,
            CubiomesEngine.DimEnd => 0,
            _ => 64,
        };
        RefreshStructurePanel();
        if (SeedMapHost.Visibility == Visibility.Visible && _seed != 0)
            BtnGenerate_Click(this, new RoutedEventArgs());
    }

    private void SldY_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (TxtY is null) return;
        TxtY.Text = ((int)SldY.Value).ToString(CultureInfo.InvariantCulture);
        _biomeY = (int)SldY.Value;
        // 拖动中防抖：停 260ms 后才重渲染，避免每格重算
        if (SeedMapHost.Visibility == Visibility.Visible && _biomeMode && _seed != 0 && e.NewValue != e.OldValue)
            DebounceY();
    }

    private bool _yDebouncing;
    private async void DebounceY()
    {
        if (_yDebouncing) return;
        _yDebouncing = true;
        var target = (int)SldY.Value;
        try { await Task.Delay(260); } catch { }
        _yDebouncing = false;
        if (SeedMapHost.Visibility == Visibility.Visible && _biomeMode && _seed != 0 &&
            (int)SldY.Value == target)
            BtnGenerate_Click(this, new RoutedEventArgs());
    }

    private void Overlay_Changed(object sender, RoutedEventArgs e)
    {
        if (SeedMapHost.Visibility == Visibility.Visible && _biomeMode && _seed != 0)
            BtnGenerate_Click(this, new RoutedEventArgs());
    }

    /// <summary>结构开关面板：按当前维度列出全部结构（勾选 = 叠加标记）。</summary>
    private void RefreshStructurePanel()
    {
        if (PnlStructures is null) return;
        PnlStructures.Children.Clear();
        foreach (var s in CurrentStructures)
        {
            var cb = new CheckBox
            {
                Content = s.Name,
                Margin = new Thickness(0, 2, 0, 2),
                IsChecked = true,
                Tag = s,
            };
            cb.Checked += (_, _) => Overlay_Changed(cb, new RoutedEventArgs());
            cb.Unchecked += (_, _) => Overlay_Changed(cb, new RoutedEventArgs());
            PnlStructures.Children.Add(cb);
        }
        // 「定位最近」下拉同步刷新
        if (CbFindType is not null)
        {
            CbFindType.Items.Clear();
            foreach (var s in CurrentStructures) CbFindType.Items.Add(s.Name);
            if (CbFindType.Items.Count > 0) CbFindType.SelectedIndex = 0;
        }
    }

    private HmStructures.Entry[] CheckedStructures =>
        PnlStructures.Children.OfType<CheckBox>()
            .Where(c => c.IsChecked == true && c.Tag is HmStructures.Entry)
            .Select(c => (HmStructures.Entry)c.Tag!).ToArray();

    // ---------- 随机 / 生成 ----------

    private void BtnRandom_Click(object sender, RoutedEventArgs e)
    {
        var buf = new byte[8];
        System.Security.Cryptography.RandomNumberGenerator.Fill(buf);
        var seed = BitConverter.ToInt64(buf, 0);
        TxtSeed.Text = seed.ToString(NumberFormatInfo.InvariantInfo);
        BtnGenerate_Click(sender, e);
    }

    private void BtnGenerate_Click(object sender, RoutedEventArgs e)
    {
        // v0.16.23：种子框直接支持粘贴 wkd.gg 世界探索器分享链接 ——
        // 识别即导入 seed / 版本 / 维度 / Y 层（本地化世界探索器的链接互通）
        if (TryImportWkdLink(TxtSeed.Text)) return;

        if (!long.TryParse(TxtSeed.Text.Trim(), NumberFormatInfo.InvariantInfo, out var seed))
        {
            TxtStatus.Text = (string?)TryFindResource("S.Tool.InvalidSeed") ?? "种子无效";
            SeedMapHost.Visibility = Visibility.Collapsed;
            SidePanel.Visibility = Visibility.Collapsed;
            return;
        }
        if (!int.TryParse(TxtRange.Text.Trim(), out var radius) || radius is < 5 or > 64)
            radius = 40; // 缺省半径 40 区块（±320 格）

        _seed = seed;
        _seedRadius = radius;

        // v0.16.22：换种子才算"全新生成"——此时清除定位结果；同种子重渲染
        //（Y 滑条 / 维度 / 覆盖层开关）保留定位准星（此前每次重渲染都会把
        // 定位结果抹掉，准星闪一下就消失）
        if (seed != _lastRenderSeed)
        {
            ClearFind();
            _highlightBiome = null; // 群系布局随种子变化，高亮失效
        }
        _lastRenderSeed = seed;

        if (_biomeMode)
        {
            ApplyVersionYRange(SelectedVersion());
            RenderBiomeMapAsync(seed, radius);
            return;
        }
        RenderSlimeMap(seed, radius);
    }

    /// <summary>当前选中的 MC 版本字符串。</summary>
    private string SelectedVersion() =>
        ((ComboBoxItem)(CbVersion.SelectedItem ?? CbVersion.Items[0])).Tag as string ?? "1.21";

    // ---------- wkd.gg 世界探索器链接互通（v0.16.23） ----------

    /// <summary>
    /// 尝试把输入识别为 wkd.gg 分享链接并导入；返回 true 表示输入是链接（已处理，
    /// 不再按数字种子解析）。链接版本超出 cubiomes 支持范围时导入 seed 但提示手动选版本。
    /// </summary>
    private bool TryImportWkdLink(string? text)
    {
        var link = WkdShareLink.TryParse(text ?? "");
        if (link is not { } wkd) return false;

        TxtSeed.Text = wkd.Seed.ToString(NumberFormatInfo.InvariantInfo);
        _seed = wkd.Seed; // 先行赋值：维度切换触发的重渲染用对的种子
        // 维度（wkd.gg 与 cubiomes 同语义：0 主世界 / −1 下界 / 1 末地）
        (RbOver.IsChecked, RbNether.IsChecked, RbEnd.IsChecked) = wkd.Dimension switch
        {
            CubiomesEngine.DimNether => (false, true, false),
            CubiomesEngine.DimEnd => (false, false, true),
            _ => (true, false, false),
        };
        var importedY = Math.Clamp(wkd.Y, -64, 320);
        if (SldY.Minimum <= importedY && importedY <= SldY.Maximum) SldY.Value = importedY;

        // 版本：列表里有就直接选上并渲染；没有（如 wkd.gg 的 26.x / 未收录）→ 只导入种子
        var match = CbVersion.Items.OfType<ComboBoxItem>()
            .FirstOrDefault(it => Equals(it.Tag as string, wkd.Version));
        if (match is null)
        {
            _seed = 0; // 阻止后续误渲染
            TxtStatus.Text = string.Format(
                (string?)TryFindResource("S.Tool.WkdVersionUnsupported") ??
                "链接版本 {0} 超出本地 cubiomes 引擎支持范围（1.8.9–1.21.4），已导入种子——请手动选择支持的版本后重新生成。",
                wkd.Version);
            return true;
        }
        CbVersion.SelectedItem = match;
        BtnGenerate_Click(this, new RoutedEventArgs()); // 导入完成即渲染（状态由渲染流程接管）
        return true;
    }

    /// <summary>生成 wkd.gg 分享链接并复制到剪贴板（对齐世界探索器的分享格式）。</summary>
    private void BtnWkdShare_Click(object sender, RoutedEventArgs e)
    {
        if (_biomeMode && _seed == 0)
        {
            TxtStatus.Text = (string?)TryFindResource("S.Tool.SeedFirst") ?? "请先生成种子地图。";
            return;
        }
        try
        {
            var version = _biomeMode ? SelectedVersion() : "";
            var url = _biomeMode
                ? WkdShareLink.Build(_seed, version, _dim, _biomeY)
                : WkdShareLink.Build(_seed, "1.21", CubiomesEngine.DimOverworld, 64);
            Clipboard.SetText(url);
            TxtStatus.Text = (string?)TryFindResource("S.Tool.WkdCopied") ?? "已复制 wkd.gg 分享链接到剪贴板。";
        }
        catch (Exception ex)
        {
            TxtStatus.Text = ((string?)TryFindResource("S.Tool.WkdFail") ?? "生成分享链接失败：") + ex.Message;
        }
    }

    /// <summary>
    /// v0.16.22：按版本收紧 Y 滑条 —— 1.18 之前主世界没有深板岩层（0–255），
    /// 负 Y 层在这些版本无意义（此前滑条一律 -64~320，老版本渲染结果误导人）。
    /// </summary>
    private void ApplyVersionYRange(string versionString)
    {
        if (_dim != CubiomesEngine.DimOverworld) return;
        var ok = System.Version.TryParse(versionString, out var ver);
        if (ok && ver! >= new Version(1, 18))
        {
            SldY.Minimum = -64; SldY.Maximum = 320;
        }
        else
        {
            SldY.Minimum = 0; SldY.Maximum = 255;
        }
        if (SldY.Value > SldY.Maximum) SldY.Value = 64;
        if (SldY.Value < SldY.Minimum) SldY.Value = 0;
    }

    // ---------- 史莱姆模式（v0.16.7 原逻辑保留） ----------

    private void RenderSlimeMap(long seed, int radiusChunk)
    {
        var size = radiusChunk * 2 + 1;
        _seedMap = SlimeChunkFinder.Map(seed, -radiusChunk, radiusChunk, -radiusChunk, radiusChunk, out var slimeCount);

        var bmp = new WriteableBitmap(size * ChunkPx, size * ChunkPx, 96, 96, PixelFormats.Bgra32, null);
        var stride = size * ChunkPx * 4;
        var pixels = new uint[size * ChunkPx * size * ChunkPx];
        for (var cz = 0; cz < size; cz++)
            for (var cx = 0; cx < size; cx++)
            {
                var color = _seedMap[cz, cx] ? SlimeColor : BaseColor;
                for (var py = 0; py < ChunkPx; py++)
                {
                    var rowBase = ((cz * ChunkPx) + py) * stride / 4 + cx * ChunkPx;
                    for (var px = 0; px < ChunkPx; px++)
                        pixels[rowBase + px] = color;
                }
            }
        _farmX = int.MinValue;
        if (SlimeChunkFinder.BestFarmSpot(_seedMap, -radiusChunk, -radiusChunk) is var (centerX, centerZ, spotSize))
        {
            _farmX = centerX; _farmZ = centerZ; _farmSize = spotSize;
            var half = spotSize / 2;
            for (var dz = -half; dz <= spotSize - 1 - half; dz++)
                for (var dx = -half; dx <= spotSize - 1 - half; dx++)
                {
                    var gx = (centerX + dx + radiusChunk) * ChunkPx;
                    var gz = (centerZ + dz + radiusChunk) * ChunkPx;
                    for (var py = 0; py < ChunkPx; py++)
                    {
                        var rowBase = (gz + py) * stride / 4 + gx;
                        for (var px = 0; px < ChunkPx; px++)
                            pixels[rowBase + px] = FarmColor;
                    }
                }
        }
        bmp.WritePixels(new Int32Rect(0, 0, size * ChunkPx, size * ChunkPx), pixels, stride, 0);
        SeedMapImage.Source = bmp;
        ResetView();
        SeedMapHost.Visibility = Visibility.Visible;
        SidePanel.Visibility = Visibility.Visible;

        var total = size * size;
        var statsTemplate = (string?)TryFindResource("S.Tool.Stats") ?? "史莱姆区块 {0} 个 / 共 {1} 个（{2}%）";
        var stats = string.Format(statsTemplate, slimeCount, total,
            (100.0 * slimeCount / total).ToString("0.0", CultureInfo.CurrentCulture));

        if (_farmX != int.MinValue)
        {
            var bestTemplate = (string?)TryFindResource("S.Tool.Best") ??
                "最佳挂机点：区块 ({0}, {1})，{2}×{2} 全绿连片，方块坐标 ({3}, {4})——挂机层 Y<40 有效";
            TxtStatus.Text = stats + "\n" + string.Format(bestTemplate,
                _farmX, _farmZ, _farmSize, _farmX * 16, _farmZ * 16);
        }
        else
        {
            TxtStatus.Text = stats + "\n" + ((string?)TryFindResource("S.Tool.BestNone")
                ?? "范围内没有 2×2 连片的史莱姆区块（可扩大半径再试）");
        }
    }

    // ---------- 生物群系模式（世界探索器核心） ----------

    private bool _rendering;
    private bool _renderPending; // 渲染期间又有新的渲染请求（切维度 / 拖 Y / 改结构开关）→ 结束后补渲染

    /// <summary>后台渲染数据包（cubiomes 计算结果，UI 线程只做位图填充）。</summary>
    private readonly record struct BiomeRenderData(
        int[] Grid, int W, int BiomeHalf,
        List<(int X, int Z, uint Color)> Marks, (int X, int Z)? Spawn);

    /// <summary>
    /// 生物群系渲染（v0.16.22 异步化）—— 此前整段渲染（cubiomes 网格生成 +
    /// 结构枚举）都在 UI 线程，大半径时窗口卡死数秒。现在引擎计算放后台线程，
    /// UI 线程只做位图填充；渲染期间禁用生成按钮防重入。
    /// </summary>
    private async void RenderBiomeMapAsync(long seed, int radiusChunk)
    {
        if (_rendering) { _renderPending = true; return; }
        _rendering = true;
        BtnGenerate.IsEnabled = false;
        var versionString = SelectedVersion();
        try
        {
            TxtStatus.Text = (string?)TryFindResource("S.Tool.Rendering") ?? "正在渲染…";

            // UI 值先在 UI 线程取好（CheckedStructures 访问视觉树；维度 / Y 层也一并捕获，
            // 避免后台线程读取时被 UI 改动）
            var dim = _dim;
            var biomeY = _biomeY;
            var wantSpawn = ChkSpawn.IsChecked == true && dim == CubiomesEngine.DimOverworld;
            var structures = CheckedStructures;

            var data = await Task.Run<BiomeRenderData?>(() =>
            {
                using var engine = CubiomesEngine.Create(versionString, seed, dim: dim);
                if (engine is null) return null;
                // 区块半径 → biome 坐标半径（16 块 / 4 = 4 biome 每区块）
                var biomeHalf = radiusChunk * 4;
                var w = biomeHalf * 2;
                var grid = engine.GenBiomeGrid(4, -biomeHalf, biomeY, -biomeHalf, w, w);
                // 结构标记（可行性过滤 + 勾选开关）
                var marks = new List<(int X, int Z, uint Color)>();
                var regHalf = radiusChunk / 8 + 1; // 结构区域坐标范围（区域 ≈ 8 区块，宁多勿漏）
                foreach (var s in structures)
                    foreach (var (sx, sz, _, _) in engine.FindStructures(s.Type, -regHalf, regHalf))
                        marks.Add((sx, sz, s.Color));
                (int X, int Z)? spawn = wantSpawn ? engine.Spawn() : null;
                return new BiomeRenderData(grid, w, biomeHalf, marks, spawn);
            });

            if (data is null)
            {
                TxtStatus.Text = string.Format(
                    (string?)TryFindResource("S.Tool.BiomeEngineFail") ?? "cubiomes 引擎初始化失败（版本或种子无效）：{0}",
                    versionString);
                return;
            }

            var result = data.Value;
            var (grid, w, biomeHalf, marks, spawn) =
                (result.Grid, result.W, result.BiomeHalf, result.Marks, result.Spawn);
            _biomeGrid = grid;
            _biomeHalf = biomeHalf;
            _biomeRadiusBlocks = radiusChunk * 16;
            _spawn = wantSpawn ? spawn : null;
            _marks = marks;

            // 位图与覆盖层统一重建（v0.16.23 抽出 RenderOverlays：点击高亮 /
            // 结构悬停等交互复用同一渲染管线，无需重新跑引擎）
            RenderOverlays();
            // 定位聚焦路径保留 FocusBlock 设好的视图，其余路径回到默认视图
            if (_skipViewReset) _skipViewReset = false;
            else ResetView();
            SeedMapHost.Visibility = Visibility.Visible;
            SidePanel.Visibility = Visibility.Visible;
            ChkSpawn.Visibility = _dim == CubiomesEngine.DimOverworld
                ? Visibility.Visible : Visibility.Collapsed;
            TxtStatus.Text = string.Format(
                (string?)TryFindResource("S.Tool.BiomeStats") ?? "已渲染 {0}×{1} 生物群系网格 · 检测到结构 {2} 处（圆点标记）",
                w, w, _lastStructureCount);
            if (_lastStructureCount > 0 && structures.Length > 0)
                TxtStatus.Text += " · " + string.Join("、", structures.Select(s => s.Name));

            // v0.19.0：网页探索器为默认视图（用户要求：默认网页版，失败回退本地内置原生地图）。
            // 首次生成后自动尝试进入网页模式；WebView2 不可用则静默留在原生地图（原生已在下方渲染）。
            if (!_webDefaultTried)
            {
                _webDefaultTried = true;
                _ = EnterWebExplorerAsync(userInitiated: false);
            }
        }
        catch (Exception ex)
        {
            TxtStatus.Text = string.Format(
                (string?)TryFindResource("S.Tool.BiomeEngineFail") ?? "cubiomes 引擎初始化失败（版本或种子无效）：{0}", ex.Message);
        }
        finally
        {
            _rendering = false;
            BtnGenerate.IsEnabled = true;
            if (_renderPending)
            {
                // 渲染期间被丢弃的请求（切维度 / 拖 Y / 改结构开关）在这里补渲染一次
                _renderPending = false;
                BtnGenerate_Click(this, new RoutedEventArgs());
            }
        }
    }

    private int BlockToPx(int block) => block + _biomeRadiusBlocks;

    // ---------- v0.16.23：对齐 wkd.gg 的地图交互（点击高亮 biome / 结构悬停识别） ----------

    private List<(int X, int Z, uint Color)> _marks = new(); // 结构标记缓存（悬停识别用）
    private int? _highlightBiome;                             // 点击选中的 biome id（null = 无高亮）
    private int _lastStructureCount;
    private Point _downPos;      // MouseDown 位置（区分点击与拖动）
    private bool _dragged;

    /// <summary>
    /// 从缓存的 _biomeGrid 重建位图 + 全部覆盖层（结构标记 / 出生点 / 定位准星 /
    /// biome 高亮）。UI 线程毫秒级完成，无需重跑 cubiomes 引擎。
    /// </summary>
    private void RenderOverlays()
    {
        if (_biomeGrid is null) return;
        const int BiomePx = 4;
        var w = _biomeHalf * 2;
        var bmpW = w * BiomePx;
        var bmp = new WriteableBitmap(bmpW, bmpW, 96, 96, PixelFormats.Bgra32, null);
        var stride = bmpW * 4;
        var pixels = new uint[bmpW * bmpW];
        var highlight = _highlightBiome;
        for (var bz = 0; bz < w; bz++)
            for (var bx = 0; bx < w; bx++)
            {
                var id = _biomeGrid[bz * w + bx];
                var color = BiomePalette.ColorBgra(id);
                if (highlight is { } hb && id == hb)
                    color = BlendWhite(color, 0.45); // 与 wkd.gg 一致：选中群系整体提亮
                for (var py = 0; py < BiomePx; py++)
                {
                    var rowBase = (bz * BiomePx + py) * stride / 4 + bx * BiomePx;
                    for (var px = 0; px < BiomePx; px++)
                        pixels[rowBase + px] = color;
                }
            }

        _lastStructureCount = 0;
        foreach (var (sx, sz, c) in _marks)
            DrawMarker(pixels, stride, bmpW, BlockToPx(sx), BlockToPx(sz), c, ref _lastStructureCount);
        if (_spawn is { } sp)
            DrawCross(pixels, stride, bmpW, BlockToPx(sp.X), BlockToPx(sp.Z), unchecked((uint)SpawnMarkerColor));
        if (_findHit is { } fh && _findName.Length > 0)
            DrawCross(pixels, stride, bmpW, BlockToPx(fh.X), BlockToPx(fh.Z), 0xFFFF20D0, ring: true);

        bmp.WritePixels(new Int32Rect(0, 0, bmpW, bmpW), pixels, stride, 0);
        SeedMapImage.Source = bmp;
    }

    /// <summary>BGRA 颜色与白色按 t 比例混合（提亮高亮）。</summary>
    private static uint BlendWhite(uint bgra, double t)
    {
        var r = (int)(bgra & 0xFF); var g = (int)((bgra >> 8) & 0xFF);
        var b = (int)((bgra >> 16) & 0xFF);
        int L(int c) => Math.Min(255, (int)(c + (255 - c) * t));
        return unchecked((uint)(0xFF000000 | (L(b) << 16) | (L(g) << 8) | L(r)));
    }

    /// <summary>图片像素坐标（含拖动/缩放换算）→ 图内像素，出界返回 null。</summary>
    private Point? ImagePxAt(Point hostPos)
    {
        if (SeedMapImage.Source is not BitmapSource bmp) return null;
        var px = (hostPos.X - SeedMapTranslate.X) / SeedMapScale.ScaleX;
        var py = (hostPos.Y - SeedMapTranslate.Y) / SeedMapScale.ScaleY;
        if (px < 0 || py < 0 || px >= bmp.PixelWidth || py >= bmp.PixelHeight) return null;
        return new Point(px, py);
    }

    /// <summary>悬停点附近的结构（图内 10px 容差），用于光标行显示结构名。</summary>
    private (int X, int Z, string Name)? StructureAt(Point imgPx)
    {
        (int X, int Z, string Name)? best = null;
        double bestD = 100; // 10px 平方
        foreach (var (sx, sz, color) in _marks)
        {
            var dx = BlockToPx(sx) - imgPx.X;
            var dz = BlockToPx(sz) - imgPx.Y;
            var d = dx * dx + dz * dz;
            if (d >= bestD) continue;
            bestD = d;
            // 标记颜色 → 结构名（CheckedStructures 的颜色与 CurrentStructures 一一对应）
            var name = CurrentStructures.FirstOrDefault(x => x.Color == color).Name ?? "";
            best = (sx, sz, name);
        }
        return best;
    }

    /// <summary>画 6px 外白内彩方点标记（与 v0.16.14 视觉一致）。</summary>
    private void DrawMarker(uint[] pixels, int stride, int bmpW, int px, int pz, uint color, ref int count)
    {
        px -= 3; pz -= 3;
        for (var dy = -1; dy <= 6; dy++)
            for (var dx = -1; dx <= 6; dx++)
            {
                if (dx < 0 || dx > 5 || dy < 0 || dy > 5) continue; // 1px 白边
                var edge = dx == 0 || dy == 0 || dx == 5 || dy == 5;
                var gx = px + dx; var gz = pz + dy;
                if (gx < 0 || gz < 0 || gx >= bmpW || gz >= bmpW) continue;
                pixels[gz * stride / 4 + gx] = edge ? 0xFFFFFFFFu : color;
            }
        count++;
    }

    /// <summary>画十字准星（出生点 / 定位结果）：8px 十字 + 可选光环。</summary>
    private void DrawCross(uint[] pixels, int stride, int bmpW, int px, int pz, uint color, bool ring = false)
    {
        for (var d = -5; d <= 5; d++)
        {
            SetPx(pixels, stride, bmpW, px + d, pz, color);
            SetPx(pixels, stride, bmpW, px, pz + d, color);
        }
        if (ring)
            for (var a = 0; a < 24; a++)
            {
                var ang = a * Math.PI / 12;
                SetPx(pixels, stride, bmpW,
                    px + (int)Math.Round(Math.Cos(ang) * 8),
                    pz + (int)Math.Round(Math.Sin(ang) * 8), color);
            }
    }

    private static void SetPx(uint[] pixels, int stride, int bmpW, int x, int y, uint color)
    {
        if (x < 0 || y < 0 || x >= bmpW || y >= bmpW) return;
        pixels[y * stride / 4 + x] = color;
    }

    // ---------- 定位最近结构 ----------

    private void BtnFind_Click(object sender, RoutedEventArgs e)
    {
        if (SeedMapHost.Visibility != Visibility.Visible || !_biomeMode)
        {
            TxtStatus.Text = (string?)TryFindResource("S.Tool.SeedFirst") ?? "请先生成种子地图。";
            return;
        }
        var name = CbFindType.SelectedItem as string;
        var s = CurrentStructures.FirstOrDefault(x => x.Name == name);
        if (s.Name is null)
        {
            TxtStatus.Text = (string?)TryFindResource("S.Tool.SeedFirst") ?? "请先生成种子地图。";
            return;
        }
        var versionString = SelectedVersion();
        try
        {
            using var engine = CubiomesEngine.Create(versionString, _seed, dim: _dim);
            if (engine is null) return;
            var centerReg = _biomeRadiusBlocks / 16 / 16; // 近似区域中心（区域 ≈ 16 区块）
            var hit = engine.FindNearestStructure(s.Type, centerReg, centerReg, 24);
            _findName = s.Name;
            _findHit = hit;
            if (hit is null)
            {
                TxtFindResult.Text = string.Format(
                    (string?)TryFindResource("S.Tool.FindNone") ?? "半径 768 格内未找到 {0}", s.Name);
                return;
            }
            TxtFindResult.Text = string.Format(
                (string?)TryFindResource("S.Tool.FindResult") ?? "最近 {0}：({1}, {2})（方块坐标）",
                s.Name, hit.Value.X, hit.Value.Z);
            // 视图聚焦该结构（放大 ×4 并居中），然后重画（含准星）
            // v0.16.22：标记聚焦路径 —— 重渲染时不再重置视图（此前 FocusBlock
            // 设好的缩放/居中会被渲染尾部的 ResetView 立刻抹掉，"聚焦"从未生效）
            _skipViewReset = true;
            FocusBlock(hit.Value.X, hit.Value.Z);
            BtnGenerate_Click(this, new RoutedEventArgs());
        }
        catch (Exception ex)
        {
            TxtStatus.Text = ex.Message;
        }
    }

    // ---------- v0.16.22：网页探索器（WebView2 渲染） ----------

    /// <summary>v0.20.4：在线优先 —— 内置浏览器直接连参考站点，体验与网页完全一致；
    /// v0.20.5：离线/加载失败时优先用打包进去的参考站点离线镜像（Assets/Web/Mirror），
    /// 镜像缺失才退回自研的内置 Explorer.html。</summary>
    private const string RemoteExplorerUrl = "https://wkd.gg/minecraft/world-explorer";
    private const string MirrorPageUrl = "https://hcl.mirror/minecraft/world-explorer/";

    private bool _webMode;
    private bool _usingRemoteExplorer;
    private bool _usingMirrorExplorer;
    /// <summary>v0.19.0：默认网页模式只自动尝试一次（失败后不再打扰，留在原生地图）。</summary>
    private bool _webDefaultTried;

    /// <summary>打包进去的参考站点离线镜像目录（构建期由 tools/mirror-wkd.js 生成）。</summary>
    private static string MirrorRoot => Path.Combine(Services.WebAssets.Root, "Mirror");

    /// <summary>当前 WebView2 是否停在内置的本地探索器页面（3D 注入只对本地页生效）。</summary>
    private bool IsLocalExplorerPage()
        => WvExplorer.CoreWebView2 is not null && WvExplorer.Source?.Host == "hcl.web";

    /// <summary>当前是否停在参考站点离线镜像页。</summary>
    private bool IsMirrorPage()
        => WvExplorer.CoreWebView2 is not null && WvExplorer.Source?.Host == "hcl.mirror";

    private static bool HasMirror()
        => File.Exists(Path.Combine(MirrorRoot, "minecraft", "world-explorer", "index.html"));

    /// <summary>探测参考站点是否可达（超时 4s，避免离线时卡住进入流程）。</summary>
    private static async Task<bool> ProbeRemoteExplorerAsync()
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(4) };
            using var res = await http.GetAsync(RemoteExplorerUrl, HttpCompletionOption.ResponseHeadersRead);
            return res.IsSuccessStatusCode;
        }
        catch
        {
            return false;
        }
    }

    private string LocalExplorerQuery()
        => $"Explorer.html?seed={_seed}&ver={Uri.EscapeDataString(SelectedVersion())}&dim={_dim}&y={_biomeY}";

    private void NavigateBuiltinExplorer()
    {
        if (WvExplorer.CoreWebView2 is null) return;
        _usingRemoteExplorer = false;
        _usingMirrorExplorer = false;
        WvExplorer.CoreWebView2.Navigate("https://hcl.web/" + LocalExplorerQuery());
    }

    /// <summary>离线页：优先参考站点镜像（体验与原站一致），没有镜像才用自研内置页。</summary>
    private void NavigateOfflineExplorer()
    {
        if (WvExplorer.CoreWebView2 is null) return;
        _usingRemoteExplorer = false;
        if (HasMirror())
        {
            _usingMirrorExplorer = true;
            WvExplorer.CoreWebView2.Navigate(MirrorPageUrl);
            return;
        }
        NavigateBuiltinExplorer();
    }

    /// <summary>
    /// v0.19.0：进入网页探索器。userInitiated=false 时（生成后自动进入）WebView2 失败
    /// 静默回退原生地图；=true 时（点 🌐）保留系统浏览器兜底链路。
    /// </summary>
    private async Task<bool> EnterWebExplorerAsync(bool userInitiated)
    {
        try
        {
            if (WvExplorer.CoreWebView2 is null)
            {
                // v0.20.10：WebView2 用户数据便携化 —— 缓存 / Cookie / LocalStorage 全部
                // 落在启动器目录 config/webview2/（跟随文件夹迁移），不再写 %LOCALAPPDATA%
                var userData = Path.Combine(Services.AppSettings.ConfigDir, "webview2");
                var env = await Microsoft.Web.WebView2.Core.CoreWebView2Environment
                    .CreateAsync(userDataFolder: userData);
                await WvExplorer.EnsureCoreWebView2Async(env);
                // v0.20.7：清掉磁盘缓存 —— hcl.mirror/hcl.web 域名跨版本不变，
                // 缓存命中旧版本资源会让本地探索器"呈现的还是旧版"
                _ = WvExplorer.CoreWebView2.Profile.ClearBrowsingDataAsync(
                    Microsoft.Web.WebView2.Core.CoreWebView2BrowsingDataKinds.DiskCache);
                // 虚拟域名映射本地 Assets/Web，避免 file:// 限制（wasm/worker 加载需要）
                WvExplorer.CoreWebView2.SetVirtualHostNameToFolderMapping(
                    "hcl.web", Services.WebAssets.Root,
                    Microsoft.Web.WebView2.Core.CoreWebView2HostResourceAccessKind.Allow);
                // v0.20.5：参考站点离线镜像（路径与原站一致，绝对路径资源才能正确解析）
                if (HasMirror())
                    WvExplorer.CoreWebView2.SetVirtualHostNameToFolderMapping(
                        "hcl.mirror", MirrorRoot,
                        Microsoft.Web.WebView2.Core.CoreWebView2HostResourceAccessKind.Allow);
                // v0.20.3：3D 地形预览 —— 网页侧无高度采样接口（wasm 未含），
                // 由启动器用本机 cubiomes DLL 采样后注入（只对本地页生效）。
                WvExplorer.CoreWebView2.WebMessageReceived += (_, ev) =>
                {
                    if (!IsLocalExplorerPage()) return;
                    var msg = ev.TryGetWebMessageAsString();
                    if (string.IsNullOrEmpty(msg)) return;
                    if (msg.StartsWith("{"))
                    {
                        // v0.20.4：页面请求以当前地图中心采样 3D 地形
                        var cx = 0; var cz = 0;
                        try
                        {
                            using var doc = System.Text.Json.JsonDocument.Parse(msg);
                            if (doc.RootElement.TryGetProperty("x", out var jx) && jx.TryGetInt32(out var vx)) cx = vx;
                            if (doc.RootElement.TryGetProperty("z", out var jz) && jz.TryGetInt32(out var vz)) cz = vz;
                        }
                        catch { /* 非法消息忽略 */ }
                        _ = Inject3dTerrainAsync(cx, cz);
                    }
                    else if (msg == "hm3d-request")
                    {
                        _ = Inject3dTerrainAsync();
                    }
                };
                // v0.20.5：在线站点加载失败（断网/被拦截）→ 先试参考站点离线镜像，再退内置页
                WvExplorer.CoreWebView2.NavigationCompleted += (_, e) =>
                {
                    if (IsMirrorPage())
                    {
                        if (e.IsSuccess) ApplyWebLang(); // v0.20.8：镜像页按设置注入汉化
                        else NavigateBuiltinExplorer();
                        return;
                    }
                    if (IsLocalExplorerPage())
                    {
                        _ = Inject3dTerrainAsync();
                        return;
                    }
                    // v0.20.10：在线原站页同样可注入汉化（ExecuteScriptAsync 对任意已加载文档生效，
                    // 此前误以为跨域不可注入导致汉化开关在在线模式下无效）
                    if (e.IsSuccess) ApplyWebLang();
                    if (!e.IsSuccess && _usingRemoteExplorer)
                    {
                        NavigateOfflineExplorer();
                        TxtStatus.Text = (string?)TryFindResource("S.Tool.WebLocalFallback")
                            ?? "在线探索器加载失败，已切换到内置离线探索器。";
                    }
                };
            }
            // v0.20.4：在线优先（体验 1:1）；v0.20.5 离线时优先参考站点镜像
            _usingRemoteExplorer = await ProbeRemoteExplorerAsync();
            if (_usingRemoteExplorer)
                WvExplorer.CoreWebView2.Navigate(RemoteExplorerUrl);
            else
                NavigateOfflineExplorer();
            // v0.20.6：网页模式即使尚未生成原生地图也必须让宿主可见
            SeedMapHost.Visibility = Visibility.Visible;
            WvExplorer.Visibility = Visibility.Visible;
            SeedMapImage.Visibility = Visibility.Collapsed;
            TxtCursor.Visibility = Visibility.Collapsed;
            _webMode = true;
            SetWebChrome(true); // v0.20.10：网页模式撑满窗口（顶栏/模式行/图例收起，只留悬浮按钮）
            BtnWebMode.Content = "🗺"; // v0.20.0：切换式按钮 —— 网页模式时图标切为地图
            TxtStatus.Text = _usingRemoteExplorer
                ? "已连接在线世界探索器（wkd.gg）。"
                : _usingMirrorExplorer
                    ? "离线模式：已打开打包进启动器的世界探索器离线镜像。"
                    : (string?)TryFindResource("S.Tool.WebModeOn")
                      ?? "离线模式：使用内置网页探索器（本地 cubiomes-wasm 渲染）。";
            return true;
        }
        catch (Exception ex)
        {
            Services.BootLogger.Error("WebView2 初始化失败: " + Services.BootLogger.Format(ex));
            // v0.20.4：WebView2 缺失时优先在系统浏览器打开在线探索器（体验一致），
            // v0.20.5：离线时起本地回环服务打开参考站点镜像（wasm 需要 http origin）。
            if (await ProbeRemoteExplorerAsync() && TryOpenInBrowser(RemoteExplorerUrl))
            {
                TxtStatus.Text = "未检测到 WebView2 运行时，已在系统浏览器打开在线世界探索器。";
                return true;
            }
            if (HasMirror())
            {
                var mirrorUrl = Services.ExplorerFallbackServer.Start(MirrorRoot);
                if (mirrorUrl is not null && TryOpenInBrowser(mirrorUrl + "minecraft/world-explorer/"))
                {
                    TxtStatus.Text = "未检测到 WebView2 运行时，已在系统浏览器打开内置的世界探索器离线镜像。";
                    return true;
                }
            }
            var url = Services.ExplorerFallbackServer.Start(Services.WebAssets.Root);
            if (url is not null && TryOpenInBrowser(url + LocalExplorerQuery()))
            {
                TxtStatus.Text = (string?)TryFindResource("S.Tool.WebBrowserFallback")
                    ?? "未检测到 WebView2 运行时，已在系统浏览器打开内置网页探索器。";
                return true;
            }
            if (!userInitiated)
            {
                // 浏览器也打不开（无默认浏览器等）→ 静默回退原生地图，不再打扰
                TxtStatus.Text = (string?)TryFindResource("S.Tool.WebFallbackNative")
                    ?? "WebView2 运行时不可用，已回退原生地图（点 🌐 可在系统浏览器打开网页版）。";
                return false;
            }
            TxtStatus.Text = string.Format(
                (string?)TryFindResource("S.Tool.WebNoRuntime") ?? "WebView2 运行时不可用：{0}", ex.Message);
            return false;
        }
    }

    private static bool TryOpenInBrowser(string url)
    {
        try
        {
            System.Diagnostics.Process.Start(
                new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true });
            return true;
        }
        catch (Exception launchEx)
        {
            Services.BootLogger.Error("网页探索器浏览器兜底失败: " + Services.BootLogger.Format(launchEx));
            return false;
        }
    }

    /// <summary>
    /// v0.20.3：为网页探索器的 3D 地形预览采样高度图并注入页面。
    /// 采样 N×N 格（mapApproxHeight 水平 1:4，即覆盖 N*4 方块），
    /// 高度量化为 (h-40)/2 单字节、群系 id 取低 8 位，base64 后调用 __hm3dLoad。
    /// v0.20.4：按页面当前地图中心（worldX/Z）采样，3D 范围跟随视野。
    /// </summary>
    private async Task Inject3dTerrainAsync(int worldX = 0, int worldZ = 0)
    {
        if (WvExplorer.CoreWebView2 is null) return;
        try
        {
            const int N = 160;
            var seed = _seed;
            var dim = _dim;
            var version = SelectedVersion();
            var cxCell = (int)Math.Round(worldX / 4.0);
            var czCell = (int)Math.Round(worldZ / 4.0);
            var payload = await Task.Run(() =>
            {
                using var engine = CubiomesEngine.Create(version, seed, dim: dim);
                if (engine is null) return (string?)null;
                var (ys, ids) = engine.HeightGrid(cxCell - N / 2, czCell - N / 2, N, N);
                var bytes = new byte[N * N * 2];
                for (var i = 0; i < N * N; i++)
                {
                    bytes[i * 2] = (byte)Math.Clamp((int)((ys[i] - 40) / 2), 0, 255);
                    bytes[i * 2 + 1] = (byte)(ids[i] & 0xFF);
                }
                return Convert.ToBase64String(bytes);
            });
            if (payload is null) return;
            await WvExplorer.CoreWebView2.ExecuteScriptAsync(
                $"window.__hm3dLoad && window.__hm3dLoad('{payload}', {N}, {N * 4}, {cxCell * 4}, {czCell * 4})");
        }
        catch (Exception ex)
        {
            Services.BootLogger.Error("3D 地形注入失败: " + Services.BootLogger.Format(ex));
        }
    }

    /// <summary>
    /// 🌐 切换网页探索器：本地 Explorer.html（cubiomes 编译为 WASM）经 WebView2 渲染，
    /// 交互体验与 wkd.gg 网页一致。当前种子/版本/维度/Y 经 URL 参数预填进页面；
    /// 再点一次回到原生地图。
    /// </summary>
    private async void BtnWebMode_Click(object sender, RoutedEventArgs e)
    {
        if (!_webMode)
        {
            // v0.20.6：网页模式随时可进（不再要求先生成原生地图）
            SeedMapHost.Visibility = Visibility.Visible;
            await EnterWebExplorerAsync(userInitiated: true);
        }
        else
        {
            // 回到原生地图：没有底图时提示先生成（按钮语义仍是"切换视图"）
            if (SeedMapImage.Source is not BitmapSource)
            {
                TxtStatus.Text = (string?)TryFindResource("S.Tool.SeedFirst") ?? "请先生成种子地图。";
                return;
            }
            WvExplorer.Visibility = Visibility.Collapsed;
            SeedMapImage.Visibility = Visibility.Visible;
            TxtCursor.Visibility = Visibility.Visible;
            _webMode = false;
            SetWebChrome(false); // v0.20.10：恢复原生地图的完整工具栏
            BtnWebMode.Content = "🌐"; // v0.20.0：切回原生地图恢复 🌐
            TxtStatus.Text = (string?)TryFindResource("S.Tool.WebModeOff") ?? "已回到原生地图。";
        }
    }

    /// <summary>把视图平移到指定方块坐标（缩放 ×4 居中）。</summary>
    private void FocusBlock(int bx, int bz)
    {
        if (SeedMapImage.Source is not BitmapSource) return;
        SeedMapScale.ScaleX = SeedMapScale.ScaleY = 4;
        var px = BlockToPx(bx);
        var pz = BlockToPx(bz);
        SeedMapTranslate.X = SeedMapHost.ActualWidth / 2 - px * 4;
        SeedMapTranslate.Y = SeedMapHost.ActualHeight / 2 - pz * 4;
    }

    // ---------- 视图交互（拖动 / 缩放 / 光标） ----------

    private void ResetView()
    {
        SeedMapScale.ScaleX = SeedMapScale.ScaleY = 1;
        SeedMapTranslate.X = SeedMapTranslate.Y = 0;
    }

    /// <summary>清除定位结果（换种子 / 重置视图时）。</summary>
    private void ClearFind()
    {
        _findHit = null;
        _findName = "";
        TxtFindResult.Text = "";
    }

    private (int ChunkX, int ChunkZ)? ChunkAt(Point hostPos)
    {
        if (SeedMapImage.Source is not BitmapSource bmp) return null;
        var px = (hostPos.X - SeedMapTranslate.X) / SeedMapScale.ScaleX;
        var py = (hostPos.Y - SeedMapTranslate.Y) / SeedMapScale.ScaleY;
        if (px < 0 || py < 0 || px >= bmp.PixelWidth || py >= bmp.PixelHeight) return null;
        if (_biomeMode)
        {
            // 生物群系位图 1 像素 = 1 方块（BlockToPx：方块 0 落在图中心 _biomeRadiusBlocks 处）
            var bx = (int)Math.Floor(px) - _biomeRadiusBlocks;
            var bz = (int)Math.Floor(py) - _biomeRadiusBlocks;
            return ((int)Math.Floor(bx / 16.0), (int)Math.Floor(bz / 16.0));
        }
        var size = _seedRadius * 2 + 1;
        var cx = (int)Math.Floor(px / ChunkPx);
        var cz = (int)Math.Floor(py / ChunkPx);
        if (cx < 0 || cz < 0 || cx >= size || cz >= size) return null;
        return (cx - _seedRadius, cz - _seedRadius);
    }

    private void ClampTranslate()
    {
        if (SeedMapImage.Source is not BitmapSource bmp) return;
        var w = bmp.PixelWidth * SeedMapScale.ScaleX;
        var h = bmp.PixelHeight * SeedMapScale.ScaleY;
        var minX = Math.Min(0, SeedMapHost.ActualWidth - w);
        var maxX = Math.Max(0, SeedMapHost.ActualWidth - w);
        var minY = Math.Min(0, SeedMapHost.ActualHeight - h);
        var maxY = Math.Max(0, SeedMapHost.ActualHeight - h);
        SeedMapTranslate.X = Math.Clamp(SeedMapTranslate.X, minX, maxX);
        SeedMapTranslate.Y = Math.Clamp(SeedMapTranslate.Y, minY, maxY);
    }

    private void SeedMap_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (SeedMapHost.Visibility != Visibility.Visible) return;
        _panning = true;
        _dragged = false;
        _downPos = e.GetPosition(SeedMapHost);
        _dragStart = _downPos;
        _transStart = new System.Windows.Vector(SeedMapTranslate.X, SeedMapTranslate.Y);
        SeedMapHost.CaptureMouse();
    }

    private void SeedMap_MouseMove(object sender, MouseEventArgs e)
    {
        if (SeedMapHost.Visibility != Visibility.Visible) return;
        var hostPos = e.GetPosition(SeedMapHost);
        var cursorInfo = "";
        if (ChunkAt(hostPos) is var (cx, cz))
        {
            var tpl = (string?)TryFindResource("S.Tool.SeedPos") ?? "区块 ({0}, {1}) · 方块 ({2}, {3})";
            cursorInfo = string.Format(tpl, cx, cz, cx * 16, cz * 16);
            // 生物群系模式：追加 biome 名（从已渲染网格零成本查询）
            var imgPx = ImagePxAt(hostPos);
            if (_biomeMode && _biomeGrid is not null && imgPx is { } ip)
            {
                var gx = (int)ip.X / 4;
                var gz = (int)ip.Y / 4;
                var w = _biomeHalf * 2;
                if (gx >= 0 && gz >= 0 && gx < w && gz < w)
                {
                    var id = _biomeGrid[gz * w + gx];
                    cursorInfo += " · " + BiomePalette.Name(id);
                }
                // 悬停结构识别（对齐 wkd.gg：光标行显示最近标记的名字 + 坐标）
                if (StructureAt(ip) is { } st && st.Name.Length > 0)
                    cursorInfo += $" · {st.Name} ({st.X}, {st.Z})";
            }
            TxtCursor.Text = cursorInfo;
        }
        else
        {
            TxtCursor.Text = "";
        }
        if (!_panning) return;
        var pos = hostPos;
        if (!_dragged && (Math.Abs(pos.X - _downPos.X) > 4 || Math.Abs(pos.Y - _downPos.Y) > 4))
            _dragged = true;
        SeedMapTranslate.X = _transStart.X + (pos.X - _dragStart.X);
        SeedMapTranslate.Y = _transStart.Y + (pos.Y - _dragStart.Y);
        ClampTranslate();
    }

    private void SeedMap_MouseUp(object sender, MouseButtonEventArgs e)
    {
        // 点击（非拖动）：生物群系模式下切换该群系高亮（对齐 wkd.gg 点击群系选中）
        if (_panning && !_dragged && _biomeMode && _biomeGrid is not null)
        {
            var hostPos = e.GetPosition(SeedMapHost);
            if (ImagePxAt(hostPos) is { } ip)
            {
                var gx = (int)ip.X / 4;
                var gz = (int)ip.Y / 4;
                var w = _biomeHalf * 2;
                if (gx >= 0 && gz >= 0 && gx < w && gz < w)
                {
                    var id = _biomeGrid[gz * w + gx];
                    if (_highlightBiome == id)
                    {
                        _highlightBiome = null;
                    }
                    else _highlightBiome = id;
                    RenderOverlays();
                    var hlName = _highlightBiome is { } h ? BiomePalette.Name(h) : "";
                    TxtStatus.Text = hlName.Length == 0
                        ? (string?)TryFindResource("S.Tool.HighlightOff") ?? "已取消群系高亮。"
                        : string.Format((string?)TryFindResource("S.Tool.HighlightOn") ?? "已高亮群系：{0}", hlName);
                }
            }
        }
        _panning = false;
        SeedMapHost.ReleaseMouseCapture();
    }

    private void SeedMap_MouseLeave(object sender, MouseEventArgs e)
    {
        if (!_panning) return;
        _panning = false;
        SeedMapHost.ReleaseMouseCapture();
    }

    private void SeedMap_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (SeedMapHost.Visibility != Visibility.Visible || SeedMapImage.Source is null) return;
        var oldScale = SeedMapScale.ScaleX;
        var newScale = Math.Clamp(oldScale * (e.Delta > 0 ? 1.2 : 1 / 1.2), ZoomMin, ZoomMax);
        if (Math.Abs(newScale - oldScale) < 0.0001) { e.Handled = true; return; }
        // 以光标为锚点缩放：光标下的区块在缩放前后保持不动
        var pos = e.GetPosition(SeedMapHost);
        SeedMapTranslate.X = pos.X - (pos.X - SeedMapTranslate.X) * (newScale / oldScale);
        SeedMapTranslate.Y = pos.Y - (pos.Y - SeedMapTranslate.Y) * (newScale / oldScale);
        SeedMapScale.ScaleX = SeedMapScale.ScaleY = newScale;
        ClampTranslate();
        e.Handled = true;
    }

    private void BtnSeedReset_Click(object sender, RoutedEventArgs e)
    {
        ResetView();
        ClearFind();
    }

    // ---------- 导出（带水印） ----------

    private void BtnSeedBig_Click(object sender, RoutedEventArgs e)
    {
        if (SeedMapHost.Visibility != Visibility.Visible || SeedMapImage.Source is not BitmapSource bmp)
        {
            TxtStatus.Text = (string?)TryFindResource("S.Tool.SeedFirst") ?? "请先生成种子地图。";
            return;
        }
        try
        {
            Directory.CreateDirectory(AppSettings.Instance.DownloadsDir);
            var path = Path.Combine(AppSettings.Instance.DownloadsDir,
                $"HmSeedMap-{_seed}-{DateTime.Now:yyyyMMdd-HHmmss}.png");

            // 水印：seed / 版本 / 维度 / Y 层（对齐 wkd.gg 导出图）
            var versionString = SelectedVersion();
            var dimText = _biomeMode
                ? (string?)(RbNether.IsChecked == true ? TryFindResource("S.Tool.DimNether")
                    : RbEnd.IsChecked == true ? TryFindResource("S.Tool.DimEnd")
                    : TryFindResource("S.Tool.DimOverworld")) ?? ""
                : (string?)TryFindResource("S.Tool.SlimeMode") ?? "";
            var info = _biomeMode
                ? $"seed={_seed} · {versionString} · {dimText} · Y={_biomeY}"
                : $"seed={_seed} · ±{_seedRadius} 区块";
            var watermark = $"Hardmacro Craft 世界探索器 · {info}";

            const double dpi = 96;
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                dc.DrawImage(bmp, new Rect(0, 0, bmp.PixelWidth, bmp.PixelHeight));
                var text = new FormattedText(watermark, CultureInfo.CurrentCulture,
                    FlowDirection.LeftToRight, new Typeface("Consolas, Microsoft YaHei UI"),
                    14, Brushes.White, 1.25);
                var bgRect = new Rect(6, bmp.PixelHeight - text.Height - 10, text.Width + 12, text.Height + 8);
                dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(150, 0, 0, 0)), null, bgRect);
                dc.DrawText(text, new Point(12, bmp.PixelHeight - text.Height - 6));
            }
            var rtb = new RenderTargetBitmap(bmp.PixelWidth, bmp.PixelHeight, dpi, dpi, PixelFormats.Pbgra32);
            rtb.Render(visual);

            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(rtb));
            using var fs = File.Create(path);
            enc.Save(fs);
            var title = (string?)TryFindResource("S.Tool.SlimeTitle") ?? "种子地图";
            MapViewerWindow.Show(Window.GetWindow(this), path, $"{title} · {info}");
        }
        catch (Exception ex)
        {
            TxtStatus.Text = ((string?)TryFindResource("S.Tool.SeedExportFail") ?? "导出失败：") + ex.Message;
        }
    }
}
