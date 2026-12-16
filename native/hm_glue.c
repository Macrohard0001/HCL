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

// wasm/JS 变体（v0.16.22）：JS 侧无法直接传 uint64，用高低 32 位拆分。
// hi 为无符号高位（JS 侧 BigInt.asUintN(64, seed) >> 32n 取得）。
HM_EXPORT void hm_setup2(void *g, int mc, uint32_t flags, int dim, uint32_t lo, uint32_t hi)
{
    setupGenerator((Generator *)g, mc, flags);
    applySeed((Generator *)g, dim, ((uint64_t)hi << 32) | (uint64_t)lo);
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

// 结构定位（v0.16.21：结构可行性过滤版）——给定结构类型与区域坐标，
// getStructurePos 输出位置后再用 isViableStructurePos 做生物群系可行性检查
//（村庄/哨塔/下界要塞等实际生成条件），与游戏真实生成一致（对齐 wkd.gg）。
// 返回：0 = 有效位置（输出）；1 = 该区域无生成 / 不可行；2 = 引擎内部错误。
HM_EXPORT int hm_structure_v(void *g, int type, int regX, int regZ, int *outX, int *outZ)
{
    Generator *gen = (Generator *)g;
    Pos p;
    if (!getStructurePos(type, gen->mc, gen->seed, regX, regZ, &p)) return 2;
    if (p.x == 0 && p.z == 0) return 1; // 部分类型用空位表示无
    if (!isViableStructurePos(type, gen, p.x, p.z, 0)) return 1;
    *outX = p.x; *outZ = p.z;
    return 0;
}

// 出生点（v0.16.21）：getSpawn —— 主世界生成器（dim=0）下返回世界出生点方块坐标
HM_EXPORT void hm_spawn(void *g, int *outX, int *outZ)
{
    Pos p = getSpawn((Generator *)g);
    *outX = p.x; *outZ = p.z;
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

// 3D 地形高度图（v0.20.3）：mapApproxHeight 的薄封装。
// 注意水平缩放固定 1:4（x/z/w/h 均为「4 方块一格」的格坐标），
// 输出 outY 为相对高度（1.18+ 为归一化深度值，前端做归一化映射即可），
// outIds 可为 NULL，非空时输出该格群系 id。返回 0 成功、1 不支持/失败。
HM_EXPORT int hm_height_grid(void *g, int x, int z, int w, int h, float *outY, int *outIds)
{
    if (!g || !outY || w <= 0 || h <= 0) return 1;
    return mapApproxHeight(outY, outIds, (const Generator *)g, NULL, x, z, w, h) == 0 ? 0 : 1;
}
