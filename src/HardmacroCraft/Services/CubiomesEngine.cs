using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace HardmacroCraft.Services;

/// <summary>
/// v0.16.14：世界探索器引擎 —— 封装 cubiomes（MIT）本机库的 P/Invoke 胶水。
/// 二进制：native/bin/Cubiomes.dll（win-x64）/ libCubiomes.so（linux 测试），
/// 由 csproj 按 RID 复制到输出目录。接口全部为基元类型（见 native/cubiomes/hm_glue.c）。
/// </summary>
public sealed class CubiomesEngine : IDisposable
{
    // ── P/Invoke ────────────────────────────────────────────────
    private const string Lib = "Cubiomes";

    [DllImport(Lib)] private static extern ulong hm_generator_size();
    [DllImport(Lib)] private static extern void hm_setup(IntPtr gen, int mc, uint flags, int dim, ulong seed);
    [DllImport(Lib)] private static extern int hm_gen_grid(IntPtr gen, int scale, int x, int y, int z, int w, int h, int[] buf);
    [DllImport(Lib)] private static extern int hm_biome_at(IntPtr gen, int x, int y, int z);
    [DllImport(Lib)] private static extern int hm_structure_pos(int type, int mc, ulong seed, int regX, int regZ, out int outX, out int outZ);
    [DllImport(Lib)] private static extern int hm_mc_from_string(string ver);

    private readonly IntPtr _gen;

    public int McVersion { get; }

    private CubiomesEngine(int mcVersion, ulong seed, uint flags = 0)
    {
        McVersion = mcVersion;
        _gen = Marshal.AllocHGlobal(unchecked((int)hm_generator_size()));
        hm_setup(_gen, mcVersion, flags, 0, seed); // dim=0 主世界
    }

    /// <summary>按 MC 版本字符串（如 "1.21"）建主世界生成器；版本无法解析返回 null。</summary>
    public static CubiomesEngine? Create(string versionString, long seed, bool largeBiomes = false)
    {
        var mc = hm_mc_from_string(versionString);
        if (mc < 0) return null;
        return new CubiomesEngine(mc, unchecked((ulong)seed), largeBiomes ? 1u : 0u);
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
    /// 在区域坐标 [regMin, regMax] 内枚举某结构的生成位置（块坐标）。
    /// 返回 (x, z, 区域坐标) 列表。
    /// </summary>
    public static List<(int X, int Z, int RegX, int RegZ)> FindStructures(
        int structureType, int mcVersion, long seed, int regMin, int regMax)
    {
        var list = new List<(int, int, int, int)>();
        for (var rx = regMin; rx <= regMax; rx++)
            for (var rz = regMin; rz <= regMax; rz++)
                if (hm_structure_pos(structureType, mcVersion, unchecked((ulong)seed), rx, rz, out var sx, out var sz) == 0)
                    list.Add((sx, sz, rx, rz));
        return list;
    }

    public void Dispose() => Marshal.FreeHGlobal(_gen);
}

/// <summary>
/// 生物群系调色板：cubiomes BiomeID → (BGRA 颜色, 中文名)。
/// Amidst 风格配色；1.18+ 新生代 id（175+）齐全，未知 id 回落灰色。
/// </summary>
public static class BiomePalette
{
    public static uint ColorBgra(int id) => Table.TryGetValue(id, out var v) ? v.Item1 : 0xFF9E9E9E;
    public static string Name(int id) => Table.TryGetValue(id, out var v) ? v.Item2 : "未知生物群系";

    private static uint B(uint r, uint g, uint b) => 0xFF000000u | (b << 16) | (g << 8) | r;

