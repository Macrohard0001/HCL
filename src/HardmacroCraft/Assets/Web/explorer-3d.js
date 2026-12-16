"use strict";
/* ============================================================================
 * HCL World Explorer — 3D terrain preview (WebGL, 自研渲染)
 *
 * 数据来源（按优先级）：
 *  1) 宿主注入：启动器（WebView2）用 C# 侧 cubiomes（native/bin/Cubiomes.dll
 *     的 hm_height_grid）采样后调用 window.__hm3dLoad(base64, n, span) 传入。
 *  2) 本地 wasm：若 explorer.wasm 导出了 hm_height_grid，则前端自行采样。
 *  3) 都没有 → 提示「当前环境不支持 3D 地形采样」。
 *
 * 渲染：高度网格 → 顶点色（群系色 + 高度明暗）→ 透视矩阵 → 单 draw call。
 * 交互：左键拖拽旋转、滚轮缩放、右键/中键平移、R 重置、Esc 关闭。
 * ==========================================================================*/
(() => {
  const N_DEFAULT = 160;      // 宿主数据默认网格边（格）；每格 = 4 方块（mapApproxHeight 1:4）
  let canvas, gl, prog, bufPos, bufCol, bufIdx, indexCount = 0, ready = false;
  let overlay, hudSeed, hudHint, btnClose, btn3d;
  let genPtr = 0;
  let lastKey = "";
  let host = null;            // { key, ys:Float32Array, ids:Int32Array, n, spanBlocks }
  const cam = { yaw: -0.7, pitch: 0.95, dist: 2200, tx: 0, tz: 0 };

  /* ---------------- 矩阵工具（列主序） ---------------- */
  const sub = (a, b) => [a[0] - b[0], a[1] - b[1], a[2] - b[2]];
  const dot = (a, b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2];
  const cross = (a, b) => [a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]];
  const norm = (a) => { const l = Math.hypot(a[0], a[1], a[2]) || 1; return [a[0] / l, a[1] / l, a[2] / l]; };
  const mat4 = {
    perspective(fovy, aspect, near, far) {
      const f = 1 / Math.tan(fovy / 2), nf = 1 / (near - far);
      return new Float32Array([f / aspect,0,0,0, 0,f,0,0, 0,0,(far+near)*nf,-1, 0,0,2*far*near*nf,0]);
    },
    lookAt(eye, center, up) {
      const z = norm(sub(eye, center)), x = norm(cross(up, z)), y = cross(z, x);
      return new Float32Array([
        x[0],y[0],z[0],0, x[1],y[1],z[1],0, x[2],y[2],z[2],0,
        -dot(x, eye),-dot(y, eye),-dot(z, eye),1,
      ]);
    },
    mul(a, b) {
      const o = new Float32Array(16);
      for (let i = 0; i < 4; i++)
        for (let j = 0; j < 4; j++)
          o[i*4+j] = a[j]*b[i*4] + a[4+j]*b[i*4+1] + a[8+j]*b[i*4+2] + a[12+j]*b[i*4+3];
      return o;
    },
  };

  /* ---------------- WebGL ---------------- */
  const VS = `attribute vec3 aPos; attribute vec3 aCol; uniform mat4 uMVP; varying vec3 vCol;
    void main(){ vCol=aCol; gl_Position=uMVP*vec4(aPos,1.0); }`;
  const FS = `precision mediump float; varying vec3 vCol;
    void main(){ gl_FragColor=vec4(vCol,1.0); }`;

  function compile(type, src) {
    const s = gl.createShader(type);
    gl.shaderSource(s, src); gl.compileShader(s);
    if (!gl.getShaderParameter(s, gl.COMPILE_STATUS)) throw new Error(gl.getShaderInfoLog(s) || "shader");
    return s;
  }
  function initGl() {
    gl = canvas.getContext("webgl", { antialias: true, alpha: false }) || canvas.getContext("experimental-webgl");
    if (!gl) return false;
    prog = gl.createProgram();
    gl.attachShader(prog, compile(gl.VERTEX_SHADER, VS));
    gl.attachShader(prog, compile(gl.FRAGMENT_SHADER, FS));
    gl.linkProgram(prog);
    if (!gl.getProgramParameter(prog, gl.LINK_STATUS)) throw new Error(gl.getProgramInfoLog(prog) || "link");
    gl.useProgram(prog);
    gl.enable(gl.DEPTH_TEST);
    gl.clearColor(0.05, 0.06, 0.075, 1);
    return true;
  }

  /* ---------------- 顶点构建 ---------------- */
  function buildMesh(ys, ids, n, spanBlocks) {
    const n2 = n * n;
    const step = spanBlocks / (n - 1);
    const pos = new Float32Array(n2 * 3);
    const col = new Float32Array(n2 * 3);
    let ymin = Infinity, ymax = -Infinity;
    for (let i = 0; i < n2; i++) { const v = ys[i]; if (v < ymin) ymin = v; if (v > ymax) ymax = v; }
    const yr = Math.max(1, ymax - ymin);
    const we = window.__we;
    for (let j = 0; j < n; j++) {
      for (let i = 0; i < n; i++) {
        const k = j * n + i;
        const h = ys[k];
        pos[k*3] = (i - (n - 1) / 2) * step;
        pos[k*3+1] = (h - ymin) * 1.6 + 8;     // 纵向夸张 1.6 倍，起伏更直观
        pos[k*3+2] = (j - (n - 1) / 2) * step;
        const rgb = (we && we.biomeRgb && we.biomeRgb(ids[k])) || [96, 128, 96];
        const shade = 0.58 + 0.62 * ((h - ymin) / yr);
        col[k*3]   = Math.min(1, rgb[0] / 255 * shade + 0.05);
        col[k*3+1] = Math.min(1, rgb[1] / 255 * shade + 0.05);
        col[k*3+2] = Math.min(1, rgb[2] / 255 * shade + 0.05);
      }
    }
    // WebGL1 默认不支持 32 位索引 → 用 Uint16（顶点数 ≤ 255²=65025 时安全）
    if (n > 255) { console.warn("3D: n too large for uint16 index", n); }
    const idx = new Uint16Array((n - 1) * (n - 1) * 6);
    let p = 0;
    for (let j = 0; j < n - 1; j++) {
      for (let i = 0; i < n - 1; i++) {
        const a = j * n + i, b = a + 1, c = a + n, d = c + 1;
        idx[p++] = a; idx[p++] = c; idx[p++] = b;
        idx[p++] = b; idx[p++] = c; idx[p++] = d;
      }
    }
    upload(pos, col, idx);
    cam.dist = Math.max(900, spanBlocks * 0.75);
    return true;
  }

  function upload(pos, col, idx) {
    if (!bufPos) { bufPos = gl.createBuffer(); bufCol = gl.createBuffer(); bufIdx = gl.createBuffer(); }
    gl.bindBuffer(gl.ARRAY_BUFFER, bufPos); gl.bufferData(gl.ARRAY_BUFFER, pos, gl.STATIC_DRAW);
    gl.bindBuffer(gl.ARRAY_BUFFER, bufCol); gl.bufferData(gl.ARRAY_BUFFER, col, gl.STATIC_DRAW);
    gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, bufIdx); gl.bufferData(gl.ELEMENT_ARRAY_BUFFER, idx, gl.STATIC_DRAW);
    indexCount = idx.length;
  }

  /* ---------------- 数据来源 ---------------- */
  function worldKey() {
    const we = window.__we;
    if (!we || !we.state || !we.state.world) return "";
    const w = we.state.world;
    return `${w.seedStr}|${w.version}|${w.dimension}`;
  }

  // 宿主注入：base64 编码的 [heightDelta(u8), biomeId(u8)] × n²，height = 40 + delta*2
  window.__hm3dLoad = function (b64, n, spanBlocks) {
    try {
      const bin = atob(b64);
      const m = bin.length / 2;
      if (!m) return false;
      const ys = new Float32Array(m), ids = new Int32Array(m);
      for (let i = 0; i < m; i++) {
        ys[i] = 40 + (bin.charCodeAt(i * 2) & 0xff) * 2;
        ids[i] = bin.charCodeAt(i * 2 + 1) & 0xff;
      }
      host = { key: worldKey(), ys, ids, n: Math.round(Math.sqrt(m)), spanBlocks };
      lastKey = "";
      if (overlay && !overlay.hidden) { lastKey = ""; open3d(); }
      return true;
    } catch (e) { return false; }
  };

  function sampleTerrain() {
    const key = worldKey();
    if (key === lastKey && indexCount > 0) return true;

    // 1) 宿主数据
    if (host && host.key === key) {
      if (!ready && !(ready = initGl())) return false;
      buildMesh(host.ys, host.ids, host.n, host.spanBlocks);
      lastKey = key;
      if (hudHint) hudHint.textContent = `${host.n}×${host.n} 格 · 拖拽旋转 / 滚轮缩放 / 右键平移 / R 重置`;
      return true;
    }

    // 2) 本地 wasm
    const we = window.__we;
    const M = we && we.getEngine && we.getEngine();
    if (!M || !we.state || !we.state.world) return false;
    if (typeof M._hm_height_grid !== "function" && !M.asm) {
      // 旧 wasm 没有高度接口 → 交给宿主注入
      if (hudHint) hudHint.textContent = "正在等待启动器采样地形…（浏览器直接打开时 3D 预览不可用）";
      if (window.chrome && window.chrome.webview) window.chrome.webview.postMessage("hm3d-request");
      return false;
    }
    try {
      const w0 = we.state.world;
      if (!genPtr) {
        const size = M.ccall("hm_generator_size", "number", [], []);
        genPtr = M._malloc(size);
        if (!genPtr) return false;
      }
      const big = BigInt.asUintN(64, BigInt(w0.seedStr));
      const lo = Number(big & 0xffffffffn), hi = Number((big >> 32n) & 0xffffffffn);
      M.ccall("hm_setup2", null, ["number","number","number","number","number","number"],
        [genPtr, w0.mc, 0, w0.dimension, lo, hi]);
      const n = N_DEFAULT, cells = n * n;
      const outY = M._malloc(cells * 4), outId = M._malloc(cells * 4);
      if (!outY || !outId) return false;
      const spanCells = n * 4;              // 1:4 缩放 → 覆盖方块数
      const ret = M.ccall("hm_height_grid", "number",
        ["number","number","number","number","number","number","number"],
        [genPtr, 0, 0, n, n, outY, outId]);
      if (ret !== 0) { M._free(outY); M._free(outId); return false; }
      const ys = new Float32Array(M.HEAPF32.buffer, outY, cells).slice();
      const ids = new Int32Array(M.HEAP32.buffer, outId, cells).slice();
      M._free(outY); M._free(outId);
      if (!ready && !(ready = initGl())) return false;
      buildMesh(ys, ids, n, spanCells);
      lastKey = key;
      if (hudHint) hudHint.textContent = `${n}×${n} 格 · 拖拽旋转 / 滚轮缩放 / 右键平移 / R 重置`;
      return true;
    } catch (e) { return false; }
  }

  /* ---------------- 绘制 ---------------- */
  function draw() {
    if (!gl || !indexCount) return;
    const dpr = Math.min(window.devicePixelRatio || 1, 2);
    const w = canvas.clientWidth, h = canvas.clientHeight;
    if (canvas.width !== Math.round(w * dpr) || canvas.height !== Math.round(h * dpr)) {
      canvas.width = Math.round(w * dpr); canvas.height = Math.round(h * dpr);
    }
    gl.viewport(0, 0, canvas.width, canvas.height);
    gl.clear(gl.COLOR_BUFFER_BIT | gl.DEPTH_BUFFER_BIT);
    const cp = Math.cos(cam.pitch), sp = Math.sin(cam.pitch);
    const eye = [cam.tx + cam.dist * cp * Math.cos(cam.yaw), 420 + cam.dist * sp, cam.tz + cam.dist * cp * Math.sin(cam.yaw)];
    const proj = mat4.perspective(Math.PI / 3.4, w / Math.max(1, h), 20, 60000);
    const view = mat4.lookAt(eye, [cam.tx, 60, cam.tz], [0, 1, 0]);
    gl.useProgram(prog);
    gl.uniformMatrix4fv(gl.getUniformLocation(prog, "uMVP"), false, mat4.mul(proj, view));
    const aPos = gl.getAttribLocation(prog, "aPos"), aCol = gl.getAttribLocation(prog, "aCol");
    gl.bindBuffer(gl.ARRAY_BUFFER, bufPos); gl.enableVertexAttribArray(aPos);
    gl.vertexAttribPointer(aPos, 3, gl.FLOAT, false, 0, 0);
    gl.bindBuffer(gl.ARRAY_BUFFER, bufCol); gl.enableVertexAttribArray(aCol);
    gl.vertexAttribPointer(aCol, 3, gl.FLOAT, false, 0, 0);
    gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, bufIdx);
    gl.drawElements(gl.TRIANGLES, indexCount, gl.UNSIGNED_SHORT, 0);
  }

  let raf = 0;
  const requestDraw = () => { if (!raf) raf = requestAnimationFrame(() => { raf = 0; draw(); }); };

  /* ---------------- 交互 ---------------- */
  function bindInput() {
    let dragging = false, panning = false, lx = 0, ly = 0;
    canvas.addEventListener("pointerdown", (e) => {
      e.stopPropagation();
      dragging = e.button === 0; panning = e.button === 2 || e.button === 1;
      lx = e.clientX; ly = e.clientY;
      try { canvas.setPointerCapture(e.pointerId); } catch { }
    });
    canvas.addEventListener("pointermove", (e) => {
      if (!dragging && !panning) return;
      const dx = e.clientX - lx, dy = e.clientY - ly;
      lx = e.clientX; ly = e.clientY;
      if (dragging) {
        cam.yaw += dx * 0.006;
        cam.pitch = Math.max(0.14, Math.min(1.5, cam.pitch + dy * 0.005));
      } else {
        const s = cam.dist * 0.0016;
        cam.tx -= (Math.cos(cam.yaw) * dx + Math.sin(cam.yaw) * dy) * s;
        cam.tz -= (Math.sin(cam.yaw) * dx - Math.cos(cam.yaw) * dy) * s;
      }
      requestDraw();
    });
    const stop = () => { dragging = panning = false; };
    canvas.addEventListener("pointerup", stop);
    canvas.addEventListener("pointercancel", stop);
    canvas.addEventListener("contextmenu", (e) => e.preventDefault());
    canvas.addEventListener("wheel", (e) => {
      e.preventDefault(); e.stopPropagation();
      cam.dist = Math.max(300, Math.min(30000, cam.dist * (1 + Math.sign(e.deltaY) * 0.12)));
      requestDraw();
    }, { passive: false });
    window.addEventListener("keydown", (e) => {
      if (!overlay || overlay.hidden) return;
      if (e.key === "r" || e.key === "R") {
        cam.yaw = -0.7; cam.pitch = 0.95; cam.dist = host ? host.spanBlocks * 0.75 : 2200; cam.tx = cam.tz = 0;
        requestDraw();
      } else if (e.key === "Escape") close3d();
    });
  }

  /* ---------------- 开关 ---------------- */
  function open3d() {
    overlay.hidden = false;
    const we = window.__we;
    if (hudSeed) hudSeed.textContent = we && we.state && we.state.world
      ? `Seed ${we.state.world.seedStr} · ${we.state.world.version}` : "";
    canvas.width = canvas.clientWidth || 800;
    canvas.height = canvas.clientHeight || 600;
    if (!sampleTerrain()) {
      if (hudHint && (!hudHint.textContent || hudHint.textContent.indexOf("等待") < 0))
        hudHint.textContent = "当前环境不支持 3D 地形采样（浏览器直接打开时需启动器提供数据）。";
    } else requestDraw();
    btnClose && btnClose.focus();
  }
  function close3d() { overlay.hidden = true; }

  function boot() {
    overlay = document.getElementById("view3dOverlay");
    canvas = document.getElementById("gl3dCanvas");
    hudSeed = document.getElementById("view3dSeed");
    hudHint = document.getElementById("view3dHint");
    btnClose = document.getElementById("view3dClose");
    btn3d = document.getElementById("toggle3d");
    if (!overlay || !canvas) return;
    if (btn3d) btn3d.addEventListener("click", () => { overlay.hidden ? open3d() : close3d(); });
    if (btnClose) btnClose.addEventListener("click", close3d);
    bindInput();
    window.addEventListener("resize", () => { if (!overlay.hidden) requestDraw(); });
    window.addEventListener("hm-world-changed", () => { if (!overlay.hidden) { lastKey = ""; open3d(); } });
  }

  window.HM3D = { open: open3d, close: close3d, isOpen: () => overlay && !overlay.hidden };

  if (document.readyState === "loading") document.addEventListener("DOMContentLoaded", boot);
  else boot();
})();
