using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace HardmacroCraft.Services;

/// <summary>
/// v0.16.14：世界探索器引擎 —— 封装 cubiomes（MIT）本机库的 P/Invoke 胶水。
/// 二进制：native/bin/Cubiomes.dll（win-x64）/ libCubiomes.so（linux 测试），
/// 由 csproj 按 RID 复制到输出目录。接口全部为基元类型（见 native/hm_glue.c）。
/// v0.16.21：维度支持（主世界 / 下界 / 末地）、出生点 getSpawn、结构可行性过滤
/// （isViableStructurePos —— 与游戏真实生成条件一致，对齐 wkd.gg 世界探索器）。
/// </summary>
public sealed class CubiomesEngine : IDisposable
{
    /// <summary>维度常量（cubiomes generator.h：DIM_OVERWORLD=0 / DIM_NETHER=-1 / DIM_END=1）。</summary>
    public const int DimOverworld = 0, DimNether = -1, DimEnd = 1;

    // ── P/Invoke ────────────────────────────────────────────────
    private const string Lib = "Cubiomes";

    [DllImport(Lib)] private static extern ulong hm_generator_size();
    [DllImport(Lib)] private static extern void hm_setup(IntPtr gen, int mc, uint flags, int dim, ulong seed);
    [DllImport(Lib)] private static extern int hm_gen_grid(IntPtr gen, int scale, int x, int y, int z, int w, int h, int[] buf);
    [DllImport(Lib)] private static extern int hm_biome_at(IntPtr gen, int x, int y, int z);
    [DllImport(Lib)] private static extern int hm_structure_pos(int type, int mc, ulong seed, int regX, int regZ, out int outX, out int outZ);
    [DllImport(Lib)] private static extern int hm_structure_v(IntPtr gen, int type, int regX, int regZ, out int outX, out int outZ);
    [DllImport(Lib)] private static extern void hm_spawn(IntPtr gen, out int outX, out int outZ);
    [DllImport(Lib)] private static extern int hm_mc_from_string(string ver);
    [DllImport(Lib)] private static extern int hm_height_grid(IntPtr gen, int x, int z, int w, int h, float[] outY, int[] outIds);

    private readonly IntPtr _gen;

    public int McVersion { get; }
    public int Dimension { get; }

    private CubiomesEngine(int mcVersion, ulong seed, uint flags, int dim)
    {
        McVersion = mcVersion;
        Dimension = dim;
        _gen = Marshal.AllocHGlobal(unchecked((int)hm_generator_size()));
        hm_setup(_gen, mcVersion, flags, dim, seed);
    }

    /// <summary>
    /// 按 MC 版本字符串（如 "1.21"）建生成器；版本无法解析返回 null。
    /// dim：0 主世界 / −1 下界 / 1 末地。
    /// </summary>
    public static CubiomesEngine? Create(string versionString, long seed, bool largeBiomes = false, int dim = DimOverworld)
    {
        // str2mc 对未收录的版本串返回 0（MC_UNDEF），且只认部分别名（如 "1.21" 代表 1.21.4、
        // "1.20" 代表 1.20.x）—— 直接拿 "1.21.4" / "1.20.1" 会得到 0 并静默生成错误群系。
        // 这里逐级去掉补丁号回退到 cubiomes 认识的别名，仍无法识别才返回 null。
        var mc = ResolveMc(versionString);
        if (mc <= 0) return null;
        return new CubiomesEngine(mc, unchecked((ulong)seed), largeBiomes ? 1u : 0u, dim);
    }

    private static int ResolveMc(string versionString)
    {
        var v = (versionString ?? "").Trim();
        for (var i = 0; i < 3 && v.Length > 0; i++)
        {
            var mc = hm_mc_from_string(v);
            if (mc > 0) return mc;
            var dot = v.LastIndexOf('.');
            if (dot <= 0) break;
            v = v[..dot];
        }
        return 0;
    }