    private static readonly Dictionary<int, (uint, string)> Table = new()
    {
        [0] = (B(48, 66, 122), "海洋"),
        [1] = (B(141, 179, 92), "平原"),
        [2] = (B(217, 191, 111), "沙漠"),
        [3] = (B(165, 165, 132), "山地"),
        [4] = (B(10, 113, 10), "森林"),
        [5] = (B(10, 97, 10), "针叶林"),
        [6] = (B(95, 110, 51), "沼泽"),
        [7] = (B(0, 0, 196), "河流"),
        [8] = (B(64, 64, 255), "下界荒地"),
        [9] = (B(128, 128, 255), "末地"),
        [10] = (B(255, 255, 255), "雪原"),
        [11] = (B(160, 160, 155), "雪山"),
        [12] = (B(165, 75, 166), "蘑菇岛"),
        [13] = (B(165, 96, 166), "蘑菇岛岸"),
        [14] = (B(222, 213, 141), "沙滩"),
        [15] = (B(224, 196, 91), "沙漠丘陵"),
        [16] = (B(50, 130, 10), "森林丘陵"),
        [17] = (B(10, 77, 10), "针叶林丘陵"),
        [18] = (B(137, 158, 72), "山地边缘"),
        [19] = (B(10, 145, 10), "丛林"),
        [20] = (B(10, 130, 10), "丛林丘陵"),
        [21] = (B(10, 125, 10), "丛林边缘"),
        [22] = (B(30, 50, 120), "深海"),
        [23] = (B(142, 145, 128), "石岸"),
        [24] = (B(180, 205, 155), "雪滩"),
        [25] = (B(110, 172, 88), "桦木森林"),
        [26] = (B(90, 156, 82), "桦木森林丘陵"),
        [27] = (B(50, 90, 10), "黑森林"),
        [28] = (B(10, 80, 10), "雪针叶林"),
        [29] = (B(10, 60, 10), "雪针叶林丘陵"),
        [30] = (B(10, 85, 10), "云杉原生林"),
        [31] = (B(10, 65, 10), "云杉原生林丘陵"),
        [32] = (B(95, 145, 110), "风袭丘陵"),
        [33] = (B(189, 178, 96), "热带草原"),
        [34] = (B(200, 185, 100), "热带草原高地"),
        [35] = (B(192, 130, 47), "恶地"),
        [36] = (B(205, 135, 60), "疏林恶地高地"),
        [37] = (B(190, 115, 55), "恶地高原"),
        [38] = (B(125, 125, 150), "末地小岛"),
        [39] = (B(100, 100, 160), "末地中型岛"),
        [40] = (B(80, 80, 170), "末地高岛"),
        [41] = (B(110, 110, 155), "末地荒岛"),
        [42] = (B(50, 90, 210), "暖水海洋"),
        [43] = (B(60, 85, 200), "温水海洋"),
        [44] = (B(40, 60, 180), "冷水海洋"),
        [45] = (B(30, 40, 150), "深海暖水"),
        [46] = (B(35, 55, 170), "深海温水"),
        [47] = (B(25, 40, 140), "深海冷水"),
        [48] = (B(20, 30, 120), "深海冻水"),
        // 1.18+ 新生代（cubiomes 新 id 段）
        [155] = (B(120, 180, 90), "原生白桦森林"),
        [156] = (B(110, 170, 85), "原生松木针叶林"),
        [157] = (B(80, 150, 90), "原生云杉针叶林"),
        [158] = (B(240, 240, 240), "雪化平原"),
        [159] = (B(150, 190, 140), "草甸"),
        [160] = (B(140, 170, 150), "雪林"),
        [161] = (B(200, 205, 210), "雪坡"),
        [162] = (B(185, 195, 205), "尖峭山峰"),
        [163] = (B(175, 185, 200), "冰封山峰"),
        [164] = (B(150, 155, 145), "裸岩山峰"),
        [165] = (B(90, 100, 125), "深暗之域"),
        [166] = (B(80, 130, 70), "红树林沼泽"),
        [167] = (B(225, 185, 205), "樱花竹林"),
        [168] = (B(115, 120, 130), "苍白之园"),
        [171] = (B(20, 125, 90), "竹林"),
        [172] = (B(20, 110, 80), "竹林丘陵"),
        // 变体（+128 段，1.17- 常见）
        [129] = (B(160, 190, 100), "向日葵平原"),
        [130] = (B(210, 185, 105), "沙漠湖泊"),
        [132] = (B(30, 130, 30), "繁花森林"),
        [140] = (B(70, 95, 10), "黑森林丘陵"),
        [152] = (B(210, 150, 55), "风蚀恶地"),
        [168] = (B(20, 140, 20), "竹林(旧)"),
    };
}

/// <summary>常用主世界结构（cubiomes StructureType 枚举值 + 中文名）。</summary>
public static class HmStructures
{
    public static readonly (int Type, string Name, uint Color)[] Common =
    {
        (4, "村庄", 0xFFFF4040),
        (1, "沙漠神殿", 0xFF30C0F0),
        (11, "掠夺者前哨", 0xFF2050C0),
        (9, "海底神庙", 0xFFE0C040),
        (14, "远古城市", 0xFFC060E0),
        (23, "试炼密室", 0xFF40E0C0),
    };
}
