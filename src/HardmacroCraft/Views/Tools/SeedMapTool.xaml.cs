using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using HardmacroCraft.Services;

namespace HardmacroCraft.Views.Tools;

/// <summary>
/// v0.16.7：种子地图工具（独立窗口版，自 ToolsPage 迁移）——
/// 纯算法图层（史莱姆区块 + 最佳挂机点黄色高亮）+ 拖动平移 / 滚轮缩放 /
/// 光标实时区块与方块坐标 / 大图窗口导出。算法见 SlimeChunkFinder。
/// </summary>
public partial class SeedMapTool : UserControl
{
    private const int ChunkPx = 4;                 // 底图每区块像素（放大交给 RenderTransform）
    private const uint SlimeColor = 0xFF3CA84C;    // BGRA：史莱姆绿
    private const uint BaseColor = 0xFF2A2A2A;     // BGRA：底格深灰
    private const uint FarmColor = 0xFFFFB900;     // BGRA：最佳挂机点高亮（黄）
    private const double ZoomMin = 1.0, ZoomMax = 12.0;

    private long _seed;
    private int _seedRadius;
    private bool[,] _seedMap = new bool[0, 0];
    private int _farmX = int.MinValue, _farmZ, _farmSize;
    private bool _panning;
    private Point _dragStart;
    private System.Windows.Vector _transStart;
    // v0.16.14：生物群系地图模式状态
    private bool _biomeMode;
    private int _biomeRadiusBlocks;   // 网格半径（方块坐标）
    private int[]? _biomeGrid;        // scale=4 生物群系网格（供光标零成本查询）
    private int _biomeHalf;           // biome 网格半径
    private int _biomeY;              // 当前 Y 层（v0.16.17：地表/洞穴/深处）

    public SeedMapTool()
    {
        InitializeComponent();
    }

    /// <summary>世界探索器模式切换：生物群系显示版本 + Y 层选择，史莱姆隐藏；图例随之切换。</summary>
    private void Mode_Changed(object sender, RoutedEventArgs e)
    {
        if (TxtLegend is null) return; // XAML 初始化期间触发
        _biomeMode = RbBiome.IsChecked == true;
        CbVersion.Visibility = _biomeMode ? Visibility.Visible : Visibility.Collapsed;
        CbYLayer.Visibility = _biomeMode ? Visibility.Visible : Visibility.Collapsed;
        TxtLegend.Text = (string?)(_biomeMode
            ? TryFindResource("S.Tool.BiomeLegend")
            : TryFindResource("S.Tool.SeedLegend")) ?? "";
        TxtSeedPos.Text = "";
        if (SeedMapHost.Visibility == Visibility.Visible)
            TxtStatus.Text = _biomeMode
                ? (string?)TryFindResource("S.Tool.BiomeLegend") ?? ""
                : (string?)TryFindResource("S.Tool.SeedLegend") ?? "";
    }

    /// <summary>v0.16.17：随机种子（64 位随机，含负数 —— 与 MC /seed 同空间），填入并直接生成。</summary>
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
        // 种子：接受任意 64 位整数（含负数；MC /seed 输出的形式）
        if (!long.TryParse(TxtSeed.Text.Trim(), NumberFormatInfo.InvariantInfo, out var seed))
        {
            TxtStatus.Text = (string?)TryFindResource("S.Tool.InvalidSeed") ?? "种子无效";
            SeedMapHost.Visibility = Visibility.Collapsed;
            TxtSeedPos.Visibility = Visibility.Collapsed;
            return;
        }
        if (!int.TryParse(TxtRange.Text.Trim(), out var radius) || radius is < 5 or > 64)
            radius = 40; // 缺省半径 40 区块（±320 格），够挑挂机塔位置

        _seed = seed;
        _seedRadius = radius;

        if (_biomeMode)
        {
            RenderBiomeMap(seed, radius);
            return;
        }

        var size = radius * 2 + 1;
        _seedMap = SlimeChunkFinder.Map(seed, -radius, radius, -radius, radius, out var slimeCount);

