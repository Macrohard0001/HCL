"use strict";
/* ============================================================================
 * HCL World Explorer — main application logic.
 *
 * Layout: Explorer.html (DOM + inline SVG symbols) + explorer.css (tokens)
 *         + this file (all behavior). explorer.js / explorer.wasm stay as-is.
 *
 * Engine contract (emcc build in explorer.js, global cubiomesWasm()):
 *   hm_generator_size() -> bytes            hm_setup2(g, mc, flags, dim, lo, hi)
 *   hm_gen_grid(g, scale, x, y, z, w, h, out) -> 0 ok (w*h int32 biome ids)
 *   hm_biome_at(g, x, y, z)                 hm_structure_v(g, type, rx, rz, ox, oz) -> 0 hit
 *   hm_spawn(g, ox, oz)                     hm_mc_from_string("1.21") -> mc (<=0 fail)
 *   scale=4 -> 1 grid cell = 4x4 blocks; block coords = cell * scale.
 * Structure type ids mirror native/cubiomes finders.h enum & Services
 * CubiomesEngine.cs HmStructures table. Slime chunks ported from
 * Services/SlimeChunkFinder.cs (Java 48-bit LCG, BigInt).
 * ==========================================================================*/
(() => {

/* ============================================================================
 * 1. DATA — biomes (93 entries, verbatim from the wkd palette table),
 *           versions (engine-parseable strings), structure catalog,
 *           icon/dot zoom thresholds (blocks-per-pixel, 1.21.4 group w/ fallbacks)
 * ==========================================================================*/

const BIOMES = [
  {id:37,name:"Badlands",color:"#b85d2a",dimension:0},
  {id:39,name:"Badlands Plateau",color:"#a86d4e",dimension:0},
  {id:168,name:"Bamboo Jungle",color:"#8aa719",dimension:0},
  {id:169,name:"Bamboo Jungle Hills",color:"#697f1a",dimension:0},
  {id:173,name:"Basalt Deltas",color:"#565961",dimension:-1},
  {id:16,name:"Beach",color:"#f0d98a",dimension:0},
  {id:27,name:"Birch Forest",color:"#86be66",dimension:0},
  {id:28,name:"Birch Forest Hills",color:"#6ca95b",dimension:0},
  {id:185,name:"Cherry Grove",color:"#f29ac3",dimension:0},
  {id:46,name:"Cold Ocean",color:"#4a68b1",dimension:0},
  {id:171,name:"Crimson Forest",color:"#9b1f2a",dimension:-1},
  {id:188,name:"Dappled Forest",color:"#df6827",dimension:0},
  {id:29,name:"Dark Forest",color:"#234f2d",dimension:0},
  {id:157,name:"Dark Forest Hills",color:"#335f35",dimension:0},
  {id:49,name:"Deep Cold Ocean",color:"#253a73",dimension:0},
  {id:183,name:"Deep Dark",color:"#0b2b36",dimension:0},
  {id:50,name:"Deep Frozen Ocean",color:"#6478bb",dimension:0},
  {id:48,name:"Deep Lukewarm Ocean",color:"#0b4c8a",dimension:0},
  {id:24,name:"Deep Ocean",color:"#0b2b70",dimension:0},
  {id:47,name:"Deep Warm Ocean",color:"#0f758d",dimension:0},
  {id:2,name:"Desert",color:"#f09a2a",dimension:0},
  {id:17,name:"Desert Hills",color:"#c96f22",dimension:0},
  {id:130,name:"Desert Lakes",color:"#efa64a",dimension:0},
  {id:174,name:"Dripstone Caves",color:"#78685e",dimension:0},
  {id:43,name:"End Barrens",color:"#c9c1df",dimension:1},
  {id:42,name:"End Highlands",color:"#c0bc58",dimension:1},
  {id:41,name:"End Midlands",color:"#d5d28e",dimension:1},
  {id:165,name:"Eroded Badlands",color:"#d57b32",dimension:0},
  {id:132,name:"Flower Forest",color:"#69c95c",dimension:0},
  {id:4,name:"Forest",color:"#2e8a43",dimension:0},
  {id:10,name:"Frozen Ocean",color:"#8299df",dimension:0},
  {id:181,name:"Frozen Peaks",color:"#9ebef4",dimension:0},
  {id:11,name:"Frozen River",color:"#b7ddff",dimension:0},
  {id:160,name:"Giant Spruce Taiga",color:"#58734f",dimension:0},
  {id:161,name:"Giant Spruce Taiga Hills",color:"#465d3f",dimension:0},
  {id:32,name:"Giant Tree Taiga",color:"#706846",dimension:0},
  {id:33,name:"Giant Tree Taiga Hills",color:"#5a563a",dimension:0},
  {id:131,name:"Gravelly Mountains",color:"#8f847b",dimension:0},
  {id:178,name:"Grove",color:"#91c7a8",dimension:0},
  {id:189,name:"Ice Caves",color:"#56f0fa",dimension:0},
  {id:140,name:"Ice Spikes",color:"#84b8ff",dimension:0},
  {id:180,name:"Jagged Peaks",color:"#ecece2",dimension:0},
  {id:21,name:"Jungle",color:"#2fa12c",dimension:0},
  {id:23,name:"Jungle Edge",color:"#78bd44",dimension:0},
  {id:22,name:"Jungle Hills",color:"#358f29",dimension:0},
  {id:45,name:"Lukewarm Ocean",color:"#238bc5",dimension:0},
  {id:175,name:"Lush Caves",color:"#46b83f",dimension:0},
  {id:184,name:"Mangrove Swamp",color:"#3a7a6a",dimension:0},
  {id:177,name:"Meadow",color:"#9fd86d",dimension:0},
  {id:167,name:"Modified Badlands Plateau",color:"#d8a07b",dimension:0},
  {id:162,name:"Modified Gravelly Mountains",color:"#6e7272",dimension:0},
  {id:149,name:"Modified Jungle",color:"#54c239",dimension:0},
  {id:151,name:"Modified Jungle Edge",color:"#83d45b",dimension:0},
  {id:166,name:"Modified Wooded Badlands Plateau",color:"#c08a4e",dimension:0},
  {id:20,name:"Mountain Edge",color:"#a0a4a0",dimension:0},
  {id:3,name:"Mountains",color:"#747b78",dimension:0},
  {id:15,name:"Mushroom Field Shore",color:"#a77fc2",dimension:0},
  {id:14,name:"Mushroom Fields",color:"#c65bb6",dimension:0},
  {id:8,name:"Nether Wastes",color:"#7a2d2a",dimension:-1},
  {id:0,name:"Ocean",color:"#1c5fbd",dimension:0},
  {id:186,name:"Pale Garden",color:"#aeb4bd",dimension:0},
  {id:1,name:"Plains",color:"#8fc64f",dimension:0},
  {id:7,name:"River",color:"#3f76e4",dimension:0},
  {id:35,name:"Savanna",color:"#c6b64d",dimension:0},
  {id:36,name:"Savanna Plateau",color:"#a99950",dimension:0},
  {id:163,name:"Shattered Savanna",color:"#d4c36f",dimension:0},
  {id:164,name:"Shattered Savanna Plateau",color:"#b8a760",dimension:0},
  {id:40,name:"Small End Islands",color:"#252139",dimension:1},
  {id:26,name:"Snowy Beach",color:"#e7dfbf",dimension:0},
  {id:13,name:"Snowy Mountains",color:"#c7ced2",dimension:0},
  {id:179,name:"Snowy Slopes",color:"#d5e5f0",dimension:0},
  {id:30,name:"Snowy Taiga",color:"#79a894",dimension:0},
  {id:31,name:"Snowy Taiga Hills",color:"#5d8e80",dimension:0},
  {id:158,name:"Snowy Taiga Mountains",color:"#5fa99f",dimension:0},
  {id:12,name:"Snowy Tundra",color:"#f3fbfb",dimension:0},
  {id:170,name:"Soul Sand Valley",color:"#60483a",dimension:-1},
  {id:25,name:"Stone Shore",color:"#a89f8a",dimension:0},
  {id:182,name:"Stony Peaks",color:"#9f9578",dimension:0},
  {id:187,name:"Sulfur Caves",color:"#a66a00",dimension:0},
  {id:129,name:"Sunflower Plains",color:"#d6cf49",dimension:0},
  {id:6,name:"Swamp",color:"#6a7039",dimension:0},
  {id:134,name:"Swamp Hills",color:"#586b36",dimension:0},
  {id:5,name:"Taiga",color:"#3b8f7d",dimension:0},
  {id:19,name:"Taiga Hills",color:"#2c7168",dimension:0},
  {id:133,name:"Taiga Mountains",color:"#43a091",dimension:0},
  {id:155,name:"Tall Birch Forest",color:"#9ccc78",dimension:0},
  {id:156,name:"Tall Birch Hills",color:"#7db568",dimension:0},
  {id:9,name:"The End",color:"#3c3557",dimension:1},
  {id:44,name:"Warm Ocean",color:"#28cbd3",dimension:0},
  {id:172,name:"Warped Forest",color:"#2f8a7d",dimension:-1},
  {id:38,name:"Wooded Badlands Plateau",color:"#a97943",dimension:0},
  {id:18,name:"Wooded Hills",color:"#236b36",dimension:0},
  {id:34,name:"Wooded Mountains",color:"#a3a779",dimension:0},
];
const FALLBACK_BIOME_COLOR = [0x63, 0x74, 0x84]; // #637484

/* Engine versions: strings this wasm's str2mc actually parses (<=1.8.9 excluded,
 * aliases of equal output dropped). "1.21" = newest engine gen (Winter Drop). */
const VERSIONS = ["1.21", "1.21.3", "1.21.1", "1.20.6", "1.19.4", "1.19.2", "1.18.2", "1.17.1",
  "1.16.5", "1.16.1", "1.15.2", "1.14.4", "1.13.2", "1.12.2", "1.11.2", "1.10.2", "1.9.4", "1.8.9"];
const LATEST_VERSION = VERSIONS[0];

/** v0.20.4：参考站点在版本下拉里标注地形能力 —— 1.18.2 起為新地形（3D），
 *  更早版本只有地图（Map only），与 wkd.gg 的标注一致。 */
function hasTerrain3d(v) {
  const p = v.split(".").map(x => parseInt(x, 10) || 0), q = [1, 18, 2];
  for (let i = 0; i < 3; i++) {
    if ((p[i] || 0) !== q[i]) return (p[i] || 0) > q[i];
  }
  return true;
}

/* cubiomes MC version enum ints (native biomes.h) for structure-config branching */
const MC_1_8_9 = 11, MC_1_9_4 = 12, MC_1_13_2 = 16, MC_1_15_2 = 18, MC_1_16_1 = 19,
      MC_1_17_1 = 21, MC_1_18_2 = 22, MC_1_19_2 = 23, MC_1_20_6 = 25, MC_1_21_1 = 26,
      MC_1_21_3 = 27;

/* Structure catalog. type = native finders.h StructureType enum (verified against
 * the shipped wasm), color = Services CubiomesEngine.cs HmStructures table,
 * linkId = wkd share-link overlay ids. minMc = engine version gating.
 * Stronghold is NOT enumerable by this engine (StrongholdIter API, no enum id) —
 * omitted per spec rule "don't ship buttons the engine can't back". */
const STRUCTURES = [
  {key:"village",linkId:1,name:"Village",type:5,color:"#e3b566",defaultOn:true,priority:0,minMc:2,dims:[0],rs:(mc)=>mc<=MC_1_17_1?32:34},
  {key:"monument",linkId:4,name:"Ocean Monument",type:8,color:"#4fc3e8",defaultOn:true,priority:2,minMc:MC_1_8_9,dims:[0],rs:()=>32},
  {key:"ancient_city",linkId:6,name:"Ancient City",type:13,color:"#60e0ff",defaultOn:true,priority:3,minMc:MC_1_19_2,dims:[0],rs:()=>24},
  {key:"trial_chambers",linkId:7,name:"Trial Chambers",type:24,color:"#40e0c0",defaultOn:true,priority:4,minMc:MC_1_21_1,dims:[0],rs:()=>34},
  {key:"world_spawn",linkId:32,name:"World Spawn",type:-1,color:"#4ce050",defaultOn:true,priority:5,minMc:2,dims:[0],special:"spawn"},
  {key:"fortress",linkId:19,name:"Nether Fortress",type:18,color:"#c04040",defaultOn:true,priority:6,minMc:MC_1_8_9,dims:[-1],rs:(mc)=>mc<=MC_1_15_2?16:27},
  {key:"bastion",linkId:20,name:"Bastion Remnant",type:19,color:"#e08030",defaultOn:true,priority:7,minMc:MC_1_16_1,dims:[-1],rs:()=>27},
  {key:"end_city",linkId:21,name:"End City",type:20,color:"#e0e0b0",defaultOn:true,priority:8,minMc:MC_1_9_4,dims:[1],rs:()=>20},
  {key:"mansion",linkId:3,name:"Woodland Mansion",type:9,color:"#b07a4c",defaultOn:false,priority:14,minMc:MC_1_13_2-2,dims:[0],rs:()=>80},
  {key:"outpost",linkId:5,name:"Pillager Outpost",type:10,color:"#e2574c",defaultOn:false,priority:15,minMc:MC_1_13_2+1,dims:[0],rs:()=>32},
  {key:"trail_ruins",linkId:8,name:"Trail Ruins",type:23,color:"#d0c090",defaultOn:false,priority:16,minMc:MC_1_20_6,dims:[0],rs:()=>34},
  {key:"desert_pyramid",linkId:9,name:"Desert Pyramid",type:1,color:"#30c0f0",defaultOn:false,priority:17,minMc:MC_1_8_9-5,dims:[0],rs:()=>32},
  {key:"jungle_temple",linkId:10,name:"Jungle Temple",type:2,color:"#30e0a0",defaultOn:false,priority:18,minMc:MC_1_8_9-5,dims:[0],rs:()=>32},
  {key:"swamp_hut",linkId:11,name:"Witch Hut",type:3,color:"#6a50c0",defaultOn:false,priority:19,minMc:MC_1_8_9-4,dims:[0],rs:()=>32},
  {key:"igloo",linkId:12,name:"Igloo",type:4,color:"#40b0e0",defaultOn:false,priority:20,minMc:MC_1_9_4,dims:[0],rs:()=>32},
  {key:"shipwreck",linkId:14,name:"Shipwreck",type:7,color:"#c0a060",defaultOn:false,priority:22,minMc:MC_1_13_2,dims:[0],rs:(mc)=>mc<=MC_1_15_2?16:24},
  {key:"ocean_ruins",linkId:15,name:"Ocean Ruins",type:6,color:"#40c0d0",defaultOn:false,priority:23,minMc:MC_1_13_2,dims:[0],rs:(mc)=>mc<=MC_1_15_2?16:20},
  {key:"buried_treasure",linkId:16,name:"Buried Treasure",type:14,color:"#ffd040",defaultOn:false,priority:24,minMc:MC_1_13_2,dims:[0],rs:()=>1},
  {key:"mineshaft",linkId:17,name:"Mineshaft",type:15,color:"#909090",defaultOn:false,priority:25,minMc:2,dims:[0],rs:()=>1},
  {key:"ruined_portal",linkId:18,name:"Ruined Portal",type:11,color:"#b070e0",defaultOn:false,priority:26,minMc:MC_1_16_1,dims:[0,-1],rs:(mc)=>mc<=MC_1_17_1?25:40},
];
/* search-only variants (UI parity; engine cannot resolve them — noted in report) */
const VARIANTS = {
  village: ["Any", "Plains", "Desert", "Savanna", "Taiga", "Snowy"],
  bastion: ["Any", "Treasure Room", "Bridge", "Hoglin Stables", "Housing Units"],
};

/* Icon/dot visibility thresholds in blocks-per-pixel (bpp = 1/zoom).
 * From the 1.21.4 version group where present; remaining keys fall back to the
 * newest complete group. bpp <= icon -> icon; icon < bpp <= dot -> 6px dot; else hidden. */
const STRUCT_ZOOM = {
  village:{icon:9.19,dot:34.5}, mansion:{icon:74.8,dot:280}, ancient_city:{icon:11.2,dot:39.3},
  trial_chambers:{icon:4.62,dot:17.3}, end_city:{icon:8.62,dot:32.3}, fortress:{icon:5.1,dot:19.1},
  bastion:{icon:5.09,dot:19.1}, monument:{icon:14,dot:49}, outpost:{icon:23.9,dot:89.6},
  trail_ruins:{icon:13.7,dot:51.4}, desert_pyramid:{icon:14,dot:48.8}, jungle_temple:{icon:16.6,dot:58.1},
  swamp_hut:{icon:14.3,dot:50}, igloo:{icon:12.6,dot:44}, shipwreck:{icon:5.64,dot:21.2},
  ocean_ruins:{icon:4.92,dot:18.4}, buried_treasure:{icon:5.27,dot:18.4}, mineshaft:{icon:2.17,dot:8.13},
  ruined_portal:{icon:5.35,dot:20.1}, world_spawn:{icon:1000,dot:1024},
};
const END_ZOOM_FALLBACK = {icon:12, dot:40};

/* per-dimension defaults */
const DIM_INFO = {
  0:  {name:"Overworld", surfaceY:64, yMin:-64, yMax:320},
  "-1":{name:"Nether",    surfaceY:128, yMin:0,  yMax:128},
  1:  {name:"The End",    surfaceY:64, yMin:0,  yMax:256},
};
const WORLD_LIMIT = 299999984;
const TILE_CELLS = 64;            // biome cells per tile edge (chunked rendering)
const TILE_LRU_MAX = 420;
const ENUM_REGION_CAP = 24000;    // max region queries per type per window
const ENUM_TICK_MS = 9;
const GEN_TICK_MS = 16;           // v0.20.1：单帧生成预算 8→16ms（贴合 60fps 帧预算，首屏更快铺满）
const ICON_BUDGET = 500, DOT_BUDGET = 4000;

/* ============================================================================
 * 2. CODEC — wkd.gg compact share link v1 (byte-compatible with
 *            Services/WkdShareLink.cs and the old Explorer.html).
 * flags bit0 bedrock | bit1 labels | bit2 grid | bit3 borders | bit4 dimOthers
 *       | bit5 selection | bit6 structure overlay | bit7 3D
 * ==========================================================================*/

function ulebPush(out, v) {           // v: BigInt >= 0
  v = BigInt(v);
  do { const b = Number(v & 127n); v >>= 7n; out.push(v ? b | 128 : b); } while (v > 0n);
}
function ulebReader(bytes) {
  let i = 0;
  const next = () => { if (i >= bytes.length) throw new Error("eof"); return bytes[i++]; };
  return {
    next,
    uleb() {
      let v = 0n, s = 0n;
      for (;;) { const b = next(); v |= BigInt(b & 127) << s; if (!(b & 128)) return v; s += 7n; if (s > 70n) throw new Error("long"); }
    },
    zig() { const u = this.uleb(); return u % 2n ? -(Number((u + 1n) / 2n)) : Number(u / 2n); },
    zigBig() { const u = this.uleb(); return u % 2n ? -((u + 1n) / 2n) : u / 2n; },
    rest() { return bytes.length - i; },
  };
}
function base64UrlEncode(bytes) {
  let s = "";
  for (const b of bytes) s += String.fromCharCode(b);
  return btoa(s).replace(/\+/g, "-").replace(/\//g, "_").replace(/=+$/, "");
}
function base64UrlDecode(str) {
  let b64 = str.replace(/-/g, "+").replace(/_/g, "/");
  while (b64.length % 4) b64 += "=";
  const bin = atob(b64);
  const out = new Uint8Array(bin.length);
  for (let i = 0; i < bin.length; i++) out[i] = bin.charCodeAt(i);
  return out;
}

/** Encode full app state into a wkd v1 token (without "1." prefix). */
function encodeShareToken(st) {
  const out = [];
  let flags = 0;
  if (st.display.labels) flags |= 2;
  if (st.display.grid) flags |= 4;
  if (st.display.borders) flags |= 8;
  if (st.display.dimOthers) flags |= 16;
  const hasSel = !!(st.selection && st.world);
  if (hasSel) flags |= 32;
  if (st.structures.overlay) flags |= 64;
  out.push(flags);
  const ver = st.world ? st.world.version : LATEST_VERSION;
  ulebPush(out, ver.length);
  for (let k = 0; k < ver.length; k++) out.push(ver.charCodeAt(k));
  const zig = (v) => ulebPush(out, v < 0 ? BigInt(-v - 1) * 2n + 1n : BigInt(v) * 2n);
  const seed = st.world ? st.world.seed : 0n;
  const u = BigInt.asUintN(64, seed);
  const signed = u >= (1n << 63n) ? u - (1n << 64n) : u;
  zigBigPush(out, signed);
  zig(st.world ? st.world.dimension : 0);
  zig(st.world ? st.world.y : DIM_INFO[0].surfaceY);
  zig(Math.round(st.view.x * 1000));
  zig(Math.round(st.view.z * 1000));
  ulebPush(out, BigInt(Math.round(clampZoom(st.view.zoom) * 1e9)));
  if (hasSel) { zig(Math.round(st.selection.x * 1000)); zig(Math.round(st.selection.z * 1000)); }
  const hl = [...st.highlights].sort((a, b) => a - b);
  ulebPush(out, hl.length);
  for (const id of hl) ulebPush(out, id);
  if (st.structures.overlay) {
    const ids = STRUCTURES.filter(s => isTypeOn(st, s.key) && s.linkId).map(s => s.linkId);
    ulebPush(out, ids.length);
    for (const id of ids) ulebPush(out, id);
  }
  return base64UrlEncode(out);
}
function zigBigPush(out, v) { ulebPush(out, v < 0n ? BigInt.asUintN(64, (-v - 1n) * 2n + 1n) : v * 2n); }

/** Decode a wkd v1 payload (text containing ?s=1.<token> or bare token). */
function decodeShareToken(text) {
  const m = /(?:[?&]s=|^)1\.([A-Za-z0-9_-]+)/.exec(String(text).trim());
  if (!m) return null;
  const payload = m[1];
  if (payload.length > 2048 || payload.length % 4 === 1) return null;
  let bytes;
  try { bytes = base64UrlDecode(payload); } catch { return null; }
  if (bytes.length < 3) return null;
  try {
    const r = ulebReader(bytes);
    const flags = r.next();
    const vl = Number(r.uleb());
    if (vl < 1 || vl > 32) return null;
    let version = "";
    for (let k = 0; k < vl; k++) version += String.fromCharCode(r.next());
    if (!/^[\w.-]+$/.test(version) || version === "latest") return null;
    const seedBig = r.zigBig();
    const seed = BigInt.asIntN(64, seedBig);
    const dimension = r.zig();
    const y = r.zig();
    const view = { x: r.zig() / 1000, z: r.zig() / 1000, zoom: Number(r.uleb()) / 1e9 };
    const out = { flags, version, seed, dimension, y, view, selection: null, highlights: [], types: null };
    if (flags & 32) out.selection = { x: r.zig() / 1000, z: r.zig() / 1000 };
    const hn = Number(r.uleb());
    if (hn > 0 && hn < 512) for (let k = 0; k < hn; k++) out.highlights.push(Number(r.uleb()));
    if (flags & 64) {
      const tn = Number(r.uleb());
      if (tn >= 0 && tn < 512) {
        out.types = [];
        for (let k = 0; k < tn; k++) out.types.push(Number(r.uleb()));
      }
    }
    return out;
  } catch { return null; }
}

/* ============================================================================
 * 3. PALETTE / CATALOG — biome lookups, structure helpers, formatting
 * ==========================================================================*/

const BIOME_BY_ID = new Map(BIOMES.map(b => [b.id, b]));
const BIOME_RGB = new Map();
for (const b of BIOMES) {
  const h = b.color;
  BIOME_RGB.set(b.id, [parseInt(h.slice(1, 3), 16), parseInt(h.slice(3, 5), 16), parseInt(h.slice(5, 7), 16)]);
}
function biomeName(id) { const b = BIOME_BY_ID.get(id); return b ? b.name : "Unknown"; }
function biomeRgb(id) { return BIOME_RGB.get(id) || FALLBACK_BIOME_COLOR; }

const STRUCT_BY_KEY = new Map(STRUCTURES.map(s => [s.key, s]));
const LINKID_TO_KEY = new Map(STRUCTURES.filter(s => s.linkId).map(s => [s.linkId, s.key]));
function structureZoom(key, dim) {
  const t = STRUCT_ZOOM[key] || (dim === 1 ? END_ZOOM_FALLBACK : { icon: 12, dot: 40 });
  return t;
}
function fmtInt(n) {
  const neg = n < 0;
  const s = Math.abs(Math.round(n)).toLocaleString("en-US");
  return neg ? "\u2212" + s : s;
}
function fmtCoord(n) { return fmtInt(n); }
function fmtBlocks(n) { return n >= 1000 ? (n / 1000).toLocaleString("en-US", { maximumFractionDigits: 1 }) + " km" : fmtInt(n) + " blocks"; }

/* ============================================================================
 * 4. STATE — app state, localStorage persistence, URL sync
 * ==========================================================================*/

const LS_MAIN = "hcl.we.v1";
const LS_STRUCT = "hcl.we.v1:structures";
const LS_PINS = "hcl.we.v1:pins";

const state = {
  world: null,          // {seed:BigInt, seedStr, version, mc, dimension, y}
  view: { x: 0, z: 0, zoom: 0.5 },
  minZoom: 0.01,
  contexts: {},         // "<ver>|<seed>|<dim>" -> {view,y,selection,highlights}
  display: { theme: "dark", labels: true, borders: true, grid: false, slime: false, dimOthers: false },
  structures: { overlay: true, slime: false, types: {} },
  search: { mode: "biome", biome: 0, originX: null, originZ: null, structKey: "village", vVariant: "Any", bVariant: "Any" },
  selection: null,      // {x,z,biome,struct?} biome=int id, struct=structure name
  highlights: [],       // highlighted biome ids
  pins: [],             // {id,name,x,z}
};

const $ = id => document.getElementById(id);
const clampZoom = z => Math.min(12, Math.max(state.minZoom, z));
const bpp = () => 1 / state.view.zoom;
const ctxKey = w => `${w.version}|${w.seedStr}|${w.dimension}`;

function isTypeOn(st, key) {
  const s = STRUCT_BY_KEY.get(key);
  if (!s) return false;
  return st.structures.types[key] !== undefined ? !!st.structures.types[key] : s.defaultOn;
}
function currentCtxKey() { return state.world ? ctxKey(state.world) : null; }

function saveContext() {
  const key = currentCtxKey();
  if (!key) return;
  state.contexts[key] = {
    view: { x: state.view.x, z: state.view.z, zoom: state.view.zoom },
    y: state.world.y,
    selection: state.selection ? { x: state.selection.x, z: state.selection.z } : null,
    highlights: [...state.highlights],
  };
}
function loadContext(key) {
  const c = state.contexts[key];
  if (!c) return false;
  state.view = { x: clampCam(c.view.x), z: clampCam(c.view.z), zoom: clampZoom(c.view.zoom || 0.5) };
  state.highlights = Array.isArray(c.highlights) ? [...c.highlights] : [];
  state.selection = c.selection ? { ...c.selection } : null;
  return true;
}
const clampCam = v => Math.max(-WORLD_LIMIT, Math.min(WORLD_LIMIT, v));

let saveTimer = 0;
function schedulePersist() {
  clearTimeout(saveTimer);
  saveTimer = setTimeout(persistNow, 250);
}
function persistNow() {
  saveContext();
  try {
    const main = {
      world: state.world ? { seed: state.world.seedStr, version: state.world.version, dimension: state.world.dimension, y: state.world.y } : null,
      view: { x: state.view.x, z: state.view.z, zoom: state.view.zoom },
      contexts: state.contexts,
      display: state.display,
      search: { mode: state.search.mode, biome: state.search.biome, originX: state.search.originX, originZ: state.search.originZ },
    };
    localStorage.setItem(LS_MAIN, JSON.stringify(main));
    localStorage.setItem(LS_STRUCT, JSON.stringify({
      overlay: state.structures.overlay,
      slime: state.display.slime,
      types: state.structures.types,
    }));
    localStorage.setItem(LS_PINS, JSON.stringify(state.pins));
  } catch { /* storage may be unavailable */ }
  try {
    const token = encodeShareToken(state);
    const url = location.pathname + "?s=1." + token;
    history.replaceState(history.state, "", url);
  } catch { /* URL may exceed limits for huge states */ }
}

function restoreState() {
  let main = null;
  try { main = JSON.parse(localStorage.getItem(LS_MAIN) || "null"); } catch { /* ignore */ }
  if (main) {
    if (main.display) Object.assign(state.display, main.display);
    if (main.search) Object.assign(state.search, main.search);
    if (main.contexts && typeof main.contexts === "object") state.contexts = main.contexts;
    if (main.view) state.view = { x: clampCam(main.view.x || 0), z: clampCam(main.view.z || 0), zoom: clampZoom(main.view.zoom || 0.5) };
    if (main.world && main.world.seed !== undefined) {
      state.world = {
        seed: BigInt(main.world.seed), seedStr: String(main.world.seed),
        version: nearestVersion(main.world.version),
        mc: 0, dimension: [0, -1, 1].includes(main.world.dimension) ? main.world.dimension : 0,
        y: Number.isFinite(main.world.y) ? Math.round(main.world.y) : DIM_INFO[0].surfaceY,
      };
    }
  }
  let struct = null;
  try { struct = JSON.parse(localStorage.getItem(LS_STRUCT) || "null"); } catch { /* ignore */ }
  if (struct) {
    state.structures.overlay = struct.overlay !== false;
    if (struct.slime !== undefined) state.display.slime = !!struct.slime;
    if (struct.types && typeof struct.types === "object") state.structures.types = { ...struct.types };
  }
  try { state.pins = JSON.parse(localStorage.getItem(LS_PINS) || "[]") || []; } catch { state.pins = []; }
}

/** URL import: compact ?s= token (full import) or legacy ?seed=&ver=&dim=&y= (world only). */
function importFromUrl() {
  const q = new URLSearchParams(location.search);
  if (q.get("s")) {
    const d = decodeShareToken("?s=" + q.get("s"));
    if (!d) return { error: "The share link could not be read." };
    const note = !VERSIONS.includes(d.version)
      ? `Version ${d.version} is not supported locally — showing with ${nearestVersion(d.version)}.`
      : null;
    state.world = { seed: d.seed, seedStr: d.seed.toString(), version: nearestVersion(d.version),
      mc: 0, dimension: [0, -1, 1].includes(d.dimension) ? d.dimension : 0, y: Math.round(d.y) };
    state.view = { x: clampCam(d.view.x || 0), z: clampCam(d.view.z || 0), zoom: clampZoom(d.view.zoom > 0 ? d.view.zoom : 0.5) };
    state.display.labels = !(d.flags & 2) ? false : state.display.labels;
    state.display.grid = !!(d.flags & 4);
    state.display.borders = !!(d.flags & 8);
    state.display.dimOthers = !!(d.flags & 16);
    state.highlights = d.highlights || [];
    state.selection = d.selection ? { ...d.selection } : null;
    if (d.types) {
      state.structures.overlay = true;
      const on = new Set(d.types.map(id => LINKID_TO_KEY.get(id)).filter(Boolean));
      for (const s of STRUCTURES) state.structures.types[s.key] = on.has(s.key);
    }
    urlImported = true;
    return { note };
  }
  // legacy desktop-entry params
  if (q.get("seed")) {
    const parsed = parseSeedText(q.get("seed"));
    if (!parsed.seed) return { error: parsed.error };
    state.world = {
      seed: parsed.seed, seedStr: parsed.seed.toString(),
      version: nearestVersion(q.get("ver")),
      mc: 0, dimension: q.get("dim") !== null && [-1, 0, 1].includes(+q.get("dim")) ? +q.get("dim") : 0,
      y: q.get("y") !== null ? Math.round(+q.get("y")) : DIM_INFO[0].surfaceY,
    };
    urlImported = true;
    return { note: VERSIONS.includes(q.get("ver")) ? null : `Version ${q.get("ver")} is not supported locally — showing with ${nearestVersion(q.get("ver"))}.` };
  }
  return {};
}

/** v0.19.0.1：就近版本回落 —— 桌面端默认 1.21.4 在 wasm 无效（str2mc→MC_UNDEF），
 *  回落到 1.21.3 而非直接跳 1.21，避免桌面进网页版每次都看到「版本不支持」偏差。 */
function nearestVersion(v) {
  if (VERSIONS.includes(v)) return v;
  const parse = s => s.split(/[._-]/).map(x => parseInt(x, 10) || 0);
  const pv = parse(v);
  const cmp = (a, b) => { const pa = parse(a), pb = parse(b); for (let i = 0; i < 4; i++) { const x = pa[i] || 0, y = pb[i] || 0; if (x !== y) return x > y ? 1 : -1; } return 0; };
  const lower = VERSIONS.filter(c => cmp(c, v) <= 0).sort(cmp);
  return lower[lower.length - 1] || LATEST_VERSION;   // ≤ v 的最大者
}

/** Seed text: numeric (any int64), wkd share link, or Java String.hashCode for text. */function parseSeedText(text) {
  const link = decodeShareToken(text);
  if (link) return { seed: link.seed, version: nearestVersion(link.version), note: true };
  const t = String(text).trim();
  if (/^[+-]?\d{1,19}$/.test(t)) return { seed: BigInt(t) };
  if (t === "") return { error: "Enter a world seed." };
  let h = 0;
  for (let i = 0; i < t.length; i++) h = (Math.imul(31, h) + t.charCodeAt(i)) | 0;
  return { seed: BigInt(h), note: `Text seed hashed to ${h}` };
}
function randomSeed() {
  const buf = new Uint8Array(8);
  (self.crypto || {}).getRandomValues ? crypto.getRandomValues(buf) : buf.fill((Math.random() * 256) | 0);
  let v = 0n;
  for (const b of buf) v = (v << 8n) | BigInt(b);
  return BigInt.asIntN(64, v);
}

/* ============================================================================
 * 5. ENGINE — wasm bindings, tile cache, structure enumeration, spawn
 * ==========================================================================*/

let M = null;              // emcc Module
let genPtr = 0;
let genOut = 0;            // reusable grid output buffer
let genOutCap = 0;
let structOut = 0;         // 2 x int32 out ptrs

function engineInit(mod) {
  M = mod;
  const size = M.ccall("hm_generator_size", "number", [], []);
  genPtr = M._malloc(size);
  structOut = M._malloc(8);
}
function engineSetup(mc, dim, seedBig) {
  const u = BigInt.asUintN(64, seedBig);
  M.ccall("hm_setup2", null, ["number","number","number","number","number","number"],
    [genPtr, mc, 0, dim, Number(u & 0xffffffffn), Number(u >> 32n)]);
}
function mcFromVersion(ver) {
  const mc = M.ccall("hm_mc_from_string", "number", ["string"], [ver]);
  return mc > 0 ? mc : -1;   // str2mc returns MC_UNDEF (0) for unknown — treat as failure
}
function gridInto(scale, x, y, z, w, h, outPtr) {
  return M.ccall("hm_gen_grid", "number",
    ["number","number","number","number","number","number","number","number"],
    [genPtr, scale, x, y, z, w, h, outPtr]);
}
function ensureOutBuf(cells) {
  if (genOutCap < cells * 4) {
    if (genOut) M._free(genOut);
    genOutCap = cells * 4;
    genOut = M._malloc(genOutCap);
  }
  return genOut;
}
// 下界废弃传送门是独立结构类型（cubiomes Ruined_Portal_N=12，区域 25 区块 ≤1.17.1 / 40 区块 1.18+）；
// 主世界 Ruined_Portal=11 恒为 40 区块区域
function structType(s, dim) {
  return s.key === "ruined_portal" && dim === -1 ? 12 : s.type;
}
function structRegionSize(s, mc, dim) {
  if (s.key === "ruined_portal") return dim === -1 && mc <= MC_1_17_1 ? 25 : 40;
  return s.rs(mc);
}
function structureAt(type, rx, rz) {
  const r = M.ccall("hm_structure_v", "number",
    ["number","number","number","number","number"], [genPtr, type, rx, rz, structOut, structOut + 4]);
  if (r !== 0) return null;
  return { x: M.HEAP32[structOut >> 2], z: M.HEAP32[(structOut + 4) >> 2] };
}
function spawnPos() {
  const p = M._malloc(8);
  M.ccall("hm_spawn", null, ["number","number","number"], [genPtr, p, p + 4]);
  const out = { x: M.HEAP32[p >> 2], z: M.HEAP32[(p + 4) >> 2] };
  M._free(p);
  return out;
}
function biomeAtBlock(x, z) {
  if (!state.world) return null;
  return M.ccall("hm_biome_at", "number", ["number","number","number"], [genPtr, x, state.world.y, z]);
}

/* ---- slime chunks (port of Services/SlimeChunkFinder.cs — Java 48-bit LCG) ---- */
const SLIME_MULT = 0x5DEECE66Dn, SLIME_MASK = (1n << 48n) - 1n;
function isSlimeChunk(seedBig, cx, cz) {
  let mixed = seedBig
    + BigInt(Math.imul(Math.imul(cx, cx), 4987142))
    + BigInt(Math.imul(cx, 5947611))
    + BigInt(Math.imul(cz, cz)) * 4392871n
    + BigInt(Math.imul(cz, 389711));
  mixed ^= 987234911n;
  let st = (mixed ^ SLIME_MULT) & SLIME_MASK;
  let bits, val;
  do {
    st = (st * SLIME_MULT + 0xBn) & SLIME_MASK;
    bits = Number(st >> 17n);
    val = bits % 10;
  } while (((bits - val + 9) | 0) < 0);   // Java int overflow retry semantics
  return val === 0;
}

/* ---- tile cache (chunked biome rendering) ---- */
const tiles = new Map();        // "tx:tz" -> {canvas, ids, scale}
let tileScale = 4;
let tileQueue = [];
let worldEpoch = 0;             // bump on world/dim/y change -> invalidates caches

function scaleForBpp(b) { return b <= 5 ? 4 : (b <= 20 ? 16 : 64); }
function tileWorldBlocks() { return TILE_CELLS * tileScale; }

function clearTiles() {
  tiles.clear();
  tileQueue.length = 0;
  worldEpoch++;
  structEnum.clear();
  spawnCache = null;
  slimeTileCache.clear();
}
function tileKey(tx, tz) { return tx + ":" + tz; }

function makeTileCanvas() {
  const c = document.createElement("canvas");
  c.width = TILE_CELLS; c.height = TILE_CELLS;
  return c;
}
function paintTile(tile, ids) {
  const ctx = tile.getContext("2d");
  const img = ctx.createImageData(TILE_CELLS, TILE_CELLS);
  const data = img.data;
  const hl = highlightSet();
  const dimMode = hl.size > 0 && state.display.dimOthers;
  for (let i = 0, p = 0; i < ids.length; i++, p += 4) {
    let rgb = biomeRgb(ids[i]);
    let r = rgb[0], g = rgb[1], b = rgb[2];
    if (hl.size > 0) {
      if (hl.has(ids[i])) { r += (255 - r) * 0.45; g += (255 - g) * 0.45; b += (255 - b) * 0.45; }
      else if (dimMode) { r *= 0.24; g *= 0.26; b *= 0.30; }
    }
    data[p] = r; data[p + 1] = g; data[p + 2] = b; data[p + 3] = 255;
  }
  ctx.putImageData(img, 0, 0);
}
function repaintTilesForHighlight() {
  for (const t of tiles.values()) paintTile(t.canvas, t.ids);
  render.mapDirty = true;
}
const highlightSet = () => new Set(state.highlights);

function viewportTileRange() {
  const vp = viewportRect();
  const tb = tileWorldBlocks();
  const x0 = Math.floor((state.view.x - vp.w / 2 / state.view.zoom) / tb);
  const x1 = Math.floor((state.view.x + vp.w / 2 / state.view.zoom) / tb);
  const z0 = Math.floor((state.view.z - vp.h / 2 / state.view.zoom) / tb);
  const z1 = Math.floor((state.view.z + vp.h / 2 / state.view.zoom) / tb);
  return { x0, x1, z0, z1, tb };
}
let genTickBusy = false;
function tileGenTick() {
  if (!M || !state.world || genTickBusy) return false;
  genTickBusy = true;
  const t0 = performance.now();
  let did = false;
  try {
    while (tileQueue.length && performance.now() - t0 < GEN_TICK_MS) {
      const { tx, tz, epoch } = tileQueue.shift();
      if (epoch !== worldEpoch) continue;
      const key = tileKey(tx, tz);
      if (tiles.has(key)) continue;
      const out = ensureOutBuf(TILE_CELLS * TILE_CELLS);
      const ret = gridInto(tileScale, tx * TILE_CELLS, state.world.y, tz * TILE_CELLS, TILE_CELLS, TILE_CELLS, out);
      if (ret !== 0) continue;
      const ids = new Int32Array(TILE_CELLS * TILE_CELLS);
      ids.set(new Int32Array(M.HEAP32.buffer, out, TILE_CELLS * TILE_CELLS));
      const canvas = makeTileCanvas();
      paintTile(canvas, ids);
      tiles.set(key, { canvas, ids, scale: tileScale });
      if (tiles.size > TILE_LRU_MAX) {
        const first = tiles.keys().next().value;
        tiles.delete(first);
      }
      // v0.20.1 修复：新 tile 就绪必须标记底图重绘 —— 旧代码只置 ovDirty，
      // 而 drawMap 仅在 mapDirty 时执行，于是首帧之后陆续生成的 tile 永远不显示：
      // 表现为地图只有正中一块、其余全黑并卡在 "Preparing the map…"，
      // 直到用户改变窗口尺寸（触发 onViewChanged 置 mapDirty）才突然正常。
      render.mapDirty = true;
      did = true;
    }
  } finally { genTickBusy = false; }
  return did;
}
function planTiles() {
  tileScale = scaleForBpp(bpp());
  tileQueue.length = 0;
  if (!state.world) return;
  const r = viewportTileRange();
  const vcx = state.view.x / r.tb, vcz = state.view.z / r.tb;
  for (let tz = r.z0; tz <= r.z1; tz++)
    for (let tx = r.x0; tx <= r.x1; tx++)
      if (!tiles.has(tileKey(tx, tz))) tileQueue.push({ tx, tz, epoch: worldEpoch });
  tileQueue.sort((a, b) =>
    (Math.abs(a.tx - vcx) + Math.abs(a.tz - vcz)) - (Math.abs(b.tx - vcx) + Math.abs(b.tz - vcz)));
  render.mapDirty = true;
}

/* ---- structure enumeration (window-snapped caches, incremental ticks) ---- */
const structEnum = new Map();    // key -> typeKey -> enum entry
let spawnCache = null;
const enumJobs = [];             // {entry, rows: [[rx,rz]...], idx, epoch}

function worldCacheKey() {
  return state.world ? `${state.world.seedStr}|${state.world.version}|${state.world.mc}|${state.world.dimension}` : "";
}
function enumFor(key) {
  const wk = worldCacheKey();
  if (!structEnum.has(wk)) structEnum.set(wk, new Map());
  const m = structEnum.get(wk);
  if (!m.has(key)) m.set(key, { rect: null, hits: [], pending: null, capped: false });
  return m.get(key);
}
function visibleBlockRange() {
  const vp = viewportRect();
  const halfW = vp.w / 2 / state.view.zoom, halfH = vp.h / 2 / state.view.zoom;
  return {
    x0: clampCam(state.view.x - halfW), x1: clampCam(state.view.x + halfW),
    z0: clampCam(state.view.z - halfH), z1: clampCam(state.view.z + halfH),
  };
}
function planStructures() {
  enumJobs.length = 0;
  if (!state.world || !state.structures.overlay) return;
  const mc = state.world.mc;
  const span = visibleBlockRange();
  for (const s of STRUCTURES) {
    if (!s.dims.includes(state.world.dimension)) continue;
    if (mc < s.minMc) continue;
    const entry = enumFor(s.key);
    entry.capped = false;
    if (s.special === "spawn") continue;
    const th = structureZoom(s.key, state.world.dimension);
    const b = bpp();
    if (b > th.dot) continue;   // hidden at this zoom — drawing is gated in collect/draw, cache stays valid
    const rs = structRegionSize(s, mc, state.world.dimension);
    const cxChunks = b => Math.floor(b / 16 / rs);
    let rx0 = cxChunks(span.x0) - 1, rx1 = cxChunks(span.x1) + 1;
    let rz0 = cxChunks(span.z0) - 1, rz1 = cxChunks(span.z1) + 1;
    // snap to 8-region grid for cache reuse
    rx0 = Math.floor(rx0 / 8) * 8; rx1 = Math.ceil((rx1 + 1) / 8) * 8;
    rz0 = Math.floor(rz0 / 8) * 8; rz1 = Math.ceil((rz1 + 1) / 8) * 8;
    const count = (rx1 - rx0) * (rz1 - rz0);
    if (count > ENUM_REGION_CAP) { entry.capped = true; entry.pending = null; continue; }
    if (entry.rect && entry.rect[0] <= rx0 && entry.rect[1] <= rz0 && entry.rect[2] >= rx1 && entry.rect[3] >= rz1) {
      if (entry.pending) enumJobs.push(entry); // finish pending
      continue;                                 // cache covers viewport
    }
    const rows = [];
    for (let rx = rx0; rx < rx1; rx++) rows.push(rx);
    entry.pending = { rect: [rx0, rz0, rx1, rz1], z0: rz0, z1: rz1, rows, rowIdx: 0, z: rz0, hits: [], epoch: worldEpoch, type: structType(s, state.world.dimension) };
    enumJobs.push(entry);
  }
}
function enumTick() {
  if (!state.world || !enumJobs.length) return false;
  const t0 = performance.now();
  let did = false;
  try {
    while (enumJobs.length && performance.now() - t0 < ENUM_TICK_MS) {
      const entry = enumJobs[0];
      const job = entry.pending;
      if (!job || job.epoch !== worldEpoch) { enumJobs.shift(); continue; }
      const type = job.type;
      while (job.rowIdx < job.rows.length && performance.now() - t0 < ENUM_TICK_MS) {
        const rx = job.rows[job.rowIdx];
        for (; job.z < job.z1; job.z++) {
          const hit = structureAt(type, rx, job.z);
          if (hit) job.hits.push(hit);
        }
        job.z = job.z0;
        job.rowIdx++;
        did = true;
      }
      if (job.rowIdx >= job.rows.length) {
        entry.hits = job.hits;
        entry.rect = job.rect;
        entry.pending = null;
        enumJobs.shift();
        did = true;
      }
    }
  } finally { /* keep going next tick */ }
  return did;
}

/* ============================================================================
 * 6. RENDERER — two canvases: biome tiles + overlay marks; rAF scheduler
 * ==========================================================================*/

const render = {
  mapCanvas: null, mapCtx: null,
  ovCanvas: null, ovCtx: null,
  dpr: 1,
  mapDirty: true, ovDirty: true,
  running: false,
  statusTilePending: false,
};

function viewportRect() {
  const vp = $("mapViewport");
  return { w: vp.clientWidth, h: vp.clientHeight };
}
let _lastVpW = 0, _lastVpH = 0;
function resizeCanvases() {
  const vp = viewportRect();
  render.dpr = Math.min(window.devicePixelRatio || 1, 2);
  for (const [canvas, ctx] of [[render.mapCanvas, render.mapCtx], [render.ovCanvas, render.ovCtx]]) {
    const w = Math.max(1, Math.round(vp.w * render.dpr));
    const h = Math.max(1, Math.round(vp.h * render.dpr));
    if (canvas.width !== w || canvas.height !== h) { canvas.width = w; canvas.height = h; }
    ctx.setTransform(render.dpr, 0, 0, render.dpr, 0, 0);
    ctx.imageSmoothingEnabled = false;
  }
  state.minZoom = Math.min(12, Math.max(vp.w, vp.h) / 105000);
  state.view.zoom = clampZoom(state.view.zoom);
  // v0.20.1 修复：首次布局时 mapViewport 可能还没有真实尺寸（CSS grid 尚未完成布局），
  // 此时 planTiles() 只按 1 个 tile 规划，之后没有任何重排时机 —— 表现为
  // 地图只有正中一小块彩色、其余全黑并永远停在 "Preparing the map…"
  // （必须手动改变窗口大小才恢复）。视口尺寸一旦变化就重排一次即可自愈。
  const changed = vp.w !== _lastVpW || vp.h !== _lastVpH;
  _lastVpW = vp.w; _lastVpH = vp.h;
  if (changed && state.world && M && typeof planTiles === "function") planTiles();
}
function blockToScreen(x, z) {
  const vp = viewportRect();
  return {
    x: (x - state.view.x) * state.view.zoom + vp.w / 2,
    z: (z - state.view.z) * state.view.zoom + vp.h / 2,
  };
}
function screenToBlock(px, pz) {
  const vp = viewportRect();
  return {
    x: (px - vp.w / 2) / state.view.zoom + state.view.x,
    z: (pz - vp.h / 2) / state.view.zoom + state.view.z,
  };
}

function drawMap() {
  const ctx = render.mapCtx;
  const vp = viewportRect();
  const css = getComputedStyle(document.body);
  ctx.fillStyle = css.getPropertyValue("--map-outside") || "#141517";
  ctx.fillRect(0, 0, vp.w, vp.h);
  if (!state.world) return;
  const r = viewportTileRange();
  const tb = r.tb;
  let pending = 0;
  for (let tz = r.z0; tz <= r.z1; tz++) {
    for (let tx = r.x0; tx <= r.x1; tx++) {
      const t = tiles.get(tileKey(tx, tz));
      const sx = (tx * tb - state.view.x) * state.view.zoom + vp.w / 2;
      const sz = (tz * tb - state.view.z) * state.view.zoom + vp.h / 2;
      const w = tb * state.view.zoom + 1;
      if (t) ctx.drawImage(t.canvas, sx, sz, w, w);
      else pending++;
    }
  }
  render.statusTilePending = pending > 0;
  drawBorders(ctx, vp, r, tb);
  drawLabels(ctx, vp, r, tb);
}

function tileIdsAt(tx, tz) { const t = tiles.get(tileKey(tx, tz)); return t ? t.ids : null; }

function drawBorders(ctx, vp, r, tb) {
  if (!state.display.borders) return;
  const b = bpp();
  if (b > 5) return;
  const alpha = b >= 2 ? 1 : Math.max(0.15, (5 - b) / 3);
  ctx.strokeStyle = `rgba(10,14,18,${(0.55 * alpha).toFixed(3)})`;
  ctx.lineWidth = 1;
  drawBorderSegments(ctx, vp);
  void r; void tb;
}
function drawBorderSegments(ctx, vp) {
  const cellPx = tileScale * state.view.zoom;
  if (cellPx < 0.75) return;
  const leftX = state.view.x - vp.w / 2 / state.view.zoom;
  const topZ = state.view.z - vp.h / 2 / state.view.zoom;
  const c0x = Math.floor(leftX / tileScale), c0z = Math.floor(topZ / tileScale);
  const ncx = Math.ceil(vp.w / cellPx) + 1, ncz = Math.ceil(vp.h / cellPx) + 1;
  const idsOf = (cx, cz) => {
    const t = tiles.get(tileKey(Math.floor(cx / TILE_CELLS), Math.floor(cz / TILE_CELLS)));
    if (!t) return undefined;
    return t.ids[(cz - Math.floor(cz / TILE_CELLS) * TILE_CELLS) * TILE_CELLS + (cx - Math.floor(cx / TILE_CELLS) * TILE_CELLS)];
  };
  ctx.beginPath();
  for (let cz = c0z; cz <= c0z + ncz; cz++) {
    for (let cx = c0x; cx <= c0x + ncx; cx++) {
      const a = idsOf(cx, cz);
      if (a === undefined) continue;
      const rx = idsOf(cx + 1, cz), dz = idsOf(cx, cz + 1);
      const sx = ((cx + 1) * tileScale - leftX) * state.view.zoom;
      const szz = ((cz + 1) * tileScale - topZ) * state.view.zoom;
      if (rx !== undefined && rx !== a) { ctx.moveTo(sx, szz - cellPx); ctx.lineTo(sx, szz); }
      if (dz !== undefined && dz !== a) { ctx.moveTo(sx - cellPx, szz); ctx.lineTo(sx, szz); }
    }
  }
  ctx.stroke();
}

function drawLabels(ctx, vp, r, tb) {
  if (!state.display.labels) return;
  const b = bpp();
  if (b > 2.2) return;
  const cellPx = tileScale * state.view.zoom;
  // v0.20.2：原阈值 cellPx<6 会让默认视口（cellPx=2）下群系名完全不显示 ——
  // 参考站点的地图上是常驻群系名文字的，这里放宽到 1.6 并按屏幕像素定距。
  if (cellPx < 1.6) return;
  ctx.font = "600 11.5px 'Segoe UI', system-ui, sans-serif";
  ctx.textAlign = "center";
  ctx.textBaseline = "middle";
  ctx.lineJoin = "round";
  const idsOf = (cx, cz) => {
    const t = tiles.get(tileKey(Math.floor(cx / TILE_CELLS), Math.floor(cz / TILE_CELLS)));
    if (!t) return undefined;
    return t.ids[(cz - Math.floor(cz / TILE_CELLS) * TILE_CELLS) * TILE_CELLS + (cx - Math.floor(cx / TILE_CELLS) * TILE_CELLS)];
  };
  const leftX = state.view.x - vp.w / 2 / state.view.zoom;
  const topZ = state.view.z - vp.h / 2 / state.view.zoom;
  const stepPx = 96;                        // 与参考站点相近的标签密度
  const half = Math.max(1, Math.round((stepPx / 2) / cellPx * 0.55));
  for (let sy = stepPx / 2; sy < vp.h; sy += stepPx) {
    for (let sx = stepPx / 2; sx < vp.w; sx += stepPx) {
      const wx = leftX + sx / state.view.zoom;
      const wz = topZ + sy / state.view.zoom;
      const cx = Math.floor(wx / tileScale), cz = Math.floor(wz / tileScale);
      const a = idsOf(cx, cz);
      if (a === undefined) continue;
      const n1 = idsOf(cx + half, cz), n2 = idsOf(cx - half, cz), n3 = idsOf(cx, cz + half), n4 = idsOf(cx, cz - half);
      if (n1 === a && n2 === a && n3 === a && n4 === a) {
        const name = biomeName(a);
        // v0.20.2：深色字 + 浅色描边（浅色群系上也可读），贴近参考站点的地图标签观感
        ctx.strokeStyle = "rgba(246,250,252,.72)";
        ctx.lineWidth = 3;
        ctx.strokeText(name, sx, sy);
        ctx.fillStyle = "rgba(18,24,30,.92)";
        ctx.fillText(name, sx, sy);
      }
    }
  }
  void r; void tb;
}

/* ---- overlay layer ---- */
const slimeTileCache = new Map();   // "tx:tz" (32x32-chunk tiles of 512 blocks)

function slimeForChunk(seedBig, cx, cz) { return isSlimeChunk(seedBig, cx, cz); }

function slimeTileFor(tx, tz) {
  // one tile = 32x32 chunks = 512 blocks, bitmap 128px (4px per chunk)
  const key = tx + ":" + tz;
  let c = slimeTileCache.get(key);
  if (c) return c;
  c = document.createElement("canvas");
  c.width = 128; c.height = 128;
  const ctx = c.getContext("2d");
  ctx.fillStyle = "#44bb44";
  const seed = state.world.seed;
  for (let cz = 0; cz < 32; cz++)
    for (let cx = 0; cx < 32; cx++)
      if (isSlimeChunk(seed, tx * 32 + cx, tz * 32 + cz)) ctx.fillRect(cx * 4, cz * 4, 4, 4);
  if (slimeTileCache.size > 300) slimeTileCache.delete(slimeTileCache.keys().next().value);
  slimeTileCache.set(key, c);
  return c;
}

function collectVisibleStructures() {
  // returns array of {name,color,x,z,key,kind} sorted by priority ascending
  const out = [];
  if (!state.world || !state.structures.overlay) return out;
  const mc = state.world.mc;
  const span = visibleBlockRange();
  for (const s of STRUCTURES) {
    if (!s.dims.includes(state.world.dimension)) continue;
    if (mc < s.minMc) continue;
    if (!isTypeOn(state, s.key)) continue;
    const th = structureZoom(s.key, state.world.dimension);
    const b = bpp();
    if (b > th.dot) continue;
    if (s.special === "spawn") {
      if (!spawnCache) { try { spawnCache = spawnPos(); } catch { spawnCache = null; } }
      if (spawnCache) out.push({ ...s, x: spawnCache.x, z: spawnCache.z, kind: "icon", name: s.name });
      continue;
    }
    const entry = enumFor(s.key);
    for (const h of entry.hits) {
      if (h.x < span.x0 - 64 || h.x > span.x1 + 64 || h.z < span.z0 - 64 || h.z > span.z1 + 64) continue;
      out.push({ key: s.key, name: s.name, color: s.color, priority: s.priority, x: h.x, z: h.z, kind: b <= th.icon ? "icon" : "dot" });
    }
  }
  out.sort((a, b2) => a.priority - b2.priority);
  return out;
}

function drawOverlay() {
  const ctx = render.ovCtx;
  const vp = viewportRect();
  ctx.clearRect(0, 0, vp.w, vp.h);
  const css = getComputedStyle(document.body);

  if (state.world) {
    drawSlime(ctx, vp);
    drawGrid(ctx, vp);
    drawSearchRing(ctx, vp);
    drawStructures(ctx, vp);
    drawPins(ctx);
    drawSelection(ctx, vp);
  }
  void css;
}

function drawSlime(ctx, vp) {
  if (!state.display.slime || state.world.dimension !== 0) return;
  const chunkPx = 16 * state.view.zoom;
  if (chunkPx < 4) { statusHint("Zoom in to see slime chunks"); return; }
  const leftX = state.view.x - vp.w / 2 / state.view.zoom;
  const topZ = state.view.z - vp.h / 2 / state.view.zoom;
  ctx.save();
  ctx.globalAlpha = 0.65;
  if (chunkPx < 8) {
    const tb = 512;
    const x0 = Math.floor(leftX / tb), x1 = Math.floor((leftX + vp.w / state.view.zoom) / tb);
    const z0 = Math.floor(topZ / tb), z1 = Math.floor((topZ + vp.h / state.view.zoom) / tb);
    for (let tz = z0; tz <= z1; tz++)
      for (let tx = x0; tx <= x1; tx++) {
        const bmp = slimeTileFor(tx, tz);
        const sx = (tx * tb - leftX) * state.view.zoom;
        const sz = (tz * tb - topZ) * state.view.zoom;
        const w = tb * state.view.zoom + 1;
        ctx.imageSmoothingEnabled = false;
        ctx.drawImage(bmp, sx, sz, w, w);
        ctx.strokeStyle = "#338833";
        ctx.lineWidth = 1;
        ctx.strokeRect(sx, sz, w, w);
      }
  } else {
    const c0x = Math.floor(leftX / 16), c0z = Math.floor(topZ / 16);
    const ncx = Math.ceil(vp.w / chunkPx) + 1, ncz = Math.ceil(vp.h / chunkPx) + 1;
    ctx.fillStyle = "#44bb44";
    ctx.strokeStyle = "#338833";
    ctx.lineWidth = 1;
    for (let cz = c0z; cz <= c0z + ncz; cz++)
      for (let cx = c0x; cx <= c0x + ncx; cx++)
        if (isSlimeChunk(state.world.seed, cx, cz)) {
          const sx = (cx * 16 - leftX) * state.view.zoom;
          const sz = (cz * 16 - topZ) * state.view.zoom;
          ctx.fillRect(sx, sz, chunkPx, chunkPx);
          ctx.strokeRect(sx + .5, sz + .5, chunkPx - 1, chunkPx - 1);
        }
  }
  ctx.restore();
}

function gridStep() {
  const z = state.view.zoom;
  if (z >= 1.5) return 16;
  if (z >= 0.2) return 128;
  if (z >= 0.04) return 512;
  if (z >= 0.01) return 2048;
  if (z >= 0.0025) return 8192;
  return 32768;
}
function drawGrid(ctx, vp) {
  if (!state.display.grid) { gridHintUpdate(); return; }
  gridHintUpdate();
  const step = gridStep();
  const leftX = state.view.x - vp.w / 2 / state.view.zoom;
  const topZ = state.view.z - vp.h / 2 / state.view.zoom;
  const wBlocks = vp.w / state.view.zoom, hBlocks = vp.h / state.view.zoom;
  ctx.strokeStyle = "rgba(16,35,49,0.5)";  // #10233180-ish
  ctx.lineWidth = 1;
  ctx.beginPath();
  for (let x = Math.ceil(leftX / step) * step; x <= leftX + wBlocks; x += step) {
    const sx = (x - leftX) * state.view.zoom;
    ctx.moveTo(sx, 0); ctx.lineTo(sx, vp.h);
  }
  for (let z = Math.ceil(topZ / step) * step; z <= topZ + hBlocks; z += step) {
    const sy = (z - topZ) * state.view.zoom;
    ctx.moveTo(0, sy); ctx.lineTo(vp.w, sy);
  }
  ctx.stroke();
}
function gridHintUpdate() {
  const el = $("gridHint");
  if (!el) return;
  const step = gridStep();
  el.textContent = step === 16
    ? "One chunk per cell · 16 blocks"
    : `${fmtInt(step / 16)} chunks per cell edge · zoom in for individual chunks`;
}

function drawStructures(ctx, vp) {
  const list = collectVisibleStructures();
  let icons = 0, dots = 0, budgetHit = false;
  const isTouch = matchMedia("(pointer: coarse)").matches;
  // dots first (below icons), order already priority-ascending
  for (const pass of ["dot", "icon"]) {
    for (const s of list) {
      const kind = s.kind === "icon" ? "icon" : (bpp() <= (structureZoom(s.key, state.world.dimension).icon) ? "icon" : "dot");
      if (kind !== pass) continue;
      const p = blockToScreen(s.x, s.z);
      if (p.x < -30 || p.z < -30 || p.x > vp.w + 30 || p.z > vp.h + 30) continue;
      if (pass === "icon") {
        if (icons >= ICON_BUDGET) { budgetHit = true; continue; }
        icons++;
        drawStructIcon(ctx, p.x, p.z, s);
      } else {
        if (dots >= DOT_BUDGET) { budgetHit = true; continue; }
        dots++;
        const d = isTouch ? 12 : 6;
        ctx.fillStyle = s.color;
        ctx.strokeStyle = "#11161b";
        ctx.lineWidth = 1.5;
        ctx.beginPath();
        ctx.rect(p.x - d / 2, p.z - d / 2, d, d);
        ctx.fill();
        ctx.stroke();
      }
    }
  }
  setBudgetHint(budgetHit);
}

function drawStructIcon(ctx, px, pz, s) {
  const size = 16;
  // v0.20.4：参考站点结构图标为 20px 方格 —— 以 16px 绘制后整体放大 1.25 倍
  ctx.save();
  ctx.translate(px, pz);
  ctx.scale(1.25, 1.25);
  const x = -size / 2, z = -size / 2;
  const k = String(s.key || "");
  // v0.20.2：彩色圆角底 + 白色象形符号（此前深色底把结构色压暗，远处看只是黑块）
  ctx.fillStyle = "rgba(10,14,18,.55)";
  ctx.beginPath();
  if (ctx.roundRect) ctx.roundRect(x - 2, z - 2, size + 4, size + 4, 5); else ctx.rect(x - 2, z - 2, size + 4, size + 4);
  ctx.fill();
  ctx.fillStyle = s.color;
  ctx.beginPath();
  if (ctx.roundRect) ctx.roundRect(x, z, size, size, 4); else ctx.rect(x, z, size, size);
  ctx.fill();
  ctx.fillStyle = "rgba(255,255,255,.95)";
  const cx = 0, cz = 0;
  const shape = k.indexOf("village") >= 0 ? "house"
    : k.indexOf("monument") >= 0 ? "temple"
    : (k.indexOf("fortress") >= 0 || k.indexOf("stronghold") >= 0 || k.indexOf("bastion") >= 0) ? "tower"
    : k.indexOf("mansion") >= 0 ? "mansion"
    : k.indexOf("shipwreck") >= 0 ? "boat"
    : (k.indexOf("portal") >= 0) ? "portal"
    : (k.indexOf("city") >= 0) ? "city"
    : (k.indexOf("temple") >= 0 || k.indexOf("pyramid") >= 0) ? "pyramid"
    : k === "world_spawn" ? "spawn" : "dot";
  ctx.lineWidth = 1.4;
  ctx.strokeStyle = "rgba(255,255,255,.75)";
  if (shape === "house" || shape === "mansion") {
    const w = shape === "mansion" ? 11 : 8, h = shape === "mansion" ? 6 : 5;
    ctx.fillRect(cx - w / 2, cz - 1, w, h);
    ctx.beginPath();
    ctx.moveTo(cx - w / 2 - 1.5, cz - 1); ctx.lineTo(cx, cz - 6); ctx.lineTo(cx + w / 2 + 1.5, cz - 1);
    ctx.closePath(); ctx.fill();
  } else if (shape === "pyramid" || shape === "temple") {
    ctx.beginPath();
    ctx.moveTo(cx, cz - 6); ctx.lineTo(cx + 6, cz + 5); ctx.lineTo(cx - 6, cz + 5);
    ctx.closePath(); ctx.fill();
    ctx.strokeStyle = "rgba(0,0,0,.35)"; ctx.beginPath();
    ctx.moveTo(cx, cz - 6); ctx.lineTo(cx, cz + 5); ctx.stroke();
  } else if (shape === "tower") {
    ctx.fillRect(cx - 4.5, cz - 5, 9, 10);
    ctx.fillStyle = "rgba(10,14,18,.85)";
    ctx.fillRect(cx - 4.5, cz - 5, 2.2, 2.2);
    ctx.fillRect(cx + 2.3, cz - 5, 2.2, 2.2);
  } else if (shape === "boat") {
    ctx.beginPath();
    ctx.moveTo(cx - 6, cz - 1); ctx.lineTo(cx + 6, cz - 1);
    ctx.lineTo(cx + 3.5, cz + 4.5); ctx.lineTo(cx - 3.5, cz + 4.5);
    ctx.closePath(); ctx.fill();
    ctx.strokeStyle = "rgba(255,255,255,.8)";
    ctx.beginPath(); ctx.moveTo(cx, cz - 1); ctx.lineTo(cx, cz - 6); ctx.stroke();
  } else if (shape === "portal") {
    ctx.lineWidth = 2.6;
    ctx.strokeStyle = s.color;
    ctx.beginPath();
    ctx.moveTo(cx - 4, cz + 5); ctx.lineTo(cx - 4, cz - 3);
    ctx.lineTo(cx + 4, cz - 3); ctx.lineTo(cx + 4, cz + 5);
    ctx.stroke();
  } else if (shape === "city") {
    ctx.fillRect(cx - 6, cz, 4, 5); ctx.fillRect(cx - 1, cz - 3, 4, 8); ctx.fillRect(cx + 4, cz + 1, 3, 4);
  } else if (shape === "spawn") {
    ctx.strokeStyle = "#ffffff"; ctx.lineWidth = 1.6;
    ctx.beginPath();
    ctx.moveTo(cx - 4, cz - 4); ctx.lineTo(cx + 4, cz + 4);
    ctx.moveTo(cx + 4, cz - 4); ctx.lineTo(cx - 4, cz + 4);
    ctx.stroke();
    ctx.restore();
    return;
  } else {
    ctx.beginPath(); ctx.arc(cx, cz, 3.4, 0, Math.PI * 2); ctx.fill();
  }
  ctx.strokeStyle = "rgba(255,255,255,.55)";
  ctx.lineWidth = 1.2;
  ctx.beginPath(); ctx.arc(cx, cz, 2, 0, Math.PI * 2); ctx.stroke();
  ctx.restore();
}

function drawPins(ctx) {
  for (const pin of state.pins) {
    const p = blockToScreen(pin.x, pin.z);
    drawPinShape(ctx, p.x, p.z);
  }
}
function drawPinShape(ctx, px, pz) {
  ctx.save();
  ctx.translate(px, pz);
  const css = getComputedStyle(document.body);
  ctx.fillStyle = css.getPropertyValue("--accent-strong") || "#1f9ce8";
  ctx.strokeStyle = "rgba(10,14,18,.9)";
  ctx.lineWidth = 1.4;
  ctx.beginPath();
  ctx.moveTo(0, 2);
  ctx.bezierCurveTo(-7, -5, -6.5, -13, 0, -13);
  ctx.bezierCurveTo(6.5, -13, 7, -5, 0, 2);
  ctx.closePath();
  ctx.fill();
  ctx.stroke();
  ctx.fillStyle = "#fff";
  ctx.beginPath();
  ctx.arc(0, -8.2, 2.1, 0, Math.PI * 2);
  ctx.fill();
  ctx.restore();
}

function drawSearchRing(ctx, vp) {
  const job = (biomeJob && biomeJob.running && biomeJob.showRing) ? biomeJob
    : (findJob && findJob.running && findJob.showRing ? findJob : null);
  if (!job) return;
  const p = blockToScreen(job.origin.x, job.origin.z);
  const rpx = job.radius * state.view.zoom;
  if (rpx < 2 || rpx > Math.max(vp.w, vp.h) * 6) return;
  ctx.strokeStyle = "rgba(255,255,255,.65)";
  ctx.setLineDash([6, 6]);
  ctx.lineWidth = 1.5;
  ctx.beginPath();
  ctx.arc(p.x, p.z, rpx, 0, Math.PI * 2);
  ctx.stroke();
  ctx.setLineDash([]);
}

function drawSelection(ctx, vp) {
  const sel = state.selection;
  if (!sel) return;
  const p = blockToScreen(sel.x, sel.z);
  if (p.x < -40 || p.z < -40 || p.x > vp.w + 40 || p.z > vp.h + 40) return;
  const r = 10;                 // 20px box
  ctx.lineWidth = 5;
  ctx.strokeStyle = "rgba(10,14,18,.9)";
  reticlePath(ctx, p.x, p.z, r);
  ctx.stroke();
  ctx.lineWidth = 2;
  ctx.strokeStyle = "#ffffff";
  reticlePath(ctx, p.x, p.z, r);
  ctx.stroke();
}
function reticlePath(ctx, x, z, r) {
  const a = 6;
  ctx.beginPath();
  ctx.moveTo(x - r, z - r + a); ctx.lineTo(x - r, z - r); ctx.lineTo(x - r + a, z - r);
  ctx.moveTo(x + r - a, z - r); ctx.lineTo(x + r, z - r); ctx.lineTo(x + r, z - r + a);
  ctx.moveTo(x + r, z + r - a); ctx.lineTo(x + r, z + r); ctx.lineTo(x + r - a, z + r);
  ctx.moveTo(x - r + a, z + r); ctx.lineTo(x - r, z + r); ctx.lineTo(x - r, z + r - a);
}

/* ---- rAF scheduler ---- */
function frame() {
  render.running = false;
  const active = tileGenTick() | enumTick() | (findJob && findJob.tick ? findJob.tick() : 0) | (biomeJob && biomeJob.tick ? biomeJob.tick() : 0);
  if (render.mapDirty) { render.mapDirty = false; drawMap(); }
  if (render.ovDirty || active) { render.ovDirty = false; drawOverlay(); }
  updateMapStatus();
  if (active || render.mapDirty || render.ovDirty) startFrame();
}
function startFrame() {
  if (!render.running) { render.running = true; requestAnimationFrame(frame); }
}
function invalidate(ovOnly) {
  if (ovOnly) render.ovDirty = true; else render.mapDirty = true;
  startFrame();
}
let statusClearTimer = 0;
function updateMapStatus() {
  const el = $("mapStatus");
  if (render.statusTilePending && state.world && !el.dataset.sticky) {
    clearTimeout(statusClearTimer);
    if (el.textContent !== "Preparing the map…") el.textContent = "Preparing the map…";
    return;
  }
  if (el.textContent === "Preparing the map…" && !el.dataset.sticky && !el.dataset.hint) {
    if (!statusClearTimer) {
      statusClearTimer = setTimeout(() => { statusClearTimer = 0; el.textContent = ""; }, 350);
    }
  }
}
function setMapStatus(msg, sticky) {
  const el = $("mapStatus");
  if (sticky) el.dataset.sticky = "1"; else delete el.dataset.sticky;
  clearTimeout(statusClearTimer);
  statusClearTimer = 0;
  el.textContent = msg || "";
}
let statusHintTimer = 0, statusHintText = "";
function statusHint(msg) {
  const el = $("mapStatus");
  if (el.dataset.sticky || el.textContent === "Preparing the map…") return;
  el.dataset.hint = "1";
  statusHintText = msg;
  if (el.textContent !== msg) el.textContent = msg;
  clearTimeout(statusHintTimer);
  statusHintTimer = setTimeout(() => {
    statusHintTimer = 0;
    delete el.dataset.hint;
    if (el.textContent === statusHintText) el.textContent = "";
  }, 2500);
}
let budgetHintTimer = 0;
function setBudgetHint(hit) {
  if (!hit) return;
  clearTimeout(budgetHintTimer);
  budgetHintTimer = setTimeout(() => statusHint("Structure display limit reached — zoom in to see more"), 60);
}

/* ============================================================================
 * 7. INTERACTIONS — pointer drag + inertia, wheel anchor zoom, pinch,
 *                   keyboard, hover chip, click-choose
 * ==========================================================================*/

const drag = {
  active: false, moved: false, captured: false,
  px: 0, py: 0,
  vx: 0, vz: 0,                   // blocks per second (inertia)
  history: [],                    // [t, x, z]
  pointers: new Map(),            // pointerId -> {x,y} viewport-relative
  pinch: null,                    // {dist, cx, cz}
};

function onViewChanged(replan) {
  state.view.x = clampCam(state.view.x);
  state.view.z = clampCam(state.view.z);
  state.view.zoom = clampZoom(state.view.zoom);
  updateReadouts();
  render.mapDirty = true;
  render.ovDirty = true;
  if (replan) { planTiles(); planStructures(); }
  startFrame();
  schedulePersist();
}

function initInteractions() {
  const vp = $("mapViewport");
  const ov = render.ovCanvas;

  /* ---- wheel: anchored zoom ---- */
  vp.addEventListener("wheel", (e) => {
    e.preventDefault();
    const rect = vp.getBoundingClientRect();
    const px = e.clientX - rect.left, pz = e.clientY - rect.top;
    const dy = Math.max(-160, Math.min(160, e.deltaY));
    zoomAt(px, pz, Math.exp(-dy * 0.003));
  }, { passive: false });

  /* ---- pointer: drag / pinch / click ---- */
  ov.addEventListener("pointerdown", (e) => {
    if (e.button !== 0 && e.pointerType === "mouse") return;
    ov.focus({ preventScroll: true });
    ov.setPointerCapture(e.pointerId);
    stopInertia();
    const rect = vp.getBoundingClientRect();
    drag.pointers.set(e.pointerId, { x: e.clientX - rect.left, y: e.clientY - rect.top });
    if (drag.pointers.size === 2) {
      const [a, b] = [...drag.pointers.values()];
      drag.active = false; drag.moved = true;   // second finger cancels click
      drag.pinch = {
        dist: Math.hypot(a.x - b.x, a.y - b.y),
        cx: (a.x + b.x) / 2, cz: (a.y + b.y) / 2,
      };
    } else if (drag.pointers.size === 1) {
      drag.active = true; drag.moved = false;
      drag.px = e.clientX - rect.left; drag.py = e.clientY - rect.top;
      drag.lastT = performance.now();
      drag.history = [[drag.lastT, drag.px, drag.py]];
    }
  });
  ov.addEventListener("pointermove", (e) => {
    const rect = vp.getBoundingClientRect();
    const px = e.clientX - rect.left, pz = e.clientY - rect.top;
    if (drag.pointers.has(e.pointerId)) drag.pointers.set(e.pointerId, { x: px, y: pz });
    if (drag.pointers.size >= 2 && drag.pinch) {
      const [a, b] = [...drag.pointers.values()];
      const dist = Math.hypot(a.x - b.x, a.y - b.y);
      const cx = (a.x + b.x) / 2, cz = (a.y + b.y) / 2;
      // pan by midpoint movement
      state.view.x -= (cx - drag.pinch.cx) / state.view.zoom;
      state.view.z -= (cz - drag.pinch.cz) / state.view.zoom;
      // zoom around midpoint
      if (dist > 0 && drag.pinch.dist > 0) {
        const wx = (cx - vp.clientWidth / 2) / state.view.zoom + state.view.x;
        const wz = (cz - vp.clientHeight / 2) / state.view.zoom + state.view.z;
        state.view.zoom = clampZoom(state.view.zoom * (dist / drag.pinch.dist));
        state.view.x = clampCam(wx - (cx - vp.clientWidth / 2) / state.view.zoom);
        state.view.z = clampCam(wz - (cz - vp.clientHeight / 2) / state.view.zoom);
      }
      drag.pinch = { dist, cx, cz };
      onViewChanged(true);
      return;
    }
    if (drag.active) {
      const dx = px - drag.px, dz = pz - drag.py;
      if (Math.abs(dx) + Math.abs(dz) > 4) drag.moved = true;
      if (drag.moved) {
        vp.classList.add("panning");
        state.view.x -= dx / state.view.zoom;
        state.view.z -= dz / state.view.zoom;
        const t = performance.now();
        drag.history.push([t, px, pz]);
        while (drag.history.length && t - drag.history[0][0] > 80) drag.history.shift();
        onViewChanged(false);
      }
      drag.px = px; drag.py = pz;
      return;
    }
    hoverMove(px, pz);
  });
  const endPointer = (e) => {
    drag.pointers.delete(e.pointerId);
    if (drag.pointers.size < 2) drag.pinch = null;
    if (drag.pointers.size === 1) {
      const [rest] = [...drag.pointers.values()];
      drag.active = true; drag.moved = true;
      drag.px = rest.x; drag.py = rest.y;
      drag.history = [[performance.now(), rest.x, rest.y]];
      return;
    }
    if (!drag.active) return;
    drag.active = false;
    vp.classList.remove("panning");
    if (drag.moved) {
      // fling: velocity from the last 80ms
      const t = performance.now();
      drag.history.push([t, drag.px, drag.py]);
      while (drag.history.length && t - drag.history[0][0] > 80) drag.history.shift();
      if (drag.history.length >= 2 && !matchMedia("(prefers-reduced-motion: reduce)").matches) {
        const a = drag.history[0], b = drag.history[drag.history.length - 1];
        const dt = (b[0] - a[0]) / 1000;
        if (dt > 0.01) {
          const vx = -(b[1] - a[1]) / dt / state.view.zoom;
          const vz = -(b[2] - a[2]) / dt / state.view.zoom;
          if (Math.abs(vx) + Math.abs(vz) > 40) { drag.vx = vx; drag.vz = vz; startInertia(); }
        }
      }
    } else {
      chooseAt(drag.px, drag.py);
    }
    if (ov.hasPointerCapture && ov.hasPointerCapture(e.pointerId))
      ov.releasePointerCapture(e.pointerId);
  };
  ov.addEventListener("pointerup", endPointer);
  ov.addEventListener("pointercancel", endPointer);

  /* ---- keyboard ---- */
  ov.addEventListener("keydown", (e) => {
    const z = state.view.zoom;
    const step = (e.shiftKey ? 192 : 64) / z;
    let handled = true;
    switch (e.key) {
      case "+": case "=": zoomAt(viewportRect().w / 2, viewportRect().h / 2, 1.5); break;
      case "-": case "_": zoomAt(viewportRect().w / 2, viewportRect().h / 2, 1 / 1.5); break;
      case "ArrowLeft": state.view.x -= step; break;
      case "ArrowRight": state.view.x += step; break;
      case "ArrowUp": state.view.z -= step; break;
      case "ArrowDown": state.view.z += step; break;
      case "Enter": {
        const vp2 = viewportRect();
        const b = screenToBlock(vp2.w / 2, vp2.h / 2);
        chooseBlock(b.x, b.z);
        break;
      }
      case "Escape": stopInertia(); onGlobalEscape(); break;
      default: handled = false;
    }
    if (handled) { e.preventDefault(); onViewChanged(e.key.startsWith("Arrow")); }
  });

  /* ---- hover leave ---- */
  vp.addEventListener("pointerleave", () => {
    $("hoverBiome").style.display = "none";
    updateReadouts();
  });
  window.addEventListener("resize", () => {
    resizeCanvases();
    onViewChanged(true);
  });
  window.addEventListener("popstate", () => location.reload());
  // v0.20.1 修复：pageshow 在**每次** load 都会触发（并非只在 bfcache 恢复时），
  // 旧代码无条件 location.reload() 导致页面一打开就无限自我重载，in-flight 的
  // wasm fetch 被反复打断（控制台 "TypeError: Failed to fetch"），引擎永远停在
  // "Initializing cubiomes engine…" —— 这是"网页版一直不可用"的真正根因。
  // 仅在真正从 bfcache 恢复（persisted）时才重载以刷新 URL 状态。
  window.addEventListener("pageshow", (e) => { if (e.persisted) location.reload(); });
}

let inertiaRaf = 0;
function startInertia() {
  cancelAnimationFrame(inertiaRaf);
  const step = () => {
    drag.vx *= 0.95; drag.vz *= 0.95;
    state.view.x += drag.vx / 60;
    state.view.z += drag.vz / 60;
    if (Math.abs(drag.vx) + Math.abs(drag.vz) < 8) { drag.vx = drag.vz = 0; onViewChanged(true); return; }
    onViewChanged(false);
    inertiaRaf = requestAnimationFrame(step);
  };
  inertiaRaf = requestAnimationFrame(step);
}
function stopInertia() { cancelAnimationFrame(inertiaRaf); drag.vx = drag.vz = 0; }

function zoomAt(px, pz, factor) {
  stopInertia();
  const vp = viewportRect();
  const wx = (px - vp.w / 2) / state.view.zoom + state.view.x;
  const wz = (pz - vp.h / 2) / state.view.zoom + state.view.z;
  const nz = clampZoom(state.view.zoom * factor);
  if (nz === state.view.zoom) { onViewChanged(false); return; }
  state.view.zoom = nz;
  state.view.x = clampCam(wx - (px - vp.w / 2) / nz);
  state.view.z = clampCam(wz - (pz - vp.h / 2) / nz);
  onViewChanged(true);
}

/* ---- hover: structure name / biome name + live readout ---- */
let hoverPending = null, hoverRaf = 0;
function hoverMove(px, pz) {
  hoverPending = [px, pz];
  if (hoverRaf) return;
  hoverRaf = requestAnimationFrame(() => {
    hoverRaf = 0;
    const [x, z] = hoverPending || [0, 0];
    hoverPending = null;
    const hit = pickStructure(x, z, 10);
    const chip = $("hoverBiome");
    let text = null;
    if (hit) text = hit.name;
    else {
      const b = screenToBlock(x, z);
      const id = biomeIdAtBlock(b.x, b.z);
      if (id !== null) text = biomeName(id);
    }
    if (text) {
      chip.textContent = text;
      chip.style.display = "block";
      const vpEl = $("mapViewport");
      const fw = chip.offsetWidth, fh = chip.offsetHeight;
      let cx = x + 14, cz = z + 14;
      if (cx + fw > vpEl.clientWidth - 8) cx = x - 14 - fw;
      if (cz + fh > vpEl.clientHeight - 8) cz = z - 14 - fh;
      chip.style.left = cx + "px";
      chip.style.top = cz + "px";
    } else chip.style.display = "none";
    // readout follows cursor
    const b = screenToBlock(x, z);
    const y = state.world ? state.world.y : DIM_INFO[0].surfaceY;
    $("coordinateReadout").textContent = `X ${fmtCoord(b.x)} · Y ${fmtCoord(y)} · Z ${fmtCoord(b.z)}`;
  });
}
function biomeIdAtBlock(x, z) {
  if (!state.world) return null;
  const tb = tileWorldBlocks();
  const tx = Math.floor(x / tb), tz = Math.floor(z / tb);
  const t = tiles.get(tileKey(tx, tz));
  if (t) {
    const cx = Math.floor(x / tileScale) - tx * TILE_CELLS;
    const cz = Math.floor(z / tileScale) - tz * TILE_CELLS;
    if (cx >= 0 && cz >= 0 && cx < TILE_CELLS && cz < TILE_CELLS) return t.ids[cz * TILE_CELLS + cx];
  }
  return biomeAtBlock(Math.floor(x), Math.floor(z));
}

/* ---- pick & choose ---- */
function pickStructure(px, pz, slack) {
  if (!state.world) return null;
  const isTouch = matchMedia("(pointer: coarse)").matches;
  const list = collectVisibleStructures();
  const rIcon = (isTouch ? 22 : 13) + (slack || 0), rDot = (isTouch ? 12 : 6) + (slack || 0);
  let best = null, bestD = Infinity;
  for (const s of list) {
    const p = blockToScreen(s.x, s.z);
    const d = Math.hypot(p.x - px, p.z - pz);
    const r = s.kind === "icon" || s.key === "world_spawn" ? rIcon : rDot;
    if (d <= r && d < bestD) { bestD = d; best = s; }
  }
  return best;
}
function pickPin(px, pz) {
  const isTouch = matchMedia("(pointer: coarse)").matches;
  const r = isTouch ? 22 : 13;
  let best = null, bestD = Infinity;
  for (const pin of state.pins) {
    const p = blockToScreen(pin.x, pin.z);
    const d = Math.hypot(p.x - px, p.z - pz);
    if (d <= r && d < bestD) { bestD = d; best = pin; }
  }
  return best;
}
function chooseAt(px, pz) {
  const pin = pickPin(px, pz);
  if (pin) {
    setSelection({ x: pin.x, z: pin.z, biome: biomeIdAtBlock(pin.x, pin.z), struct: null, pinName: pin.name });
    return;
  }
  const s = pickStructure(px, pz, 0);
  if (s) {
    setSelection({ x: s.x, z: s.z, biome: biomeIdAtBlock(s.x, s.z), struct: s.name });
    return;
  }
  const b = screenToBlock(px, pz);
  chooseBlock(b.x, b.z);
}
function chooseBlock(x, z) {
  const bx = Math.floor(x), bz = Math.floor(z);
  if (Math.abs(bx) > WORLD_LIMIT || Math.abs(bz) > WORLD_LIMIT) return;
  const id = biomeIdAtBlock(bx, bz);
  if (id === null) return;
  // toggle biome highlight + show selection bar
  const hi = state.highlights.indexOf(id);
  if (hi >= 0) state.highlights.splice(hi, 1);
  else state.highlights.push(id);
  repaintTilesForHighlight();
  refreshBiomeListChecks();
  setSelection({ x: bx, z: bz, biome: id, struct: null });
}

function setSelection(sel) {
  state.selection = sel;
  render.ovDirty = true;
  updateSelectionBar();
  startFrame();
  schedulePersist();
}

function updateSelectionBar() {
  const bar = $("selectionBar");
  const sel = state.selection;
  if (!sel) { bar.classList.remove("show"); return; }
  bar.classList.add("show");
  $("selectedBiome").textContent = sel.struct || (sel.biome !== undefined && sel.biome !== null ? biomeName(sel.biome) : "Selected point");
  $("selectedCoords").textContent = `X ${fmtCoord(sel.x)} · Z ${fmtCoord(sel.z)}`;
  const np = $("netherPortal");
  if (state.world && state.world.dimension === -1) {
    np.hidden = false;
    np.textContent = `Overworld portal · X ${fmtCoord(sel.x * 8)} · Z ${fmtCoord(sel.z * 8)}`;
  } else np.hidden = true;
  const saveBtn = $("savePin");
  const saved = state.pins.some(p => p.x === sel.x && p.z === sel.z);
  saveBtn.classList.toggle("saved", saved);
  saveBtn.innerHTML = `<svg class="icon"><use href="#${saved ? "icon-check" : "icon-pin"}"></use></svg>`;
  saveBtn.setAttribute("aria-label", saved ? "Pin saved here" : "Save pin");
}

/* ============================================================================
 * 8. SEARCH JOBS — find nearest biome / structures (stoppable, ring expansion)
 * ==========================================================================*/

let biomeJob = null, findJob = null;

function startBiomeSearch() {
  stopBiomeSearch();
  if (!state.world) return;
  const id = state.search.biome;
  const ox = state.search.originX ?? Math.round(state.view.x);
  const oz = state.search.originZ ?? Math.round(state.view.z);
  biomeJob = {
    running: true, showRing: true, origin: { x: ox, z: oz }, biome: id,
    radius: 0, best: null, bestD: Infinity, ring: 0, cellIdx: 0, cells: null,
    epoch: worldEpoch,
    tick() {
      if (!this.running || this.epoch !== worldEpoch) { if (this.epoch !== worldEpoch) this.finishStopped(); return 0; }
      const t0 = performance.now();
      while (this.running && performance.now() - t0 < ENUM_TICK_MS) {
        const scale = this.radius > 16384 ? 64 : (this.radius > 2048 ? 16 : 4);
        const tb = TILE_CELLS * scale;
        if (!this.cells) {
          if (this.radius > 490000) { this.radius = 490000; this.finish(); return 1; }
          this.ring = Math.ceil(this.radius / tb);
          const tx0 = Math.floor(this.origin.x / tb), tz0 = Math.floor(this.origin.z / tb);
          const cells = [];
          for (let dz = -this.ring; dz <= this.ring; dz++) cells.push([tx0 + this.ring, tz0 + dz], [tx0 - this.ring, tz0 + dz]);
          for (let dx = -this.ring + 1; dx < this.ring; dx++) cells.push([tx0 + dx, tz0 + this.ring], [tx0 + dx, tz0 - this.ring]);
          // sort by distance to origin so the closest tiles are checked first
          cells.sort((p, q) =>
            (Math.abs(p[0] - tx0) + Math.abs(p[1] - tz0)) - (Math.abs(q[0] - tx0) + Math.abs(q[1] - tz0)));
          this.cells = cells; this.cellIdx = 0;
          this.cellScale = scale;
        }
        const found = scanBiomeRing(this, ox, oz, id, t0);
        if (found) { this.best = found; this.finish(); return 1; }
        if (this.cellIdx >= this.cells.length) {
          this.cells = null;
          this.radius = Math.max(this.radius + tb, (this.ring + 1) * tb);
          $("findProgress").textContent = `Searching… ${fmtInt(this.radius)} blocks from origin`;
          render.ovDirty = true;
        }
      }
      return 1;
    },
    finish() {
      this.running = false;
      $("findStop").disabled = true;
      $("findGo").disabled = false;
      if (this.best) {
        const d = Math.round(Math.hypot(this.best.x - ox, this.best.z - oz));
        $("findProgress").textContent = "";
        $("biomeResult").hidden = false;
        $("biomeResultTitle").textContent = biomeName(id);
        $("biomeResultSub").textContent = `X ${fmtCoord(this.best.x)} · Z ${fmtCoord(this.best.z)} · ${fmtBlocks(d)} from origin`;
        this.result = { x: this.best.x, z: this.best.z };
      } else {
        $("findProgress").textContent = `Nothing found within ${fmtInt(this.radius)} yet…`;
        $("biomeResult").hidden = true;
      }
    },
    finishStopped() {
      this.running = false;
    },
  };
  $("findStop").disabled = false;
  $("findGo").disabled = true;
  $("biomeResult").hidden = true;
  $("findProgress").textContent = "Searching…";
  startFrame();
}
function stopBiomeSearch() {
  if (biomeJob && biomeJob.running) {
    biomeJob.running = false;
    $("findStop").disabled = true;
    $("findGo").disabled = false;
    $("findProgress").textContent = `Stopped at ${fmtInt(biomeJob.radius)} blocks.`;
  }
}

/** Incrementally scan a job's ring cell list for the biome (time-budgeted). */
function scanBiomeRing(job, ox, oz, biomeId, t0) {
  const scale = job.cellScale;
  const out = ensureOutBuf(TILE_CELLS * TILE_CELLS);
  let best = null, bestD = job.bestD;
  while (job.cellIdx < job.cells.length && performance.now() - t0 < ENUM_TICK_MS) {
    const [tx, tz] = job.cells[job.cellIdx++];
    const key = tileKey(tx, tz);
    let ids = null;
    const cached = tiles.get(key);
    if (cached && cached.scale === scale) ids = cached.ids;
    else {
      if (gridInto(scale, tx * TILE_CELLS, state.world.y, tz * TILE_CELLS, TILE_CELLS, TILE_CELLS, out) !== 0) continue;
      ids = new Int32Array(TILE_CELLS * TILE_CELLS);
      ids.set(new Int32Array(M.HEAP32.buffer, out, TILE_CELLS * TILE_CELLS));
    }
    for (let i = 0; i < ids.length; i++) {
      if (ids[i] !== biomeId) continue;
      const wx = tx * TILE_CELLS * scale + (i % TILE_CELLS) * scale + scale / 2;
      const wz = tz * TILE_CELLS * scale + Math.floor(i / TILE_CELLS) * scale + scale / 2;
      const d = Math.hypot(wx - ox, wz - oz);
      if (d < bestD) { bestD = d; best = { x: Math.round(wx), z: Math.round(wz) }; }
    }
  }
  job.bestD = bestD;
  return best;
}

function startStructureFind() {
  stopStructureFind();
  if (!state.world) return;
  const s = STRUCT_BY_KEY.get(state.search.structKey);
  if (!s || !s.dims.includes(state.world.dimension) || s.special) return;
  const ox = state.search.originX ?? Math.round(state.view.x);
  const oz = state.search.originZ ?? Math.round(state.view.z);
  const findRs = structRegionSize(s, state.world.mc, state.world.dimension);
  const findType = structType(s, state.world.dimension);
  const cRegX = Math.floor(ox / 16 / findRs);
  const cRegZ = Math.floor(oz / 16 / findRs);
  findJob = {
    running: true, showRing: false, origin: { x: ox, z: oz }, radius: 0,
    r: 0, hits: [], page: 0, epoch: worldEpoch, struct: s,
    tick() {
      if (!this.running) return 0;
      const t0 = performance.now();
      while (this.r <= 3000 && this.hits.length < 150 && performance.now() - t0 < ENUM_TICK_MS) {
        for (let rz = cRegZ - this.r; rz <= cRegZ + this.r; rz++) {
          for (let rx = cRegX - this.r; rx <= cRegX + this.r; rx++) {
            const onRing = Math.max(Math.abs(rx - cRegX), Math.abs(rz - cRegZ)) === this.r;
            if (!onRing) continue;
            const hit = structureAt(findType, rx, rz);
            if (hit) {
              const d = Math.hypot(hit.x - ox, hit.z - oz);
              this.hits.push({ ...hit, d });
            }
          }
        }
        this.radius = this.r * findRs * 16;
        this.r++;
        render.ovDirty = true;
        if (performance.now() - t0 >= ENUM_TICK_MS) break;
      }
      if (this.r > 3000 || this.hits.length >= 150 || this.r > 40000) this.finish();
      $("findStructuresProgress").textContent = `Searching… ${fmtInt(this.radius)} blocks from origin · ${this.hits.length} found`;
      return 1;
    },
    finish() {
      this.running = false;
      $("findStructuresStop").disabled = true;
      $("findStructuresGo").disabled = false;
      this.hits.sort((a, b) => a.d - b.d);
      $("findStructuresProgress").textContent = this.hits.length
        ? `${this.hits.length} found within ${fmtInt(this.radius)} blocks`
        : `Nothing found within ${fmtInt(this.radius)} yet…`;
      renderFindResults();
    },
  };
  $("findStructuresStop").disabled = false;
  $("findStructuresGo").disabled = true;
  startFrame();
}
function stopStructureFind() {
  if (findJob && findJob.running) {
    findJob.running = false;
    $("findStructuresStop").disabled = true;
    $("findStructuresGo").disabled = false;
    $("findStructuresProgress").textContent = `Stopped at ${fmtInt(findJob.radius)} blocks.`;
    findJob.hits.sort((a, b) => a.d - b.d);
    renderFindResults();
  }
}
const FIND_PAGE = 10;
function renderFindResults() {
  const wrap = $("findResults");
  wrap.innerHTML = "";
  const job = findJob;
  if (!job || !job.hits.length) { $("findPager").hidden = true; return; }
  const pages = Math.ceil(job.hits.length / FIND_PAGE);
  job.page = Math.max(0, Math.min(job.page, pages - 1));
  const start = job.page * FIND_PAGE;
  const slice = job.hits.slice(start, start + FIND_PAGE);
  const dimNether = state.world && state.world.dimension === -1;
  for (const h of slice) {
    const row = document.createElement("div");
    row.className = "result-row";
    row.innerHTML =
      `<strong>${job.struct.name}</strong> · <span class="mono">X ${fmtCoord(h.x)} · Z ${fmtCoord(h.z)}</span>` +
      `<div class="rc-sub">${fmtBlocks(Math.round(h.d))} from origin` +
      (dimNether ? ` · Overworld portal · X ${fmtCoord(h.x * 8)} · Z ${fmtCoord(h.z * 8)}` : "") + "</div>";
    row.addEventListener("click", () => {
      centerOn(h.x, h.z);
      setSelection({ x: h.x, z: h.z, biome: biomeIdAtBlock(h.x, h.z), struct: job.struct.name });
    });
    wrap.appendChild(row);
  }
  $("findPager").hidden = false;
  $("findPageLabel").textContent = `${job.page + 1} of ${pages}`;
  $("findPrev").disabled = job.page === 0;
  $("findNext").disabled = job.page >= pages - 1;
}

/* ============================================================================
 * 9. PANELS & UI — drawer, lists, forms, height rail, share, export, toast
 * ==========================================================================*/

let toastTimer = 0;
function toast(html, opts = {}) {
  const el = $("toast");
  el.innerHTML = html;
  el.classList.add("show");
  clearTimeout(toastTimer);
  toastTimer = setTimeout(() => { el.classList.remove("show"); el.innerHTML = ""; }, opts.duration || 2500);
}

/* ---- world form ---- */
let draftVersion = LATEST_VERSION;
function initWorldForm() {
  const form = $("worldForm");
  const input = $("seedInput");
  const errEl = $("worldError");
  const verList = $("versionList");
  for (const v of VERSIONS) {
    const li = document.createElement("li");
    li.setAttribute("role", "option");
    li.tabIndex = -1;
    li.dataset.value = v;
    li.innerHTML = `<span>${v}</span><span class="v-tag">${v === LATEST_VERSION ? "Latest · 3D" : (hasTerrain3d(v) ? "3D" : "Map only")}</span>`;
    li.addEventListener("click", () => { selectVersion(v); closeVersionList(); $("versionButton").focus(); });
    verList.appendChild(li);
  }
  syncVersionLabel();

  $("versionButton").addEventListener("click", () => {
    verList.classList.contains("open") ? closeVersionList() : openVersionList();
  });
  verList.addEventListener("keydown", (e) => {
    const items = [...verList.querySelectorAll("li")];
    const idx = items.indexOf(document.activeElement);
    if (e.key === "ArrowDown" || e.key === "ArrowUp") {
      e.preventDefault();
      const next = e.key === "ArrowDown" ? Math.min(items.length - 1, idx + 1) : Math.max(0, idx - 1);
      items[Math.max(0, next)]?.focus();
    } else if (e.key === "Home") { e.preventDefault(); items[0]?.focus(); }
    else if (e.key === "End") { e.preventDefault(); items[items.length - 1]?.focus(); }
    else if (e.key === "Enter" || e.key === " ") {
      e.preventDefault();
      const li = document.activeElement;
      if (li && li.dataset.value) { selectVersion(li.dataset.value); closeVersionList(); $("versionButton").focus(); }
    } else if (e.key === "Escape" || e.key === "Tab") { closeVersionList(); }
  });
  document.addEventListener("click", (e) => {
    if (!e.target.closest(".version-select")) closeVersionList();
  });
  input.addEventListener("input", () => { errEl.textContent = ""; syncLoadLabel(); });
  input.addEventListener("focus", () => { errEl.textContent = ""; });

  form.addEventListener("submit", (e) => { e.preventDefault(); loadFromForm(); });
  $("randomWorld").addEventListener("click", () => {
    input.value = String(randomSeed());
    errEl.textContent = "";
    syncLoadLabel();
    loadFromForm();
  });

  const loaded = state.world;
  if (loaded) input.value = loaded.seedStr;
  syncLoadLabel();
}
function openVersionList() {
  const list = $("versionList");
  list.classList.add("open");
  $("versionButton").setAttribute("aria-expanded", "true");
  const sel = list.querySelector('[aria-selected="true"]') || list.firstElementChild;
  if (sel) { sel.scrollIntoView({ block: "nearest" }); sel.focus?.(); }
}
function closeVersionList() {
  $("versionList").classList.remove("open");
  $("versionButton").setAttribute("aria-expanded", "false");
}
function selectVersion(v) {
  if (!VERSIONS.includes(v)) return;
  draftVersion = v;
  syncVersionLabel();
  syncVersionListSelection();
  syncLoadLabel();
  if (state.world) loadWorld(state.world.seed, v, state.world.dimension, state.world.y, "Version applied");
}
function syncVersionLabel() { $("versionLabel").textContent = draftVersion; }
function syncVersionListSelection() {
  for (const li of $("versionList").children)
    li.setAttribute("aria-selected", li.dataset.value === draftVersion ? "true" : "false");
}
function syncLoadLabel() {
  const input = $("seedInput");
  const draft = state.world && input.value.trim() === state.world.seedStr;
  $("loadWorld").textContent = draft ? "Load" : "Apply";
}
function loadFromForm() {
  const errEl = $("worldError");
  errEl.textContent = "";
  const parsed = parseSeedText($("seedInput").value);
  if (parsed.error) { errEl.textContent = parsed.error; return; }
  if (!state.world || parsed.seed !== state.world.seed) {
    loadWorld(parsed.seed, draftVersion, state.world ? state.world.dimension : 0,
      state.world ? state.world.y : DIM_INFO[0].surfaceY, null);
  } else {
    selectVersion(draftVersion);
  }
  $("seedInput").blur();
}

/* ---- world loading pipeline ---- */
let urlImported = false;   // share-link import already carries view/selection/highlights
function loadWorld(seedBig, version, dimension, y, note) {
  if (!M) return;
  stopBiomeSearch(); stopStructureFind();
  saveContext();
  const mc = mcFromVersion(version);
  if (mc < 0) {
    $("worldError").textContent = `Version ${version} is not supported by the engine.`;
    return;
  }
  const sameSeed = state.world && state.world.seedStr === seedBig.toString();
  state.world = { seed: seedBig, seedStr: seedBig.toString(), version, mc, dimension, y: Math.round(y) };
  if (!urlImported) {
    const key = ctxKey(state.world);
    const c = state.contexts[key];
    if (c) {
      state.view = { x: clampCam(c.view?.x ?? 0), z: clampCam(c.view?.z ?? 0), zoom: clampZoom(c.view?.zoom || 0.5) };
      if (Number.isFinite(c.y)) state.world.y = Math.round(c.y);
      state.highlights = Array.isArray(c.highlights) ? [...c.highlights] : [];
      state.selection = c.selection ? { ...c.selection } : null;
    } else if (!sameSeed && !state.selection) {
      state.highlights = [];
    }
  }
  urlImported = false;
  engineSetup(mc, dimension, seedBig);
  clearTiles();
  $("loadedWorldSummary").textContent = `Loaded: Seed ${state.world.seedStr} · Java ${version}`;
  $("worldStatus").textContent = note || "";
  $("seedInput").value = state.world.seedStr;
  syncLoadLabel();
  updateDimensionButtons();
  buildStructureList();
  buildTypeGrid();
  syncSlimeUi();
  updateRail();
  updateHeightChip();
  updateReadouts();
  updateSelectionBar();
  refreshBiomeListChecks();
  syncClearHighlights();
  updatePinsBadge();
  planTiles();
  planStructures();
  invalidate();
  // v0.20.1：世界加载后用当前真实视口尺寸复核一次（首次布局延迟时兜底重排）
  resizeCanvases();
  planTiles();
  invalidate();
  persistNow();
  if (note) toast(note);
}

/* ---- dimension switch ---- */
function initDimensionSwitch() {
  for (const b of document.querySelectorAll(".dim-btn[data-dim]"))
    b.addEventListener("click", () => switchDimension(+b.dataset.dim));
}
function switchDimension(dim) {
  if (!state.world || state.world.dimension === dim) return;
  saveContext();
  stopBiomeSearch(); stopStructureFind();
  state.world.dimension = dim;
  const key = ctxKey(state.world);
  state.selection = null;
  if (!loadContext(key)) {
    state.world.y = DIM_INFO[dim].surfaceY;
    state.highlights = [];
  }
  if (!state.world.y) state.world.y = DIM_INFO[dim].surfaceY;
  engineSetup(state.world.mc, dim, state.world.seed);
  clearTiles();
  updateDimensionButtons();
  buildStructureList();
  buildTypeGrid();
  syncSlimeUi();
  updateRail();
  updateHeightChip();
  updateSelectionBar();
  refreshBiomeListChecks();
  syncClearHighlights();
  $("worldStatus").textContent = "";
  planTiles(); planStructures(); invalidate(); persistNow();
}
function updateDimensionButtons() {
  const dim = state.world ? state.world.dimension : 0;
  for (const b of document.querySelectorAll(".dim-btn[data-dim]"))
    b.classList.toggle("is-active", +b.dataset.dim === dim);
}

/* ---- tool rail + drawer ---- */
const PANEL_TITLES = { biomes: "Biomes", structures: "Structures", search: "Find", pins: "Pins", display: "Display", goto: "Go to", help: "Help" };
let activePanel = null;
function initRail() {
  for (const btn of document.querySelectorAll("#mapTools .tool-btn")) {
    btn.addEventListener("click", () => {
      const p = btn.dataset.panel;
      if (activePanel === p) closeDrawer();
      else openDrawer(p);
    });
  }
  $("closeDrawer").addEventListener("click", closeDrawer);
}
function openDrawer(panel) {
  activePanel = panel;
  $("drawer").classList.add("open");
  $("drawerTitle").textContent = PANEL_TITLES[panel] || panel;
  for (const sec of document.querySelectorAll(".drawer-body section"))
    sec.classList.toggle("active", sec.id === `panel-${panel}`);
  for (const btn of document.querySelectorAll("#mapTools .tool-btn")) {
    const on = btn.dataset.panel === panel;
    btn.classList.toggle("is-active", on);
    btn.setAttribute("aria-expanded", on ? "true" : "false");
  }
}
function closeDrawer() {
  activePanel = null;
  $("drawer").classList.remove("open");
  for (const btn of document.querySelectorAll("#mapTools .tool-btn")) {
    btn.classList.remove("is-active");
    btn.setAttribute("aria-expanded", "false");
  }
}

/* ---- biome panel ---- */
let biomeFilterText = "";
function initBiomePanel() {
  const list = $("biomeList");
  const sorted = [...BIOMES].sort((a, b) => a.name.localeCompare(b.name));
  for (const b of sorted) {
    const row = document.createElement("label");
    row.className = "biome-row";
    row.dataset.id = b.id;
    row.dataset.search = b.name.toLowerCase();
    const dimTag = b.dimension === 0 ? "" : (b.dimension === -1 ? " · Nether" : " · End");
    row.innerHTML =
      `<input type="checkbox">` +
      `<span class="swatch" style="background:${b.color}"></span>` +
      `<span class="name">${b.name}</span>` +
      (dimTag ? `<span class="dim-tag">${dimTag.trim()}</span>` : "") +
      `<button type="button" class="find-link" data-biome="${b.id}" aria-label="Find ${b.name}">Find</button>`;
    row.querySelector("input").addEventListener("change", (e) => {
      const id = b.id;
      if (e.target.checked) { if (!state.highlights.includes(id)) state.highlights.push(id); }
      else state.highlights = state.highlights.filter(x => x !== id);
      repaintTilesForHighlight();
      syncClearHighlights();
      schedulePersist();
    });
    row.querySelector(".find-link").addEventListener("click", (e) => {
      e.preventDefault();
      e.stopPropagation();
      openDrawer("search");
      setSearchMode("biome");
      $("searchBiome").value = String(b.id);
      state.search.biome = b.id;
    });
    list.appendChild(row);
  }
  $("biomeFilter").addEventListener("input", (e) => {
    biomeFilterText = e.target.value.toLowerCase();
    filterBiomeList();
  });
  $("clearHighlights").addEventListener("click", () => {
    state.highlights = [];
    repaintTilesForHighlight();
    refreshBiomeListChecks();
    syncClearHighlights();
    schedulePersist();
  });
  syncClearHighlights();
}
function filterBiomeList() {
  let any = false;
  for (const row of $("biomeList").children) {
    const show = !biomeFilterText || row.dataset.search.includes(biomeFilterText);
    row.style.display = show ? "" : "none";
    if (show) any = true;
  }
  $("biomeEmpty").hidden = any;
}
function refreshBiomeListChecks() {
  const set = new Set(state.highlights);
  for (const row of $("biomeList").children)
    row.querySelector("input").checked = set.has(+row.dataset.id);
}
function syncClearHighlights() {
  const btn = $("clearHighlights");
  btn.textContent = state.highlights.length ? `Clear ${state.highlights.length}` : "Clear 0";
  btn.disabled = state.highlights.length === 0;
}

/* ---- structures panel ---- */
function initStructuresPanel() {
  $("showStructures").addEventListener("change", (e) => {
    state.structures.overlay = e.target.checked;
    planStructures();
    render.ovDirty = true;
    startFrame();
    schedulePersist();
  });
  $("stDefaults").addEventListener("click", () => applyTypePreset("defaults"));
  $("stAll").addEventListener("click", () => applyTypePreset("all"));
  $("stNone").addEventListener("click", () => applyTypePreset("none"));
}
function applyTypePreset(mode) {
  for (const s of STRUCTURES)
    state.structures.types[s.key] = mode === "all" ? true : (mode === "none" ? false : s.defaultOn);
  buildStructureList();
  planStructures();
  render.ovDirty = true;
  startFrame();
  schedulePersist();
}
function buildStructureList() {
  const wrap = $("structureList");
  wrap.innerHTML = "";
  const dim = state.world ? state.world.dimension : 0;
  const mc = state.world && state.world.mc > 0 ? state.world.mc : 999999;  // engine not ready yet -> don't gate
  const avail = STRUCTURES.filter(s => s.dims.includes(dim));
  if (!avail.length) {
    const p = document.createElement("p");
    p.className = "hint";
    p.textContent = "No structures generate in this dimension.";
    wrap.appendChild(p);
    return;
  }
  for (const s of avail) {
    const row = document.createElement("label");
    row.className = "st-row";
    const disabled = state.world && mc < s.minMc;
    if (disabled) row.classList.add("unavailable");
    row.innerHTML =
      `<input type="checkbox" ${disabled ? "disabled" : ""}>` +
      `<span class="dot" style="background:${s.color}"></span>` +
      `<span class="name">${s.name}</span>` +
      (disabled ? `<span class="zoom-hint">unavailable in ${state.world.version}</span>` : "");
    const input = row.querySelector("input");
    input.checked = isTypeOn(state, s.key);
    input.addEventListener("change", () => {
      state.structures.types[s.key] = input.checked;
      planStructures();
      render.ovDirty = true;
      startFrame();
      schedulePersist();
    });
    wrap.appendChild(row);
  }
  $("showStructures").checked = state.structures.overlay;
  // per-row zoom hint refresh
  refreshStructureZoomHints();
}
function refreshStructureZoomHints() {
  const dim = state.world ? state.world.dimension : 0;
  const b = bpp();
  const rows = $("structureList").querySelectorAll(".st-row");
  const avail = STRUCTURES.filter(s => s.dims.includes(dim));
  avail.forEach((s, i) => {
    const row = rows[i];
    if (!row || row.classList.contains("unavailable")) return;
    const th = structureZoom(s.key, dim);
    const existing = row.querySelector(".zoom-hint");
    if (b > th.dot) {
      if (!existing) {
        const span = document.createElement("span");
        span.className = "zoom-hint";
        span.innerHTML = `<svg class="icon"><use href="#icon-search"></use></svg>Zoom in`;
        row.appendChild(span);
      }
    } else if (existing) existing.remove();
  });
}

/* ---- search panel ---- */
function initSearchPanel() {
  const sel = $("searchBiome");
  for (const b of [...BIOMES].sort((a, b) => a.name.localeCompare(b.name))) {
    const o = document.createElement("option");
    o.value = String(b.id);
    o.textContent = b.name + (b.dimension === -1 ? " · Nether" : b.dimension === 1 ? " · End" : "");
    sel.appendChild(o);
  }
  sel.addEventListener("change", () => { state.search.biome = +sel.value; schedulePersist(); });
  $("searchModeBiome").addEventListener("click", () => setSearchMode("biome"));
  $("searchModeStructure").addEventListener("click", () => setSearchMode("structure"));
  $("originFromSelection").addEventListener("click", () => {
    if (state.selection) {
      $("searchOriginX").value = state.selection.x;
      $("searchOriginZ").value = state.selection.z;
    } else toast("No point selected — click the map first.");
  });
  $("originFromCenter").addEventListener("click", () => {
    $("searchOriginX").value = Math.round(state.view.x);
    $("searchOriginZ").value = Math.round(state.view.z);
  });
  $("findGo").addEventListener("click", () => {
    readOrigins();
    if (!state.search.biome && sel.selectedIndex >= 0) state.search.biome = +sel.value;
    startBiomeSearch();
  });
  $("findStop").addEventListener("click", stopBiomeSearch);
  $("biomeShow").addEventListener("click", () => {
    if (biomeJob && biomeJob.result) {
      centerOn(biomeJob.result.x, biomeJob.result.z);
      setSelection({ x: biomeJob.result.x, z: biomeJob.result.z, biome: state.search.biome, struct: null });
    }
  });
  // structure search
  buildTypeGrid();
  $("findStructuresGo").addEventListener("click", () => { readOrigins(); startStructureFind(); });
  $("findStructuresStop").addEventListener("click", stopStructureFind);
  $("findPrev").addEventListener("click", () => { if (findJob) { findJob.page--; renderFindResults(); } });
  $("findNext").addEventListener("click", () => { if (findJob) { findJob.page++; renderFindResults(); } });
}
function readOrigins() {
  const x = $("searchOriginX").value, z = $("searchOriginZ").value;
  if (x !== "") state.search.originX = Math.round(+x);
  if (z !== "") state.search.originZ = Math.round(+z);
}
function setSearchMode(mode) {
  state.search.mode = mode;
  $("searchModeBiome").setAttribute("aria-pressed", mode === "biome" ? "true" : "false");
  $("searchModeStructure").setAttribute("aria-pressed", mode === "structure" ? "true" : "false");
  $("searchBiomePane").hidden = mode !== "biome";
  $("searchStructurePane").hidden = mode !== "structure";
  schedulePersist();
}
function buildTypeGrid() {
  const grid = $("structureTypeGrid");
  grid.innerHTML = "";
  const dim = state.world ? state.world.dimension : 0;
  const mc = state.world && state.world.mc > 0 ? state.world.mc : 999999;  // engine not ready yet -> don't gate
  const types = STRUCTURES.filter(s => !s.special && s.dims.includes(dim) && mc >= s.minMc);
  if (!types.length) {
    grid.innerHTML = `<p class="hint">No searchable structures in this dimension.</p>`;
    return;
  }
  if (!types.some(t => t.key === state.search.structKey)) state.search.structKey = types[0].key;
  for (const s of types) {
    const label = document.createElement("button");
    label.type = "button";
    label.className = "type-card";
    label.setAttribute("aria-pressed", s.key === state.search.structKey ? "true" : "false");
    label.innerHTML = `<span class="dot" style="background:${s.color}"></span><span class="name">${s.name}</span>`;
    label.addEventListener("click", () => {
      state.search.structKey = s.key;
      for (const el of grid.querySelectorAll(".type-card")) el.setAttribute("aria-pressed", "false");
      label.setAttribute("aria-pressed", "true");
      $("villageVariants").hidden = s.key !== "village";
      $("bastionVariants").hidden = s.key !== "bastion";
    });
    grid.appendChild(label);
  }
  $("villageVariants").hidden = state.search.structKey !== "village";
  $("bastionVariants").hidden = state.search.structKey !== "bastion";
  const mk = (wrapId, list, key) => {
    const wrap = $(wrapId);
    wrap.innerHTML = "";
    for (const v of list) {
      const lab = document.createElement("label");
      lab.innerHTML = `<input type="radio" name="${key}" value="${v}" ${state.search[key] === v ? "checked" : ""}><span>${v}</span>`;
      lab.querySelector("input").addEventListener("change", (e) => { state.search[key] = e.target.value; });
      wrap.appendChild(lab);
    }
  };
  mk("villageVariantOpts", VARIANTS.village, "vVariant");
  mk("bastionVariantOpts", VARIANTS.bastion, "bVariant");
}

/* ---- pins panel ---- */
function initPinsPanel() {
  renderPinsList();
  $("savePin").addEventListener("click", savePinFromSelection);
  $("copyCoords").addEventListener("click", () => {
    if (!state.selection) return;
    copyText(`${Math.round(state.selection.x)}, ${Math.round(state.selection.z)}`);
  });
  $("clearSelection").addEventListener("click", () => setSelection(null));
  $("netherPortal").addEventListener("click", () => {
    if (!state.selection) return;
    const x = Math.round(state.selection.x * 8), z = Math.round(state.selection.z * 8);
    centerOn(x, z);
    setSelection({ x, z, biome: null, struct: null });
    toast("Overworld portal coordinates selected");
  });
}
function savePinFromSelection() {
  if (!state.selection) return;
  const sel = state.selection;
  const existing = state.pins.findIndex(p => p.x === sel.x && p.z === sel.z);
  if (existing >= 0) {
    state.pins.splice(existing, 1);
    toast("Pin removed");
  } else {
    const name = sel.struct || (sel.biome !== undefined && sel.biome !== null ? biomeName(sel.biome) : `Pin ${state.pins.length + 1}`);
    state.pins.push({ id: Date.now(), name, x: Math.round(sel.x), z: Math.round(sel.z) });
    toast("Pin saved");
  }
  renderPinsList();
  updateSelectionBar();
  updatePinsBadge();
  render.ovDirty = true;
  startFrame();
  persistNow();
}
function renderPinsList() {
  const wrap = $("pinsList");
  wrap.innerHTML = "";
  $("pinsEmpty").hidden = state.pins.length > 0;
  for (const pin of state.pins) {
    const row = document.createElement("div");
    row.className = "pin-row";
    row.innerHTML =
      `<input class="pin-name" type="text" maxlength="80" value="${pin.name.replace(/"/g, "&quot;")}" aria-label="Pin name">` +
      `<div class="pin-meta">` +
      `<span class="pin-coords mono">X ${fmtCoord(pin.x)} · Z ${fmtCoord(pin.z)}</span>` +
      `<span class="pin-actions">` +
      `<button type="button" class="btn small pin-go">Go to</button>` +
      `<button type="button" class="btn small icon-only pin-del" aria-label="Remove pin"><svg class="icon"><use href="#icon-trash"></use></svg></button>` +
      `</span></div>`;
    row.querySelector(".pin-name").addEventListener("input", (e) => {
      pin.name = e.target.value.slice(0, 80);
      schedulePersist();
    });
    row.querySelector(".pin-go").addEventListener("click", () => {
      centerOn(pin.x, pin.z);
      setSelection({ x: pin.x, z: pin.z, biome: biomeIdAtBlock(pin.x, pin.z), struct: null, pinName: pin.name });
    });
    row.querySelector(".pin-del").addEventListener("click", () => {
      const idx = state.pins.indexOf(pin);
      const removed = pin;
      state.pins.splice(idx, 1);
      renderPinsList();
      updatePinsBadge();
      render.ovDirty = true;
      startFrame();
      schedulePersist();
      const el = $("toast");
      el.innerHTML = `<span>Pin removed</span>`;
      const undo = document.createElement("button");
      undo.type = "button";
      undo.className = "btn small";
      undo.textContent = "Undo";
      undo.addEventListener("click", () => {
        state.pins.splice(Math.min(idx, state.pins.length), 0, removed);
        renderPinsList();
        updatePinsBadge();
        render.ovDirty = true;
        startFrame();
        schedulePersist();
        el.classList.remove("show");
        el.innerHTML = "";
      });
      el.appendChild(undo);
      el.classList.add("show");
      clearTimeout(toastTimer);
      toastTimer = setTimeout(() => { el.classList.remove("show"); el.innerHTML = ""; }, 5000);
    });
    wrap.appendChild(row);
  }
  updatePinsBadge();
}
function updatePinsBadge() {
  const btn = document.querySelector('#mapTools [data-panel="pins"]');
  btn.dataset.count = String(state.pins.length);
}

/* ---- display panel ---- */
function initDisplayPanel() {
  for (const radio of document.querySelectorAll('#themeRadios input[name="theme"]')) {
    radio.checked = radio.value === state.display.theme;
    radio.addEventListener("change", () => { if (radio.checked) applyTheme(radio.value); });
  }
  bindToggle("showLabels", "labels");
  bindToggle("showBorders", "borders");
  bindToggle("showGrid", "grid");
  bindToggle("dimOthers", "dimOthers");
  const slime = $("showSlime");
  slime.checked = state.display.slime;
  slime.addEventListener("change", () => {
    state.display.slime = slime.checked;
    render.ovDirty = true;
    startFrame();
    schedulePersist();
  });
  syncSlimeUi();
  if (state.display.theme === "system" && matchMedia) {
    matchMedia("(prefers-color-scheme: light)").addEventListener?.("change", () => {
      if (state.display.theme === "system") applyTheme("system");
    });
  }
  applyTheme(state.display.theme);
  if (state.structures.overlay !== undefined) $("showStructures").checked = state.structures.overlay;
}
function bindToggle(id, key) {
  const el = $(id);
  el.checked = state.display[key];
  el.addEventListener("change", () => {
    state.display[key] = el.checked;
    if (key === "grid" || key === "labels" || key === "borders") render.mapDirty = true;
    if (key === "dimOthers") repaintTilesForHighlight();
    render.ovDirty = true;
    startFrame();
    schedulePersist();
  });
}
function syncSlimeUi() {
  const dim = state.world ? state.world.dimension : 0;
  const off = dim !== 0;
  $("showSlime").disabled = off;
  $("slimeHint").textContent = off
    ? "Slime chunk pattern applies to the Overworld only — switch to the Overworld to enable it."
    : "Slime chunk pattern applies to the Overworld only.";
  if (off) $("showSlime").checked = false;
  else $("showSlime").checked = state.display.slime;
}
function applyTheme(mode) {
  state.display.theme = mode;
  const sysLight = mode === "system" && matchMedia && matchMedia("(prefers-color-scheme: light)").matches;
  const theme = mode === "light" || sysLight ? "light" : "dark";
  document.body.dataset.theme = theme;
  document.documentElement.style.colorScheme = theme;
  render.mapDirty = true;
  render.ovDirty = true;
  startFrame();
  schedulePersist();
}

/* ---- goto panel ---- */
function initGotoPanel() {
  $("gotoGo").addEventListener("click", () => {
    const err = $("gotoError");
    err.textContent = "";
    const xv = $("gotoX").value, zv = $("gotoZ").value;
    if (xv === "" || zv === "") { err.textContent = "Enter both X and Z."; return; }
    const x = Math.round(+xv), z = Math.round(+zv);
    if (!Number.isFinite(x) || !Number.isFinite(z)) { err.textContent = "Coordinates must be numbers."; return; }
    if (Math.abs(x) > WORLD_LIMIT || Math.abs(z) > WORLD_LIMIT) {
      err.textContent = `Coordinates are limited to ±${fmtInt(WORLD_LIMIT)}.`;
      return;
    }
    centerOn(x, z);
    setSelection({ x, z, biome: biomeIdAtBlock(x, z), struct: null });
    closeDrawer();
  });
}
function centerOn(x, z) {
  state.view.x = clampCam(x);
  state.view.z = clampCam(z);
  onViewChanged(true);
}

/* ---- height rail ---- */
let railMin = 0, railMax = 320;
function updateRail() {
  const info = DIM_INFO[state.world ? state.world.dimension : 0];
  railMin = info.yMin; railMax = info.yMax;
  const rail = $("heightRail");
  rail.style.bottom = "64px";
  renderRail();
}
function renderRail() {
  const y = state.world ? state.world.y : DIM_INFO[0].surfaceY;
  if (y < railMin) railMin = Math.floor((y - 16) / 16) * 16;
  if (y > railMax) railMax = Math.ceil((y + 16) / 16) * 16;
  const track = document.querySelector("#heightRail .rail-track");
  const handle = $("railHandle");
  const h = track.clientHeight || 200;
  const frac = Math.max(0, Math.min(1, (y - railMin) / (railMax - railMin)));
  handle.style.top = ((1 - frac) * h) + "px";
  const ticks = document.querySelector("#heightRail .rail-ticks");
  ticks.innerHTML = "";
  const mkTick = (val, label) => {
    if (val < railMin || val > railMax) return;
    const f = (val - railMin) / (railMax - railMin);
    const el = document.createElement("span");
    el.className = "rail-tick";
    el.style.top = ((1 - f) * 100) + "%";
    el.textContent = label;
    ticks.appendChild(el);
  };
  const surface = DIM_INFO[state.world ? state.world.dimension : 0].surfaceY;
  mkTick(surface, "Surface");
  mkTick(0, "Y 0");
  mkTick(railMin, fmtInt(railMin));
  mkTick(railMax, fmtInt(railMax));
  updateHeightChip();
}
function updateHeightChip() {
  const surface = DIM_INFO[state.world ? state.world.dimension : 0].surfaceY;
  const y = state.world ? state.world.y : surface;
  const chip = $("heightChip");
  if (y !== surface) {
    $("heightChipText").textContent = `You're at Y ${fmtInt(y)}`;
    chip.classList.add("show");
  } else chip.classList.remove("show");
}
function setWorldY(y) {
  if (!state.world) return;
  state.world.y = Math.max(-2048, Math.min(2048, Math.round(y)));
  clearTiles();
  syncSlimeUi();
  updateRail();
  updateReadouts();
  planTiles();
  invalidate();
  schedulePersist();
}
function initHeightRail() {
  const handle = $("railHandle");
  const track = document.querySelector("#heightRail .rail-track");
  let draggingRail = false, movedRail = false;
  handle.addEventListener("pointerdown", (e) => {
    handle.setPointerCapture(e.pointerId);
    draggingRail = true; movedRail = false;
  });
  handle.addEventListener("pointermove", (e) => {
    if (!draggingRail) return;
    movedRail = true;
    const rect = track.getBoundingClientRect();
    const frac = 1 - Math.max(0, Math.min(1, (e.clientY - rect.top) / rect.height));
    setWorldY(railMin + frac * (railMax - railMin));
  });
  handle.addEventListener("pointerup", (e) => {
    draggingRail = false;
    handle.releasePointerCapture(e.pointerId);
    if (!movedRail) toggleHeightInput();
  });
  $("railCollapse").addEventListener("click", () => $("heightRail").classList.toggle("collapsed"));
  $("heightChip").addEventListener("click", () => {
    if (state.world) setWorldY(DIM_INFO[state.world.dimension].surfaceY);
  });
  $("heightGo").addEventListener("click", applyHeightInput);
  $("heightInput").addEventListener("keydown", (e) => { if (e.key === "Enter") applyHeightInput(); });
}
function toggleHeightInput() {
  const pop = $("heightInputPop");
  if (pop.classList.contains("open")) { pop.classList.remove("open"); return; }
  $("heightInput").value = state.world ? state.world.y : "";
  pop.classList.add("open");
  $("heightInput").focus();
}
function applyHeightInput() {
  const v = +$("heightInput").value;
  if (!Number.isFinite(v)) return;
  if (v < -2048 || v > 2048) { toast("Y must be between −2048 and 2048"); return; }
  setWorldY(v);
  $("heightInputPop").classList.remove("open");
}

/* ---- map controls / readouts ---- */
function initMapControls() {
  $("zoomIn").addEventListener("click", () => zoomAt(viewportRect().w / 2, viewportRect().h / 2, 1.5));
  $("zoomOut").addEventListener("click", () => zoomAt(viewportRect().w / 2, viewportRect().h / 2, 1 / 1.5));
  $("resetView").addEventListener("click", () => { state.view = { x: 0, z: 0, zoom: 0.5 }; onViewChanged(true); });
  $("fullscreen").addEventListener("click", toggleFullscreen);
  document.addEventListener("fullscreenchange", () => {
    const fs = !!document.fullscreenElement;
    $("fullscreen").innerHTML = `<svg class="icon"><use href="#${fs ? "icon-fullscreen-exit" : "icon-fullscreen"}"></use></svg>`;
    $("fullscreen").setAttribute("aria-label", fs ? "Exit fullscreen" : "Fullscreen");
    setTimeout(() => { resizeCanvases(); onViewChanged(true); }, 60);
  });
  $("savePicture").addEventListener("click", exportPng);
}
function toggleFullscreen() {
  const el = $("mapViewport");
  if (document.fullscreenElement) document.exitFullscreen?.();
  else el.requestFullscreen?.().catch(() => toast("Fullscreen is not available here."));
}
function exportPng() {
  const mc = render.mapCanvas, ov = render.ovCanvas;
  const out = document.createElement("canvas");
  out.width = mc.width; out.height = mc.height;
  const ctx = out.getContext("2d");
  ctx.fillStyle = getComputedStyle(document.body).getPropertyValue("--map-outside") || "#141517";
  ctx.fillRect(0, 0, out.width, out.height);
  ctx.drawImage(mc, 0, 0);
  ctx.drawImage(ov, 0, 0);
  // watermark: seed / version / dimension / Y
  const d = render.dpr;
  const seed = state.world ? state.world.seedStr : "—";
  const ver = state.world ? state.world.version : LATEST_VERSION;
  const dim = DIM_INFO[state.world ? state.world.dimension : 0].name;
  const y = state.world ? state.world.y : DIM_INFO[0].surfaceY;
  const lines = [`Seed ${seed} · Java ${ver}`, `${dim} · Y ${fmtInt(y)}`];
  ctx.font = `600 ${12 * d}px 'Segoe UI', system-ui, sans-serif`;
  ctx.textBaseline = "bottom";
  let maxW = 0;
  for (const l of lines) maxW = Math.max(maxW, ctx.measureText(l).width);
  const pad = 10 * d, lh = 17 * d;
  ctx.fillStyle = "rgba(10,12,15,.72)";
  ctx.fillRect(8 * d, out.height - 8 * d - lh * lines.length - pad, maxW + pad * 2, lh * lines.length + pad);
  ctx.fillStyle = "rgba(255,255,255,.92)";
  lines.forEach((l, i) => ctx.fillText(l, 8 * d + pad, out.height - 8 * d - (lines.length - 1 - i) * lh - pad * 0.55));
  out.toBlob((blob) => {
    if (!blob) return;
    const name = `seed-${seed}-${ver}-${state.world ? state.world.dimension : 0}-Y${y}.png`;
    const a = document.createElement("a");
    a.href = URL.createObjectURL(blob);
    a.download = name;
    a.click();
    setTimeout(() => URL.revokeObjectURL(a.href), 4000);
    toast("Picture saved");
  }, "image/png");
}
function updateReadouts() {
  const vp = viewportRect();
  const y = state.world ? state.world.y : DIM_INFO[0].surfaceY;
  $("coordinateReadout").textContent = `X ${fmtCoord(Math.round(state.view.x))} · Y ${fmtCoord(y)} · Z ${fmtCoord(Math.round(state.view.z))}`;
  // scale readout: nice 1/2/5 * 10^n blocks for ~72px
  const target = 72 / state.view.zoom;
  const pow = Math.pow(10, Math.floor(Math.log10(target)));
  const nice = target / pow >= 5 ? 5 * pow : target / pow >= 2 ? 2 * pow : pow;
  $("scaleText").textContent = fmtBlocks(Math.round(nice));
  refreshStructureZoomHints();
}

/* ---- share ---- */
function initShare() {
  $("shareView").addEventListener("click", () => {
    persistNow();
    const url = location.origin + location.pathname + "?s=1." + encodeShareToken(state);
    copyText(url);
  });
}
function copyText(text) {
  const done = () => toast(text.startsWith("http") ? "View link copied" : "Coordinates copied");
  if (navigator.clipboard?.writeText) navigator.clipboard.writeText(text).then(done, () => fallbackCopy(text, done));
  else fallbackCopy(text, done);
}
function fallbackCopy(text, done) {
  const ta = document.createElement("textarea");
  ta.value = text;
  ta.style.position = "fixed";
  ta.style.opacity = "0";
  document.body.appendChild(ta);
  ta.select();
  try { document.execCommand("copy"); done(); } catch { toast("Copy failed — select the text manually"); }
  ta.remove();
}

/* ---- global escape: panel first, then form ---- */
function onGlobalEscape() {
  if (activePanel) { closeDrawer(); return; }
  if ($("versionList").classList.contains("open")) { closeVersionList(); return; }
  if ($("heightInputPop").classList.contains("open")) { $("heightInputPop").classList.remove("open"); return; }
  const errEl = $("worldError");
  if (errEl.textContent) { errEl.textContent = ""; return; }
  document.activeElement?.blur?.();
}

/* ============================================================================
 * 10. BOOT
 * ==========================================================================*/

async function boot() {
  render.mapCanvas = $("mapCanvas");
  render.mapCtx = render.mapCanvas.getContext("2d");
  render.ovCanvas = $("overlayCanvas");
  render.ovCtx = render.ovCanvas.getContext("2d");

  restoreState();
  const urlImport = importFromUrl();
  syncVersionLabel();
  syncVersionListSelection();
  draftVersion = state.world ? state.world.version : LATEST_VERSION;
  syncVersionLabel();
  syncVersionListSelection();

  initRail();
  initDimensionSwitch();
  initWorldForm();
  initBiomePanel();
  initStructuresPanel();
  initSearchPanel();
  initPinsPanel();
  initDisplayPanel();
  initGotoPanel();
  initHeightRail();
  initMapControls();
  initShare();
  initInteractions();

  refreshBiomeListChecks();
  filterBiomeList();
  buildStructureList();
  buildTypeGrid();
  renderPinsList();
  updateDimensionButtons();
  updateRail();
  updateReadouts();
  updateSelectionBar();
  updatePinsBadge();
  setSearchMode(state.search.mode === "structure" ? "structure" : "biome");
  if (state.search.biome) $("searchBiome").value = String(state.search.biome);

  resizeCanvases();

  if (urlImport.error) { $("worldError").textContent = urlImport.error; setMapStatus(urlImport.error, true); }

  try {
    const mod = await cubiomesWasm();
    engineInit(mod);
    $("bootOverlay").classList.add("hidden");
    if (state.world) {
      loadWorld(state.world.seed, state.world.version, state.world.dimension, state.world.y, urlImport.note);
      invalidate();
    } else {
      setMapStatus("Enter a world seed and press Load", true);
    }
  } catch (err) {
    $("bootOverlay").innerHTML = "Failed to initialize the cubiomes engine. explorer.wasm could not be loaded.";
    console.error(err);
    return;
  }
}

if (document.readyState === "loading") document.addEventListener("DOMContentLoaded", boot);
else boot();

// v0.19.0：调试/自动化测试钩子（只读为主；自动化回归与桌面端互通测试用）
window.__we = {
  decodeShareToken, encodeShareToken, state, VERSIONS, LATEST_VERSION, STRUCTURES,
  loadWorld, parseSeedText,
  // v0.20.3：供 3D 地形预览模块复用引擎与配色
  getEngine: () => M, biomeRgb, biomeName,
  // v0.20.4：3D 预览里的结构/出生点标记（视野内、与地图开关一致）
  markers3d: () => collectVisibleStructures().map(s => ({ x: s.x, z: s.z, color: s.color || "#ffffff" })),
};

})();