    /// <summary>
    /// 生成 scale 缩放级别下的生物群系网格（w*h），scale=4 时 (x,z) 为 biome 坐标。
    /// y 为高度层索引（scale4 语义，地表取 64/4≈16？—— cubiomes scale4 网格 y 用块坐标）。
    /// </summary>
    public int[] GenBiomeGrid(int scale, int x, int y, int z, int w, int h)
    {
        var buf = new int[w * h];
        var ret = hm_gen_grid(_gen, scale, x, y, z, w, h, buf);
        if (ret != 0) throw new InvalidOperationException("cubiomes genBiomes 失败：" + ret);
        return buf;
    }

    /// <summary>方块坐标单点查询（scale=1）。</summary>
    public int BiomeAt(int x, int y, int z) => hm_biome_at(_gen, x, y, z);

    /// <summary>
    /// v0.20.3：3D 地形预览用的近似地表高度图。水平缩放固定 1:4
    ///（x/z 为「4 方块一格」的格坐标），返回每格地表高度（方块）与该格群系 id。
    /// 供网页探索器的立体地形视图（WebGL）使用。
    /// </summary>
    public (float[] Height, int[] Biomes) HeightGrid(int x, int z, int w, int h)
    {
        var ys = new float[w * h];
        var ids = new int[w * h];
        var ret = hm_height_grid(_gen, x, z, w, h, ys, ids);
        if (ret != 0) throw new InvalidOperationException("cubiomes mapApproxHeight 失败：" + ret);
        return (ys, ids);
    }

    /// <summary>
    /// 在区域坐标 [regMin, regMax] 内枚举某结构的生成位置（含生物群系可行性过滤，
    /// 与游戏真实生成一致）。返回 (x, z, 区域坐标) 列表。
    /// </summary>
    public List<(int X, int Z, int RegX, int RegZ)> FindStructures(int structureType, int regMin, int regMax)
    {
        var list = new List<(int, int, int, int)>();
        for (var rx = regMin; rx <= regMax; rx++)
            for (var rz = regMin; rz <= regMax; rz++)
                if (hm_structure_v(_gen, structureType, rx, rz, out var sx, out var sz) == 0)
                    list.Add((sx, sz, rx, rz));
        return list;
    }

    /// <summary>
    /// 向外环形扩张搜索最近结构（区域坐标半径 ≤ maxRadius），返回最近一处
    /// （含可行性过滤）；找不到返回 null。供「定位最近结构」用。
    /// </summary>
    public (int X, int Z)? FindNearestStructure(int structureType, int centerRegX, int centerRegZ, int maxRadius = 48)
    {
        for (var r = 0; r <= maxRadius; r++)
        {
            for (var rx = centerRegX - r; rx <= centerRegX + r; rx++)
                for (var rz = centerRegZ - r; rz <= centerRegZ + r; rz++)
                {
                    if (Math.Max(Math.Abs(rx - centerRegX), Math.Abs(rz - centerRegZ)) != r) continue;
                    if (hm_structure_v(_gen, structureType, rx, rz, out var sx, out var sz) == 0)
                        return (sx, sz);
                }
        }
        return null;
    }

    /// <summary>世界出生点（主世界生成器方块坐标；下界/末地无意义）。</summary>
    public (int X, int Z) Spawn()
    {
        hm_spawn(_gen, out var x, out var z);
        return (x, z);
    }

    public void Dispose() => Marshal.FreeHGlobal(_gen);
}

/// <summary>
/// 生物群系调色板：cubiomes BiomeID → (BGRA 颜色, 中文名)。
/// v0.16.21 按 cubiomes biomes.h 枚举重铸（此前 id ≥ 14 整体错位、下界/末地 1.16+
/// 群系缺失 —— "世界探索器不可用"根因之一）。Amidst 风格配色；未知 id 回落灰色。
/// </summary>
public static class BiomePalette
{
    public static uint ColorBgra(int id) => Table.TryGetValue(id, out var v) ? v.Item1 : 0xFF9E9E9E;
    public static string Name(int id) => Table.TryGetValue(id, out var v) ? v.Item2 : "未知生物群系";

    private static uint B(uint r, uint g, uint b) => 0xFF000000u | (b << 16) | (g << 8) | r;