        var bmp = new WriteableBitmap(size * ChunkPx, size * ChunkPx, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null);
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
        if (SlimeChunkFinder.BestFarmSpot(_seedMap, -radius, -radius) is var (centerX, centerZ, spotSize))
        {
            _farmX = centerX; _farmZ = centerZ; _farmSize = spotSize;
            var half = spotSize / 2;
            for (var dz = -half; dz <= spotSize - 1 - half; dz++)
                for (var dx = -half; dx <= spotSize - 1 - half; dx++)
                {
                    var gx = (centerX + dx + radius) * ChunkPx;
                    var gz = (centerZ + dz + radius) * ChunkPx;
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
        SeedMapScale.ScaleX = SeedMapScale.ScaleY = 1;
        SeedMapTranslate.X = SeedMapTranslate.Y = 0;
        SeedMapHost.Visibility = Visibility.Visible;
        TxtSeedPos.Visibility = Visibility.Visible;
        TxtSeedPos.Text = "";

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

    /// <summary>
    /// v0.16.14 世界探索器：生物群系地图渲染 —— cubiomes 引擎生成 scale=4 网格
    /// （1 biome = 4px，与史莱姆模式画布尺寸一致），叠加热门结构标记，支持点击查 biome。
    /// </summary>
    private void RenderBiomeMap(long seed, int radiusChunk)
    {
        var versionString = ((ComboBoxItem)(CbVersion.SelectedItem ?? CbVersion.Items[0])).Tag as string ?? "1.21";
        try
        {
            using var engine = CubiomesEngine.Create(versionString, seed);
            if (engine is null)
            {
                TxtStatus.Text = string.Format(
                    (string?)TryFindResource("S.Tool.BiomeEngineFail") ?? "cubiomes 引擎初始化失败（版本或种子无效）：{0}",
                    versionString);
                return;
            }

            // 区块半径 → biome 坐标半径（16 块 / 4 = 4 biome 每区块）；Y 层：地表/洞穴/深处
            var biomeHalf = radiusChunk * 4;                     // biome 网格半径
            var w = biomeHalf * 2;
            var yLayer = int.TryParse((CbYLayer.SelectedItem as ComboBoxItem)?.Tag as string, out var yl) ? yl : 64;
            _biomeRadiusBlocks = radiusChunk * 16;               // 方块半径
            var grid = engine.GenBiomeGrid(4, -biomeHalf, yLayer, -biomeHalf, w, w);
            _biomeGrid = grid;
            _biomeHalf = biomeHalf;
            _biomeY = yLayer;
            _biomeRadiusBlocks = radiusChunk * 16;               // 方块半径

            // 位图：1 biome = BiomePx 像素
            const int BiomePx = 4;
            var bmp = new WriteableBitmap(w * BiomePx, w * BiomePx, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null);
            var stride = w * BiomePx * 4;
            var pixels = new uint[w * BiomePx * w * BiomePx];
            for (var bz = 0; bz < w; bz++)
                for (var bx = 0; bx < w; bx++)
                {
                    var color = BiomePalette.ColorBgra(grid[bz * w + bx]);
                    for (var py = 0; py < BiomePx; py++)
                    {
                        var rowBase = (bz * BiomePx + py) * stride / 4 + bx * BiomePx;
                        for (var px = 0; px < BiomePx; px++)
                            pixels[rowBase + px] = color;
                    }
                }

            // 结构标记叠加（画进位图：外白内彩 2px 方点，直径 6px）
            var structureCount = 0;
            var regHalf = radiusChunk / 8 + 1; // 结构区域坐标范围
            foreach (var (type, name, color) in HmStructures.Common)
            {
                foreach (var (sx, sz, _, _) in CubiomesEngine.FindStructures(type, engine.McVersion, seed, -regHalf, regHalf))
                {
                    var px = (sx + _biomeRadiusBlocks) * BiomePx / 4 - 3;
                    var pz = (sz + _biomeRadiusBlocks) * BiomePx / 4 - 3;
                    if (px < 0 || pz < 0 || px + 6 >= w * BiomePx || pz + 6 >= w * BiomePx) continue;
                    for (var dy = -1; dy <= 6; dy++)
                        for (var dx = -1; dx <= 6; dx++)
                        {
                            if (dx < 0 || dx > 5 || dy < 0 || dy > 5) continue; // 1px 白边
                            var edge = dx == 0 || dy == 0 || dx == 5 || dy == 5;
                            var gx = px + dx; var gz = pz + dy;
                            if (gx < 0 || gz < 0 || gx >= w * BiomePx || gz >= w * BiomePx) continue;
                            pixels[gz * stride / 4 + gx] = edge ? 0xFFFFFFFFu : color;
                        }
                    structureCount++;
                }
            }

            bmp.WritePixels(new Int32Rect(0, 0, w * BiomePx, w * BiomePx), pixels, stride, 0);
            SeedMapImage.Source = bmp;
            SeedMapScale.ScaleX = SeedMapScale.ScaleY = 1;
            SeedMapTranslate.X = SeedMapTranslate.Y = 0;
            SeedMapHost.Visibility = Visibility.Visible;
            TxtSeedPos.Visibility = Visibility.Visible;
            TxtSeedPos.Text = "";
            TxtStatus.Text = string.Format(
                (string?)TryFindResource("S.Tool.BiomeStats") ?? "已渲染 {0}×{1} 生物群系网格 · 检测到结构 {2} 处（圆点标记）",
                w, w, structureCount) + "\n" +
                ((string?)TryFindResource("S.Tool.BiomeLegend") ?? "");
        }
        catch (Exception ex)
        {
            TxtStatus.Text = string.Format(
                (string?)TryFindResource("S.Tool.BiomeEngineFail") ?? "cubiomes 引擎初始化失败（版本或种子无效）：{0}", ex.Message);
        }
    }

    /// <summary>宿主坐标 → 底图区块坐标（含变换反解与越界判定）。</summary>
    private (int ChunkX, int ChunkZ)? ChunkAt(Point hostPos)
    {
        if (SeedMapImage.Source is not BitmapSource bmp) return null;
        var px = (hostPos.X - SeedMapTranslate.X) / SeedMapScale.ScaleX;
        var py = (hostPos.Y - SeedMapTranslate.Y) / SeedMapScale.ScaleY;
        var size = _seedRadius * 2 + 1;
        var cx = (int)Math.Floor(px / ChunkPx);
        var cz = (int)Math.Floor(py / ChunkPx);
        if (cx < 0 || cz < 0 || cx >= size || cz >= size || px < 0 || py < 0) return null;
        return (cx - _seedRadius, cz - _seedRadius);
    }

    /// <summary>把平移量夹在「图像始终与宿主有交集」的范围内（拖丢不迷路）。</summary>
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
        _dragStart = e.GetPosition(SeedMapHost);
        _transStart = new System.Windows.Vector(SeedMapTranslate.X, SeedMapTranslate.Y);
        SeedMapHost.CaptureMouse();
    }

    private void SeedMap_MouseMove(object sender, MouseEventArgs e)
    {
        if (SeedMapHost.Visibility != Visibility.Visible) return;
        if (ChunkAt(e.GetPosition(SeedMapHost)) is var (cx, cz))
        {
            var tpl = (string?)TryFindResource("S.Tool.SeedPos") ?? "区块 ({0}, {1}) · 方块 ({2}, {3})";
            TxtSeedPos.Text = string.Format(tpl, cx, cz, cx * 16, cz * 16);
            // v0.16.14：生物群系模式下追加 biome 名（从已渲染网格零成本查询）
            if (_biomeMode && _biomeGrid is not null)
            {
                var px = (cx * 16 + 8 + _biomeRadiusBlocks) / 4;
                var pz = (cz * 16 + 8 + _biomeRadiusBlocks) / 4;
                var gx = px + _biomeHalf;
                var gz = pz + _biomeHalf;
                var w = _biomeHalf * 2;
                if (gx >= 0 && gz >= 0 && gx < w && gz < w)
                {
                    var id = _biomeGrid[gz * w + gx];
                    TxtSeedPos.Text = string.Format(
                        (string?)TryFindResource("S.Tool.BiomePos") ?? "区块 ({0}, {1}) · 方块 ({2}, {3}) · 生物群系：{4}",
                        cx, cz, cx * 16, cz * 16, BiomePalette.Name(id) + $" (id={id})");
                }
            }
        }
        else
        {
            TxtSeedPos.Text = "";
        }
        if (!_panning) return;
        var pos = e.GetPosition(SeedMapHost);
        SeedMapTranslate.X = _transStart.X + (pos.X - _dragStart.X);
        SeedMapTranslate.Y = _transStart.Y + (pos.Y - _dragStart.Y);
        ClampTranslate();
    }

    private void SeedMap_MouseUp(object sender, MouseButtonEventArgs e)
    {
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
        SeedMapScale.ScaleX = SeedMapScale.ScaleY = 1;
        SeedMapTranslate.X = SeedMapTranslate.Y = 0;
    }

    private void BtnSeedBig_Click(object sender, RoutedEventArgs e)
    {
        if (SeedMapHost.Visibility != Visibility.Visible || SeedMapImage.Source is not BitmapSource bmp)
        {
            TxtStatus.Text = (string?)TryFindResource("S.Tool.SeedFirst") ?? "请先生成种子地图。";
            return;
        }
        try
        {
            Directory.CreateDirectory(HorizonService.DownloadDir);
            var path = Path.Combine(HorizonService.DownloadDir,
                $"HmSeedMap-{_seed}-{DateTime.Now:yyyyMMdd-HHmmss}.png");
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bmp));
            using var fs = File.Create(path);
            enc.Save(fs);
            var title = (string?)TryFindResource("S.Tool.SlimeTitle") ?? "种子地图";
            MapViewerWindow.Show(Window.GetWindow(this), path, $"{title} · seed={_seed} · ±{_seedRadius} 区块");
        }
        catch (Exception ex)
        {
            TxtStatus.Text = (string?)TryFindResource("S.Tool.SeedExportFail") ?? "导出失败：" + ex.Message;
        }
    }
}
