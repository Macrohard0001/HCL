"use strict";
/* ============================================================================
 * HCL World Explorer — 3D terrain preview (WebGL, 自研渲染)
 *
 * 数据来源（按优先级）：
 *  1) 宿主注入：启动器（WebView2）用 C# 侧 cubiomes（native/bin/Cubiomes.dll
 *     的 hm_height_grid）采样后调用 window.__hm3dLoad(base64, n, span, cx, cz) 传入。
 *  2) 本地 wasm：若 explorer.wasm 导出了 hm_height_grid，则前端自行采样。
 *  3) 都没有 → 提示「当前环境不支持 3D 地形采样」。
 *
 * 渲染：高度网格 → 顶点色（群系色 + 高度明暗 + 距离雾）→ 透视矩阵 → 单 draw call。
 *      结构/出生点标记用第二条 POINTS 管线叠在地形表面。
 * 交互：左键拖拽旋转、滚轮缩放、右键/中键平移、R 重置、Esc 关闭。
 * ==========================================================================*/
(() => {
  const N_DEFAULT = 160;      // 宿主数据默认网格边（格）；每格 = 4 方块（mapApproxHeight 1:4）
  const PITCH_DEFAULT = 0.62; // v0.20.4：更斜的默认视角（此前 0.95 近乎俯视，缺立体感）
  const YAW_DEFAULT = -0.62;
  const SKY = [0.043, 0.075, 0.106];   // 与 CSS 天空渐变下半段一致，雾色与之融合

  let canvas, gl, prog, progPts, bufPos, bufCol, bufIdx, bufPtPos, bufPtCol, indexCount = 0, ptCount = 0;
  let ready = false;
  let overlay, hudSeed, hudHint, btnClose, btn3d;
  let genPtr = 0;
  let lastKey = "";
  let host = null;            // { key, ys:Float32Array, ids:Int32Array, n, spanBlocks, cx, cz }
  let mesh = null;            // { ys, n, step, ymin }
  let markers = [];           // [{ x, z, color }] 世界坐标
  const cam = { yaw: YAW_DEFAULT, pitch: PITCH_DEFAULT, dist: 2200, tx: 0, tz: 0 };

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
  const VS = `attribute vec3 aPos; attribute vec3 aCol; uniform mat4 uMVP; uniform vec3 uEye;
    varying vec3 vCol; varying float vDist;
    void main(){ vCol=aCol; vDist=length(aPos-uEye); gl_Position=uMVP*vec4(aPos,1.0); }`;
  const FS = `precision mediump float; varying vec3 vCol; varying float vDist;
    uniform vec3 uFog; uniform vec2 uFogRange;
    void main(){
      float f = smoothstep(uFogRange.x, uFogRange.y, vDist);
      gl_FragColor = vec4(mix(vCol, uFog, f * 0.85), 1.0);
    }`;
  const VS_PT = `attribute vec3 aPos; attribute vec3 aCol; uniform mat4 uMVP; uniform float uSize;
    varying vec3 vCol;
    void main(){ vCol=aCol; gl_PointSize=uSize; gl_Position=uMVP*vec4(aPos,1.0); }`;
  const FS_PT = `precision mediump float; varying vec3 vCol;
    void main(){
      vec2 d = gl_PointCoord - vec2(0.5);
      float r = length(d) * 2.0;
      if (r > 1.0) discard;
      float ring = smoothstep(0.62, 0.86, r);
      gl_FragColor = vec4(mix(vCol, vec3(1.0), ring * 0.92), 1.0);
    }`;

  function compile(type, src) {
    const s = gl.createShader(type);
    gl.shaderSource(s, src); gl.compileShader(s);
    if (!gl.getShaderParameter(s, gl.COMPILE_STATUS)) throw new Error(gl.getShaderInfoLog(s) || "shader");
    return s;
  }
  function link(vs, fs) {
    const p = gl.createProgram();
    gl.attachShader(p, compile(gl.VERTEX_SHADER, vs));
    gl.attachShader(p, compile(gl.FRAGMENT_SHADER, fs));
    gl.linkProgram(p);
    if (!gl.getProgramParameter(p, gl.LINK_STATUS)) throw new Error(gl.getProgramInfoLog(p) || "link");
    return p;
  }
  function initGl() {
    gl = canvas.getContext("webgl", { antialias: true, alpha: true, premultipliedAlpha: false })
      || canvas.getContext("experimental-webgl");
    if (!gl) return false;
    prog = link(VS, FS);
    progPts = link(VS_PT, FS_PT);
    gl.useProgram(prog);
    gl.enable(gl.DEPTH_TEST);
    // alpha 透明 → 由 CSS 天空渐变透出来（比单色 clear 更像参考站点的立体预览）
    gl.clearColor(0, 0, 0, 0);
    return true;
  }

  /* ---------------- 顶点构建 ---------------- */
  function buildMesh(ys, ids, n, spanBlocks) {
    const n2 = n * n;
    const step = spanBlocks / n;
    const sideQuads = 4 * (n - 1);
    const total = n2 + sideQuads * 4;
    const pos = new Float32Array(total * 3);
    const col = new Float32Array(total * 3);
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
    const mainIdx = (n - 1) * (n - 1) * 6;
    const idx = new Uint16Array(mainIdx + sideQuads * 6);
    let p = 0;
    for (let j = 0; j < n - 1; j++) {
      for (let i = 0; i < n - 1; i++) {
        const a = j * n + i, b = a + 1, c = a + n, d = c + 1;
        idx[p++] = a; idx[p++] = c; idx[p++] = b;
        idx[p++] = b; idx[p++] = c; idx[p++] = d;
      }
    }

    // v0.20.4：四周「剖面」裙边 —— 让地形像一块实体地形模型，而不是悬空纸片
    const topY = k => pos[k*3+1];
    const bottom = -56;
    const rock = [0.29, 0.27, 0.25];
    let v = n2, ip = mainIdx;
    const pushSide = (k1, k2) => {
      const x1 = pos[k1*3], z1 = pos[k1*3+2], x2 = pos[k2*3], z2 = pos[k2*3+2];
      const y1 = topY(k1), y2 = topY(k2);
      const quad = [[x1, y1, z1], [x1, bottom, z1], [x2, y2, z2], [x2, bottom, z2]];
      for (const [x, y, z] of quad) {
        pos[v*3] = x; pos[v*3+1] = y; pos[v*3+2] = z;
        const s = 0.75 + 0.5 * ((y - bottom) / Math.max(1, 160));
        col[v*3] = rock[0] * s; col[v*3+1] = rock[1] * s; col[v*3+2] = rock[2] * s;
        v++;
      }
      const b0 = v - 4;
      idx[ip++] = b0; idx[ip++] = b0 + 1; idx[ip++] = b0 + 2;
      idx[ip++] = b0 + 2; idx[ip++] = b0 + 1; idx[ip++] = b0 + 3;
    };
    for (let i = 0; i < n - 1; i++) pushSide(i, i + 1);                       // 北
    for (let i = 0; i < n - 1; i++) pushSide((n - 1) * n + i + 1, (n - 1) * n + i); // 南
    for (let j = 0; j < n - 1; j++) pushSide((j + 1) * n, j * n);            // 西
    for (let j = 0; j < n - 1; j++) pushSide(j * n + n - 1, (j + 1) * n + n - 1);  // 东

    upload(pos, col, idx, v);
    mesh = { ys, n, step, ymin };
    cam.dist = Math.max(760, spanBlocks * 0.92);
    rebuildMarkers();
    return true;
  }

  function upload(pos, col, idx, vcount) {
    if (!bufPos) { bufPos = gl.createBuffer(); bufCol = gl.createBuffer(); bufIdx = gl.createBuffer(); }
    gl.bindBuffer(gl.ARRAY_BUFFER, bufPos); gl.bufferData(gl.ARRAY_BUFFER, pos.subarray(0, vcount * 3), gl.STATIC_DRAW);
    gl.bindBuffer(gl.ARRAY_BUFFER, bufCol); gl.bufferData(gl.ARRAY_BUFFER, col.subarray(0, vcount * 3), gl.STATIC_DRAW);
    gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, bufIdx); gl.bufferData(gl.ELEMENT_ARRAY_BUFFER, idx, gl.STATIC_DRAW);
    indexCount = idx.length;
  }

  /* ---------------- 结构标记（POINTS 管线） ---------------- */
  function heightAt(lx, lz) {
    if (!mesh) return 40;
    const { ys, n, step, ymin } = mesh;
    const i = Math.round(lx / step + (n - 1) / 2);
    const j = Math.round(lz / step + (n - 1) / 2);
    if (i < 0 || j < 0 || i >= n || j >= n) return null;
    return (ys[j * n + i] - ymin) * 1.6 + 8;
  }

  function rebuildMarkers() {
    if (!gl || !mesh || !host) return;
    const half = host.spanBlocks / 2;
    const pos = [], col = [];
    for (const m of markers) {
      const lx = m.x - host.cx, lz = m.z - host.cz;
      if (Math.abs(lx) > half || Math.abs(lz) > half) continue;
      const y = heightAt(lx, lz);
      if (y === null) continue;
      pos.push(lx, y + 10, lz);
      const hex = String(m.color || "#ffffff").replace("#", "");
      const r = parseInt(hex.slice(0, 2), 16) / 255;
      const g = parseInt(hex.slice(2, 4), 16) / 255;
      const b = parseInt(hex.slice(4, 6), 16) / 255;
      col.push(r || 1, g || 1, b || 1);
    }
    ptCount = pos.length / 3;
    if (!bufPtPos) { bufPtPos = gl.createBuffer(); bufPtCol = gl.createBuffer(); }
    gl.bindBuffer(gl.ARRAY_BUFFER, bufPtPos);
    gl.bufferData(gl.ARRAY_BUFFER, new Float32Array(pos), gl.STATIC_DRAW);
    gl.bindBuffer(gl.ARRAY_BUFFER, bufPtCol);
    gl.bufferData(gl.ARRAY_BUFFER, new Float32Array(col), gl.STATIC_DRAW);
  }

  /* ---------------- 数据来源 ---------------- */
  function worldKey() {
    const we = window.__we;
    if (!we || !we.state || !we.state.world) return "";
    const w = we.state.world;
    return `${w.seedStr}|${w.version}|${w.dimension}`;
  }

  // 宿主注入：base64 编码的 [heightDelta(u8), biomeId(u8)] × n²，height = 40 + delta*2
  // v0.20.4：追加中心世界坐标（cx, cz），页面对齐当前地图视野中心采样。
  window.__hm3dLoad = function (b64, n, spanBlocks, cx, cz) {
    try {
      const bin = atob(b64);
      const m = bin.length / 2;
      if (!m) return false;
      const ys = new Float32Array(m), ids = new Int32Array(m);
      for (let i = 0; i < m; i++) {
        ys[i] = 40 + (bin.charCodeAt(i * 2) & 0xff) * 2;
        ids[i] = bin.charCodeAt(i * 2 + 1) & 0xff;
      }
      host = {
        key: worldKey(), ys, ids, n: Math.round(Math.sqrt(m)), spanBlocks,
        cx: Number(cx) || 0, cz: Number(cz) || 0,
      };
      lastKey = "";
      if (overlay && !overlay.hidden) { lastKey = ""; open3d(); }
      return true;
    } catch (e) { return false; }
  };

  // v0.20.4：结构/出生点标记（世界坐标 + 颜色），超出采样范围自动忽略
  window.__hm3dMarkers = function (list) {
    markers = Array.isArray(list) ? list : [];
    rebuildMarkers();
    requestDraw();
  };

  /** 向宿主请求以当前地图中心为基准的高度数据。 */
  function requestHostData() {
    const we = window.__we;
    const x = Math.round(we && we.state && we.state.view ? we.state.view.x : 0);
    const z = Math.round(we && we.state && we.state.view ? we.state.view.z : 0);
    // 已有同一世界、同一采样中心（按 4 格对齐）的数据 → 不重复请求，避免加载回环
    if (host && host.key === worldKey()
      && Math.round(host.cx / 4) === Math.round(x / 4)
      && Math.round(host.cz / 4) === Math.round(z / 4)) return false;
    if (window.chrome && window.chrome.webview && window.chrome.webview.postMessage) {
      window.chrome.webview.postMessage(JSON.stringify({ type: "hm3d-request", x, z }));
      return true;
    }
    return false;
  }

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
      requestHostData();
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
      host = { key, ys, ids, n, spanBlocks: spanCells, cx: 0, cz: 0 };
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
    const mvp = mat4.mul(proj, view);

    gl.useProgram(prog);
    gl.uniformMatrix4fv(gl.getUniformLocation(prog, "uMVP"), false, mvp);
    gl.uniform3fv(gl.getUniformLocation(prog, "uEye"), eye);
    gl.uniform3fv(gl.getUniformLocation(prog, "uFog"), SKY);
    const span = (mesh ? mesh.step * mesh.n : 640);
    gl.uniform2f(gl.getUniformLocation(prog, "uFogRange"), span * 1.1, span * 2.6);
    const aPos = gl.getAttribLocation(prog, "aPos"), aCol = gl.getAttribLocation(prog, "aCol");
    gl.bindBuffer(gl.ARRAY_BUFFER, bufPos); gl.enableVertexAttribArray(aPos);
    gl.vertexAttribPointer(aPos, 3, gl.FLOAT, false, 0, 0);
    gl.bindBuffer(gl.ARRAY_BUFFER, bufCol); gl.enableVertexAttribArray(aCol);
    gl.vertexAttribPointer(aCol, 3, gl.FLOAT, false, 0, 0);
    gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, bufIdx);
    gl.drawElements(gl.TRIANGLES, indexCount, gl.UNSIGNED_SHORT, 0);

    if (ptCount > 0) {
      gl.useProgram(progPts);
      gl.uniformMatrix4fv(gl.getUniformLocation(progPts, "uMVP"), false, mvp);
      gl.uniform1f(gl.getUniformLocation(progPts, "uSize"), Math.max(11, Math.min(26, 9000 / cam.dist * dpr)));
      const pPos = gl.getAttribLocation(progPts, "aPos"), pCol = gl.getAttribLocation(progPts, "aCol");
      gl.bindBuffer(gl.ARRAY_BUFFER, bufPtPos); gl.enableVertexAttribArray(pPos);
      gl.vertexAttribPointer(pPos, 3, gl.FLOAT, false, 0, 0);
      gl.bindBuffer(gl.ARRAY_BUFFER, bufPtCol); gl.enableVertexAttribArray(pCol);
      gl.vertexAttribPointer(pCol, 3, gl.FLOAT, false, 0, 0);
      gl.drawArrays(gl.POINTS, 0, ptCount);
    }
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
        cam.yaw = YAW_DEFAULT; cam.pitch = PITCH_DEFAULT;
        cam.dist = host ? Math.max(760, host.spanBlocks * 0.92) : 2200;
        cam.tx = cam.tz = 0;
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
    // v0.20.4：对齐当前地图中心 —— 请求宿主按视野中心重新采样
    requestHostData();
    // v0.20.4：叠加结构/出生点标记（与地图上的开关、范围一致）
    if (we && we.markers3d) {
      try { window.__hm3dMarkers(we.markers3d()); } catch { /* 枚举未就绪时忽略 */ }
    }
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