    private static readonly Dictionary<int, (uint, string)> Table = new()
    {
        // ── 基础段 0-50（cubiomes biomes.h 权威枚举） ──
        [0] = (B(48, 66, 122), "海洋"),
        [1] = (B(141, 179, 92), "平原"),
        [2] = (B(217, 191, 111), "沙漠"),
        [3] = (B(165, 165, 132), "风袭丘陵"),
        [4] = (B(10, 113, 10), "森林"),
        [5] = (B(10, 97, 10), "针叶林"),
        [6] = (B(95, 110, 51), "沼泽"),
        [7] = (B(0, 0, 196), "河流"),
        [8] = (B(110, 40, 30), "下界荒地"),
        [9] = (B(40, 30, 60), "末地"),
        [10] = (B(80, 110, 165), "冻洋"),
        [11] = (B(90, 130, 190), "冻河"),
        [12] = (B(255, 255, 255), "雪原"),
        [13] = (B(160, 160, 155), "雪山"),
        [14] = (B(165, 75, 166), "蘑菇岛"),
        [15] = (B(165, 96, 166), "蘑菇岛岸"),
        [16] = (B(222, 213, 141), "沙滩"),
        [17] = (B(224, 196, 91), "沙漠丘陵"),
        [18] = (B(50, 130, 10), "森林丘陵"),
        [19] = (B(10, 77, 10), "针叶林丘陵"),
        [20] = (B(137, 158, 72), "山地边缘"),
        [21] = (B(10, 145, 10), "丛林"),
        [22] = (B(10, 130, 10), "丛林丘陵"),
        [23] = (B(10, 125, 10), "丛林边缘"),
        [24] = (B(30, 50, 120), "深海"),
        [25] = (B(142, 145, 128), "石岸"),
        [26] = (B(180, 205, 155), "雪滩"),
        [27] = (B(110, 172, 88), "桦木森林"),
        [28] = (B(90, 156, 82), "桦木森林丘陵"),
        [29] = (B(50, 90, 10), "黑森林"),
        [30] = (B(10, 80, 10), "雪针叶林"),
        [31] = (B(10, 60, 10), "雪针叶林丘陵"),
        [32] = (B(10, 85, 10), "原生松木针叶林"),
        [33] = (B(10, 65, 10), "原生松木针叶林丘陵"),
        [34] = (B(95, 145, 110), "风袭森林"),
        [35] = (B(189, 178, 96), "热带草原"),
        [36] = (B(200, 185, 100), "热带草原高地"),
        [37] = (B(192, 130, 47), "恶地"),
        [38] = (B(205, 135, 60), "疏林恶地"),
        [39] = (B(190, 115, 55), "恶地高原"),
        [40] = (B(125, 125, 150), "末地小岛"),
        [41] = (B(100, 100, 160), "末地中型岛"),
        [42] = (B(80, 80, 170), "末地高地"),
        [43] = (B(110, 110, 155), "末地荒岛"),
        [44] = (B(50, 90, 210), "暖水海洋"),
        [45] = (B(60, 85, 200), "温水海洋"),
        [46] = (B(40, 60, 180), "冷水海洋"),
        [47] = (B(30, 40, 150), "深海暖水"),
        [48] = (B(35, 55, 170), "深海温水"),
        [49] = (B(25, 40, 140), "深海冷水"),
        [50] = (B(20, 30, 120), "深海冻水"),

        // ── 变体段（+128） ──
        [129] = (B(255, 220, 110), "向日葵平原"),
        [130] = (B(210, 185, 105), "沙漠湖泊"),
        [131] = (B(140, 140, 110), "砂砾山地"),
        [132] = (B(30, 130, 30), "繁花森林"),
        [133] = (B(10, 70, 20), "针叶山地"),
        [134] = (B(95, 110, 60), "沼泽丘陵"),
        [140] = (B(230, 240, 250), "冰刺之地"),
        [149] = (B(15, 115, 10), "丛林变体"),
        [151] = (B(10, 110, 15), "丛林边缘变体"),
        [155] = (B(120, 180, 90), "原生白桦森林"),
        [156] = (B(110, 170, 85), "原生白桦森林丘陵"),
        [157] = (B(30, 60, 15), "黑森林丘陵"),
        [158] = (B(200, 220, 230), "雪针叶林山地"),
        [160] = (B(60, 110, 60), "原生云杉针叶林"),
        [161] = (B(55, 100, 55), "原生云杉针叶林丘陵"),
        [162] = (B(120, 120, 100), "砂砾山地+"),
        [163] = (B(160, 145, 80), "破碎热带草原"),
        [164] = (B(170, 155, 90), "破碎热带草原高地"),
        [165] = (B(215, 110, 40), "风蚀恶地"),
        [166] = (B(200, 130, 60), "疏林恶地变体"),
        [167] = (B(185, 110, 50), "恶地高原变体"),
        [168] = (B(20, 125, 90), "竹林"),
        [169] = (B(20, 110, 80), "竹林丘陵"),

        // ── 下界（1.16+） ──
        [170] = (B(110, 40, 30), "灵魂沙峡谷"),
        [171] = (B(150, 25, 35), "绯红森林"),
        [172] = (B(30, 120, 110), "诡异森林"),
        [173] = (B(60, 58, 62), "玄武岩三角洲"),

        // ── 洞穴（1.17+） ──
        [174] = (B(150, 120, 90), "溶洞"),
        [175] = (B(90, 150, 80), "繁茂洞窟"),

        // ── 1.18 新生代 ──
        [177] = (B(150, 190, 140), "草甸"),
        [178] = (B(120, 165, 130), "雪林"),
        [179] = (B(220, 228, 235), "雪坡"),
        [180] = (B(200, 208, 216), "尖峭山峰"),
        [181] = (B(180, 192, 208), "冰封山峰"),
        [182] = (B(150, 155, 145), "裸岩山峰"),
        [183] = (B(40, 45, 60), "深暗之域"),
        [184] = (B(80, 130, 70), "红树林沼泽"),
        [185] = (B(240, 200, 210), "樱花树林"),
        [186] = (B(150, 160, 145), "苍白之园"),
    };
}

