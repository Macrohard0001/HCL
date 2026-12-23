#!/usr/bin/env node
/**
 * 构建期脚本（不提交抓取产物）：把手册文档镜像到 src/HardmacroCraft/Assets/Web/Manual/，
 * 供内置「使用手册」离线查看器使用（与 mirror-wkd.js 同套路）。
 *
 * 用法：node tools/mirror-manual.js [目标目录]
 */
"use strict";
const fs = require("fs");
const path = require("path");

const BASE = "https://www.lrcz.com";
const OUT = path.resolve(process.argv[2] || "src/HardmacroCraft/Assets/Web/Manual");
const CHAPTERS = [
  "getting-started", "interface", "home", "accounts", "skin",
  "download-game", "download-resources", "modpacks",
  "instances", "instance-content", "worlds-servers", "launch-options", "java", "backup-history",
  "logs-diagnosis", "tools", "settings", "faq",
];

(async () => {
  fs.mkdirSync(OUT, { recursive: true });
  let n = 0;
  for (const ch of CHAPTERS) {
    const res = await fetch(`${BASE}/lcml-manual/${ch}.md`);
    if (!res.ok) { console.log("HTTP", res.status, ch); continue; }
    fs.writeFileSync(path.join(OUT, `${ch}.md`), Buffer.from(await res.arrayBuffer()));
    n++;
  }
  console.log("DONE", n, "chapters →", OUT);
})();
