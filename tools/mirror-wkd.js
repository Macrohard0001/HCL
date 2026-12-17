#!/usr/bin/env node
/**
 * 构建期脚本（不提交抓取产物）：把参考站点 wkd.gg 的世界探索器页面镜像到
 * src/HardmacroCraft/Assets/Web/Mirror/，供离线兜底使用。
 *
 * 用法：node tools/mirror-wkd.js [目标目录]
 * 产物目录已加入 .gitignore —— 源码仓库里不包含任何抓取文件，只有打包产物带。
 */
"use strict";

const fs = require("fs");
const path = require("path");

const BASE = "https://wkd.gg";
const PAGE = "/minecraft/world-explorer/";
const OUT = path.resolve(process.argv[2] || "src/HardmacroCraft/Assets/Web/Mirror");
const TEXT_EXT = new Set([".html", ".js", ".css", ".json", ".svg"]);

// 站点页面之外、运行时才按需加载的资源（白名单补齐，防止交互路径漏抓）
const EXTRA = [
  "/minecraft/world-explorer/generator.wasm",
  "/minecraft/world-explorer/generator-plain.wasm",
  "/minecraft/world-explorer/java-overworld.wasm",
  "/minecraft/world-explorer/java-overworld-plain.wasm",
  "/minecraft/world-explorer/java-end.wasm",
  "/minecraft/world-explorer/bedrock-features.wasm",
  "/minecraft/world-explorer/structure-sprites-index.json",
  "/minecraft/world-explorer/structure-sprites.png",
  "/minecraft/world-explorer/icon/favicon.ico",
  "/minecraft/world-explorer/icon/favicon-32x32.png",
  "/minecraft/world-explorer/icon/favicon-16x16.png",
  "/minecraft/world-explorer/icon/apple-touch-icon.png",
  "/shared/analytics.js",
];

const seen = new Set();
const queue = [PAGE, ...EXTRA];
let saved = 0;

function resolvePath(ref, fromPath) {
  if (!ref) return null;
  ref = ref.trim().replace(/^["']|["']$/g, "");
  if (!ref || ref.startsWith("#") || ref.startsWith("data:") || ref.startsWith("javascript:")) return null;
  if (ref.startsWith("http://") || ref.startsWith("https://")) {
    let u;
    try { u = new URL(ref); } catch { return null; }
    if (u.host !== "wkd.gg") return null;
    return u.pathname;
  }
  const dir = fromPath.endsWith("/") ? fromPath : path.posix.dirname(fromPath);
  if (!ref.startsWith("/")) ref = path.posix.join(dir, ref);
  try { return new URL(ref, BASE).pathname; } catch { return null; }
}

function scan(text, fromPath) {
  const found = new Set();
  // 页面/脚本里出现的站内路径与同类资源文件名
  for (const m of text.matchAll(/(?:src|href)\s*=\s*["']([^"']+)["']/g)) found.add(resolvePath(m[1], fromPath));
  for (const m of text.matchAll(/["'`](\/[\w./-]+\.(?:js|css|json|wasm|png|webp|svg|jpg|ico))["'`]/g)) found.add(resolvePath(m[1], fromPath));
  for (const m of text.matchAll(/["'`]([\w./-]+\.(?:wasm|json|png|webp|svg|js))["'`]/g)) found.add(resolvePath(m[1], fromPath));
  // 只抓本页目录与 /shared/，避免顺着站内链接把整站镜像下来
  return [...found].filter(p => p && /^\/(minecraft\/world-explorer|shared)\//.test(p));
}

async function fetchOne(p) {
  const url = BASE + p + (p.endsWith("/") ? "" : "");
  const res = await fetch(url);
  if (!res.ok) { console.log("HTTP", res.status, p); return null; }
  const buf = Buffer.from(await res.arrayBuffer());
  const ext = path.extname(p).toLowerCase();
  if (TEXT_EXT.has(ext) || p.endsWith("/")) {
    // 站内绝对地址改写为根相对，离线镜像才能整站搬运
    const text = buf.toString("utf8").split("https://wkd.gg/").join("/");
    return { buf: Buffer.from(text, "utf8"), text };
  }
  return { buf };
}

(async () => {
  while (queue.length) {
    const p = queue.shift();
    if (seen.has(p)) continue;
    seen.add(p);
    let item;
    try { item = await fetchOne(p); } catch (e) { console.log("ERR", p, e.message); continue; }
    if (!item) continue;
    let dest = path.join(OUT, p);
    if (p.endsWith("/")) dest = path.join(dest, "index.html");
    if (!dest.startsWith(OUT)) continue;
    fs.mkdirSync(path.dirname(dest), { recursive: true });
    fs.writeFileSync(dest, item.buf);
    saved++;
    console.log("SAVE", p, item.buf.length);
    if (item.text) for (const nxt of scan(item.text, p)) if (!seen.has(nxt)) queue.push(nxt);
  }
  console.log("DONE", saved, "files →", OUT);
})();