/// <summary>
/// 结构目录（v0.16.21 重铸，对齐 wkd.gg 世界探索器）——
/// Type = cubiomes Structures.h StructureType 枚举值（此前 Village=4 等映射整体错位，
/// 定位到的全是别的结构 —— "世界探索器不可用"根因之二）。
/// Overworld 主世界 16 种 / Nether 下界 3 种 / End 末地 1 种（End City）。
/// </summary>
public static class HmStructures
{
    /// <summary>结构条目（枚举值 / 中文名 / 地图标记颜色 BGRA）。</summary>
    public readonly record struct Entry(int Type, string Name, uint Color);

    public static readonly Entry[] Overworld =
    {
        new(5, "村庄", 0xFFFF4040),
        new(1, "沙漠神殿", 0xFF30C0F0),
        new(2, "丛林神庙", 0xFF30E0A0),
        new(3, "沼泽小屋", 0xFF6A50C0),
        new(4, "雪屋", 0xFF40B0E0),
        new(8, "海底神殿", 0xFFE0C040),
        new(9, "林地府邸", 0xFFC060E0),
        new(10, "掠夺者前哨", 0xFF2050C0),
        new(6, "海底废墟", 0xFF40C0D0),
        new(7, "沉船", 0xFFC0A060),
        new(11, "废弃传送门", 0xFFB070E0),
        new(13, "远古城市", 0xFF60E0FF),
        new(23, "古迹废墟", 0xFFD0C090),
        new(24, "试炼密室", 0xFF40E0C0),
        new(14, "埋藏的宝藏", 0xFFFFD040),
        new(15, "废弃矿井", 0xFF909090),
    };

    public static readonly Entry[] Nether =
    {
        new(18, "下界要塞", 0xFFC04040),
        new(19, "堡垒遗迹", 0xFFE08030),
        new(12, "废弃传送门（下界）", 0xFFB070E0),
    };

    public static readonly Entry[] End =
    {
        new(20, "末地城", 0xFFE0E0B0),
    };
}
