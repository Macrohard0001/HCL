// HCL 胶水层：把 cubiomes 的核心 API 包装成仅含基元类型的 C 接口，
// 便于 .NET P/Invoke（避免跨语言结构体编组 Generator/Range）。
// v0.16.17：恢复完整内容（v0.16.14 提交时该文件意外为空 —— 发行版 DLL 为旧本机产物
// 未受影响，但仓库自建路径会产出无导出符号的空壳库；此版本起文件入库为完整版）。
#include "generator.h"
#include "finders.h"
#include "util.h"

#define HM_EXPORT __attribute__((visibility("default")))

HM_EXPORT size_t hm_generator_size(void) { return sizeof(Generator); }

HM_EXPORT void hm_setup(void *g, int mc, uint32_t flags, int dim, uint64_t seed)
{
    setupGenerator((Generator *)g, mc, flags);
    applySeed((Generator *)g, dim, seed);
}

// 生成一个 scale 缩放级别下 (x,z) 起 w*h 的生物群系网格（y=块坐标高度层）
// out 长度必须 >= w*h。返回 0 成功。
HM_EXPORT int hm_gen_grid(void *g, int scale, int x, int y, int z, int w, int h, int *out)
{
    Generator *gen = (Generator *)g;
    Range r = { scale, x, z, w, h, y, 1 };
    size_t need = getMinCacheSize(gen, scale, w, 1, h);
    int *buf = (int *)malloc(need * sizeof(int));
    if (!buf) return 1;
    int ret = genBiomes(gen, buf, r);
    if (ret == 0)
        for (int i = 0; i < w * h; i++) out[i] = buf[i];
    free(buf);
    return ret;
}

// 单点：scale=1（方块坐标）。返回 biome id，失败 -1。
HM_EXPORT int hm_biome_at(void *g, int x, int y, int z)
{
    return getBiomeAt((Generator *)g, 1, x, y, z);
}

// 结构定位：给定结构类型与区域坐标，输出该区块位的方块坐标。
// getStructurePos 语义：非 0 = 该区域有生成位置，0 = 无。统一成：返回 0 = 有（输出有效），
// 1 = 该区域无生成，2 = 引擎内部错误。
HM_EXPORT int hm_structure_pos(int type, int mc, uint64_t seed, int regX, int regZ, int *outX, int *outZ)
{
    Pos p;
    if (getStructurePos(type, mc, seed, regX, regZ, &p) == 0) return 2;
    if (p.x == 0 && p.z == 0) return 1; // 部分类型用空位表示无
    *outX = p.x; *outZ = p.z;
    return 0;
}

// 版本字符串（如 "1.21"、"1.18.2"）→ cubiomes 内部版本枚举（str2mc）；失败 -1
HM_EXPORT int hm_mc_from_string(const char *ver)
{
    return str2mc(ver);
}

// biome id → 名称字符串（静态表，只读，按版本）；未知返回空串
HM_EXPORT const char *hm_biome_name(int mc, int id)
{
    return biome2str(mc, id);
}
