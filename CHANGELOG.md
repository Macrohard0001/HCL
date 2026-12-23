# 更新日志

所有 notable 变更记录于此。格式参照 [Keep a Changelog](https://keepachangelog.com/)，版本号遵循语义化。

## v0.20.8

**种子地图 UI 重整：小窗 / 沉浸模式 + 种子地图设置 + 网页版汉化开关 + 速通工具箱超迷你窗口**

- **种子地图 UI**：修正窗口标题误显示为「史莱姆挂机点查询」的问题；半径占位符不再被截断；「生物群系地图（世界探索器）」模式项精简为「生物群系」；种子框支持回车直接生成。
- **小窗模式**：地图右上角新增悬浮按钮，一键收起模式行 / 侧栏 / 图例并缩到 680×540，挂机查询更轻便；再点还原。
- **沉浸模式**：只留地图画布（工具栏 / 模式行 / 图例全部收起、边距归零）；再点退出。两个悬浮按钮在网页与原生地图模式下都可用。
- **种子地图设置**（⚙ 弹出面板）：① 网页探索器界面语言 —— 跟随站点（英文）/ 中文（注入汉化词表，覆盖菜单、常见群系与结构名）/ English；② 是否打开工具即进入网页探索器（默认开，记忆保存）。
- **速通工具箱超迷你窗口**：顶部新增「迷你」开关，只留计时器 + 圈数，缩到 250×180（可与置顶叠加，多窗口挂机场景）；再点还原布局与尺寸。
- **内置使用手册**：工具页新增「使用手册」入口 —— 完整离线文档（快速上手 / 账号与皮肤 / 下载 / 实例 / 排错与工具 / 设置与帮助 六大组 18 章），左侧章节导航 + 关键词过滤，章节间链接跳转，无需联网即可查阅。
- 回归：978 通过 / 0 失败。

## v0.20.7

**本地探索器版本陈旧修正 + 工具页布局继续整理**

- **本地探索器不再是旧版本**：① 内置页面镜像在构建期重新生成，与站点当前版一致（新增主题 / 版本表 / 结构检索 worker 等资源）；② WebView2 初始化时清除磁盘缓存 —— 虚拟域名跨版本不变，缓存命中旧资源会让离线页面停留在旧版。
- **日志查看器**：日志内容区改为随窗口拉伸（此前写死最大高度 380px，窗口拉大后底部整片空白）；为此工具宿主新增「填充」模式（跳过外层滚动容器但保留统一边距，避免滚动容器把拉伸行压塌）。
- **边距统一**：服务器状态 / 基岩版工具的提示行边距对齐到其余工具页的 10px。
- 回归：978 通过 / 0 失败。

## v0.20.6

**工具页面布局整理 + 下载页扁平化 + 单文件真单文件 + 材质与内存读数修正**

- **工具窗口布局**：按内容量重设各工具窗口初始尺寸（小工具不再打开就是大片空白）；工具内容随窗口宽度自适应铺开；工具入口网格在宽窗口下居中。
- **种子地图顶栏**：修正半径输入框错位（此前落在 8px 间隔列、与「随机」按钮重叠）；满窗铺放时补回统一内边距，并声明最小窗口尺寸，窄窗不再挤压控件。
- **世界地图工具**：不再满窗铺放（扫描 / 选择 / 生成面板改为窗口内带边距的正常布局）。
- **世界探索器默认网页版**：打开工具即进入网页模式（在线优先，离线使用内置页面），🌐 按钮随时可在网页 / 原生地图间切换，不再要求先生成原生地图。
- **下载游戏页**：移除版本列表外层卡片子容器，标题、筛选、版本列表与翻页直接排布在主容器中。
- **真正单文件**：单文件发布不再输出 `Assets/`、依赖项 XML 文档与 Linux 原生库，产物只有一个 `HardmacroCraftLauncher.exe`（网页资源已内嵌，首次运行按目录层级解压到本地缓存）。
- **Fluent 窗体材质**：移除依赖私有接口的毛玻璃 / 液态玻璃两档（在 Win11 上会导致窗口全透明 / 黑块 / 文字发虚 / 掉帧），仅保留系统官方 Mica 与亚克力两档，不支持的系统自动回退为不透明外观；旧配置自动迁移。
- **内存占用显示**：启动器内存读数改用 PSAPI `PROCESS_MEMORY_COUNTERS_EX2.PrivateWorkingSetSize`（系统统计字段，与任务管理器同口径），修正此前自行遍历工作集页表导致的读数失真。
- **窗口焦点**：世界地图 / 截图查看窗口打开后主动切前台。
- 回归：978 通过 / 0 失败。

## v0.20.5

**网页探索器离线可用（内置离线页面）**

- 新增离线页面资源：`Assets/Web/Mirror/`（构建期由 `tools/mirror-wkd.js` 生成，目录已加入 `.gitignore`，源码仓库不随附，只有打包产物包含）。
- 离线兜底顺序改为：内置离线页面（`hcl.mirror` 虚拟域名，路径与原站一致，绝对路径资源与 Web Worker / wasm 均可正常加载）→ 缺失才退回自研内置 `Explorer.html`。在线时仍直连站点。
- WebView2 缺失时，系统浏览器兜底同样优先打开本地镜像（回环服务以镜像目录为根）。
- 离线实测（无外网 + 无头 Chromium）：地图、群系名、结构图标、版本下拉全部正常渲染。
- 回归：979 通过 / 0 失败。

## v0.20.4

**网页探索器：内置浏览器直连站点 + 单文件版自带资源**

- **在线优先**：🌐 网页模式改为内置 WebView2 直接连接参考站点（`wkd.gg/world-explorer`），体验与网页完全一致；探测不可达或导航失败时自动切换到内置离线探索器（本地 cubiomes-wasm），状态栏给出说明。WebView2 运行时缺失时，也优先用系统浏览器打开在线站点，离线才起本地回环服务。
- **单文件版自带网页资源**：`Assets/Web` 现在同时编译进程序集；只分发 `HardmacroCraftLauncher.exe` 时，首次运行自动解压到 `%LOCALAPPDATA%\HardmacroCraft\web-assets\<版本>`。WebView2 虚拟域名映射与本地回环服务统一走 `Services/WebAssets.Root`。
- **3D 预览打磨**：默认视角更斜（俯角 0.62）、透明清屏 + CSS 天空渐变、四周生成剖面裙边（像一块实体地形模型）、结构/出生点用 POINTS 管线叠在地表、采样范围跟随当前地图中心而不是固定 (0,0)。
- **版本下拉对齐参考站点**：1.18.2 起标注 `3D`，更早版本标注 `Map only`（不再一律显示 Java）。
- **结构图标**：按参考站点规格放大到 20px 方格，村庄 / 海底神殿 / 林地府邸 / 掠夺者前哨配色改为参考站点色系。
- 回归：974 通过 / 0 失败（新增第 57 节在线探索器、内嵌资源与 3D 打磨断言）。

## v0.20.3

**3D 立体地形预览（网页探索器，自研 WebGL 渲染）**

参考站点的「3D 地形」此前完全没有。本版补齐：

- **原生层**：`hm_glue.c` 新增 `hm_height_grid`（cubiomes `mapApproxHeight` 薄封装，水平 1:4），导出进 `Cubiomes.dll` / `libCubiomes.so`；C# 侧 `CubiomesEngine.HeightGrid(x, z, w, h)` 返回地表高度 + 逐格群系。
- **渲染层**：新增 `explorer-3d.js`，纯 WebGL 自研（不依赖 three.js 等库）——160×160 高度网格 → 顶点色（群系配色 + 高度明暗）→ 透视投影 → 单次 draw call；左键拖拽旋转、滚轮缩放、右键平移、`R` 重置、`Esc` 关闭。
- **数据链路**：网页在启动器（WebView2）内运行时，C# 采样后 base64 注入（`window.__hm3dLoad`）；网页侧也保留本地 wasm 采样路径（待 wasm 更新后自动启用）。浏览器直接打开时 3D 按钮会提示需启动器提供数据。
- **入口**：地图右下控制列新增「3D」按钮，全屏覆盖层 + 底部信息栏（种子/版本/网格规模/操作提示）。

验证：无头 Chromium（swiftshader WebGL）注入合成高度数据后截图确认立体地形、群系配色、光照与交互均正常；原生高度接口用 ctypes 与单元测试双重验证（964 通过 / 0 失败）。

## v0.20.2

**网页探索器体验还原（对照参考站点逐项补齐视觉差异）**

说明：网页版为独立实现（UI 自绘 + 开源 cubiomes 编译的 wasm 引擎），未复制参考站点的源码与美术素材；本节只做观感/交互对齐。

- **地图常驻群系标签**：放大到常用比例尺即可看到 Forest / Plains / Snowy Taiga / Dark Forest 等群系名称直接标注在地图上（此前阈值过严，默认视口完全看不到标签）。标签使用深色字 + 浅色描边，浅色群系上也清晰。
- **结构象形图标**：结构标记从统一方块点改为「彩色圆角底 + 白色象形符号」，按结构类型区分房屋（村庄/林地府邸）、三角尖顶（神殿/金字塔）、城垛塔（要塞/堡垒/堡垒遗迹）、船（沉船）、门框（废弃传送门）、建筑群（远古城市）、出生点 X 标记；远处仍回落为方块点。
- **顶部栏品牌化与窄屏适配**：站名改为大写粗体 + 发光图标；新增 1220px / 980px 两档断点，窄窗口下依次隐藏已加载摘要、站名文字与种子标签——修复此前窄窗口 `Load` 与 `Share` 按钮互相重叠裁切。

## v0.20.1

**网页探索器真机渲染修复（真实浏览器验证：从"永远白屏"到可用）**

用无头 Chromium 实际加载网页版并截图复现，定位到两个致命前端缺陷——此前"网页版不可用 / 没有对齐"的根因不是样式差异，而是页面根本没渲染出来：

- **无限自我重载**：`pageshow` 事件在每次页面加载都会触发，旧代码无条件 `location.reload()`，导致页面一打开就反复重载，in-flight 的 `explorer.wasm` 请求被反复打断（控制台 `TypeError: Failed to fetch`），引擎永远停在 "Initializing cubiomes engine…"。现改为仅在 bfcache 恢复（`e.persisted`）时重载。
- **地图只画中心一块**：新生成的 tile 只标记了覆盖层重绘、没有标记底图重绘，而底图只在 `mapDirty` 时绘制；于是首帧之后陆续生成的地图块永不显示，画面只有正中一小块彩色、其余全黑并永久卡在 "Preparing the map…"——必须手动改变窗口大小（触发视图变更）才会突然正常。现每生成一块即标记底图重绘。
- **首次布局尺寸未定**：视口尺寸变化时自动重排 tile，修复首次加载只规划一块的时序问题。
- **引擎未就绪不再生成 tile**：修复 `M._malloc` 空指针异常。
- **Y 高度轨刻度左置**：原先刻度在轨道右侧、被视口右缘裁掉（`-320 / +320 / Surface` 显示不全）。
- 单帧地图生成预算 8→16ms，首屏更快铺满。

验证：本地无头 Chromium（1440×900 / 1024×700 / 1600×1000 三档）实际加载并截图，地图完整铺满、状态行正常清空、零控制台错误。

## v0.20.0

**Mods 页体验补齐 + 工具页去广告 + 全页面排版收紧**

### Mods 下载页

- **加载器图标**：搜索结果按项目分类识别 Fabric / Forge / NeoForge / Quilt，行内显示对应加载器图标（复用加载器选择窗同一套图标资源，点击悬停可见名称）。
- **版本筛选增强**：目标版本下拉合并常用游戏版本（1.21.4 → 1.8.9，未安装也可筛选）与已安装版本，按数字版本降序排列。
- **中文译名**：内置流行 mod 中文译名词典（100+ 条，JEI / 钠优化 / 机械动力 / 暮色森林等），命中即在标题旁显示译名；未收录不显示。
- **复选框裁切修复**：勾选列 40 → 46px 并给复选框最小尺寸（Win10/Metro 主题下仍被裁切的回归问题）。
- **详情加载失败修复**：详情平台改按命中记录自身来源（hit.Source）判定 —— 此前 CurseForge 项目 id 解析失败会错走 Modrinth 端点必然 404；图标加载独立容错，网络抖动不再吞掉整次详情正文。
- **顶部副标题移除**（与全局一致）；CurseForge 未配 API Key 的引导改在搜索时出现在底部状态行；排版收紧（页边距 / 卡片间距 / 行高）。

### 其他下载页

- 光影 / 数据包 / 资源包 / 整合包页补齐「单击结果行 → 页内详情覆盖层」（返回按钮回列表），对齐 Mods 页体验。

### 工具页

- **去除第三方启动器推广**：Horizon（Rust 版 MC）工具整体移除；基岩版工具移除 LeviLauncher 下载与文档入口（BDS 官方服务端下载与商店版检测等本地功能保留）。全应用不再包含任何第三方启动器下载链接。
- **工具窗口焦点修复**：打开工具窗口后明确激活并聚焦，不再出现"点了没反应、窗口被压在后面"。

### 页面样式

- 移除所有页面顶部的大标题与小字描述（主页 / 版本 / 实例 / 任务中心 / 设置 / 多人联机 / 下载页 / Mod 设置等），内容上移、顶部更紧凑。

### 世界探索器（种子地图工具）

- **网页模式兜底增强**：默认网页模式下 WebView2 不可用时，自动改走本地回环服务 + 系统浏览器打开网页版（此前静默回退原生地图，用户感知为"网页版不可用"）；两种模式均失败才留在原生地图。
- **🌐 切换按钮双态**：网页模式时图标切为 🗺，点击切回原生地图；原生模式显示 🌐 进入网页版。

## v0.19.0

**世界探索器网页版全面重写（对齐 wkd.gg）+ 网页模式成为默认视图**

### 世界探索器（种子地图工具）

- **网页探索器全面重写**：本地 Explorer.html 此前只是简陋工具条，现按 wkd.gg/minecraft/world-explorer 的布局与交互**逐项对齐、独立实现**（引擎仍是本地 cubiomes-wasm，不照搬对方代码）：
  - **布局**：页头种子表单（种子 + 随机 + 版本下拉按钮 + Load/Apply 双态）+ 左侧图标栏（Biomes / Structures / Find / Pins / Display / Go to / Help）+ 右侧抽屉面板（310px，Esc 关闭）+ 地图上方维度切换（主世界 / 下界 / 末地 / Soon 占位）+ 右侧 Y 高度竖轨（Surface/Underground 刻度 + 数字输入）+ 右下角缩放/复位/全屏/导出按钮列 + 底部坐标与比例尺读数 + 选中信息条 + Toast。
  - **地图引擎**：双 canvas（生物群系层 + 标记层）；视口分块渲染（大图不再卡死）；滚轮锚点缩放（指数手感）、拖拽平移 + 惯性衰减、双指捏合、键盘导航（+/− 缩放、方向键平移、Enter 选中中心）；缩放范围与 wkd 一致（最远一屏 10.5 万格 / 最近 12px/格）；世界边界 ±29,999,984 越界遮罩。
  - **覆盖层**：群系高亮 + 调暗未高亮（dimOthers）、群系边界、群系标签、区块网格（间距随缩放 16→32768 自动分档）、史莱姆区块（绿色方块，JS 实现 Java 48 位 LCG 算法）、结构点/图标三态显隐（icon/dot/hidden 阈值对齐 wkd 数据）、选中四角括号准星。
  - **面板功能**：群系列表过滤 + Find 直达；结构 Defaults/All/None 预设 + 隐藏类型 "Zoom in" 提示；最近生物群系搜索（环形扩张 + 进度文案）与最近结构搜索（结果分页 10 条/页 + 下界结果 ×8 主世界门坐标）；Pins 保存地点（改名 / 跳转 / 删除撤销 Toast，localStorage 持久化）；Display 主题三态（深色默认 / 浅色 / 跟随系统）；坐标跳转（±29,999,984 校验）；导出 PNG 带种子水印。
  - **状态持久化**：世界/视图/显示选项/结构开关全量 localStorage + URL 紧凑链接（v1 格式，与 wkd.gg 及桌面端分享链接双向互通）。
  - UI 文案英文（对齐 wkd.gg）。
- **网页模式成为默认视图**：生成种子地图后自动进入网页探索器；WebView2 运行时不可用时静默回退本地内置原生地图（点 🌐 仍可走系统浏览器兜底）。

## v0.18.0

**Fluent 窗体材质四选一 + 侧栏平滑滚动 + 版本管理页游戏目录直达**

### 窗体材质（Fluent 壳，设置 → 外观）

- **四选一材质**：传统（Mica 云母，默认）/ 亚克力（Acrylic）/ 毛玻璃（Win10 式 DWM 模糊）/ 液态玻璃（近似）——下拉切换即时生效并保存，随深浅色热切换自动保持。Mica / Acrylic 走 Wpf.Ui 官方通道；毛玻璃 / 液态玻璃走 DWM AccentPolicy 私有接口，个别环境（远程会话 / 旧系统）不支持时保持原材质不崩。
- **液态玻璃说明**：调研确认 Win11 至今没有公开的 DWM「液态玻璃」API（官方 SystemBackdrop 仅 Mica / DesktopAcrylic），液态玻璃为增强亚克力（ACCENT_ENABLE_ACRYLICBLURBEHIND + 按深浅色低透明 tint）的视觉近似实现，设置页与双语字符串均有声明。Metro 壳保持 Win10 式不透明，材质设置不参与（Metro 下该下拉禁用）。

### 交互体验

- **侧栏平滑滚动**：侧栏滚轮改走全局 SmoothScroll 平滑引擎（指数逼近，与正文一致），不再是确定性单步跳变（v0.17.0 因顾虑第三方 NavigationView 误判而保守处理，实测共用路径无冲突）。
- **版本管理页游戏目录直达**（人性化，PCL 同款）：版本管理页工具栏新增「游戏目录」按钮 —— 原目录太隐蔽（埋在设置页深处）；弹出文件夹选择器，校验可写后切换并立即刷新版本列表，多游戏目录列表同步入列；按钮旁展示当前生效目录。另加「打开游戏目录」按钮（资源管理器直达，HMCL 同款）。

## v0.17.0

**大版本：Metro/Fluent 双主题体验统一 + 世界探索器全面对齐 wkd.gg（含网页探索器模式）+ 启动提速 + 工具页扩容**

### Metro / Fluent 双主题（Windows 10 / 11 体验统一）

- **Metro 深浅色热切换修复**：此前深色切换拼出不存在的 `dark.xaml.blue` 路径，现分别加载 Wpf.Ui `Dark.xaml` / MahApps `Dark.Blue.xaml` / `MetroSkin.Dark.xaml`，运行中热切换正常。
- **侧栏滚动与触摸**：Metro / Fluent 侧栏滚轮统一手感（约 121.5px/格，`App.ScrollSidebarByWheel`），两侧栏接入纵向触摸拖动（`TouchSupport.EnableSidebarTouch`，正文隔离 + 轻点导航 + 横向手势保护）。
- **Metro 下载导航修复**：七个下载子页真正切换正文，不再"只选中、不导航"；三处导航选中态互斥（主导航 / 下载子导航 / 底栏）。
- **弹窗标题栏**：Metro 弹窗改自绘 Win10 标题栏（`FluentDialog.ApplyMetroChrome`，自绘最小化 / 最大化 / 关闭 + 拖动 + 双击最大化），解决 Wpf.Ui TitleBar 在 MahApps 组合下"按钮可点但图标不画"。
- **Metro 视觉统一**：卡片 / 按钮 / 输入框 / 菜单 / 滚动条实色直角化，圆角令牌双主题分离，关闭 Fluent 阴影；输入框正文与占位符居中、多行顶部对齐、新滑杆轨道模板；导航项 Win10《设置》式选中动画（3px 蓝色指示条）；Win11 侧导航 40px 紧凑行高。
- **窗控钮字形跟随深浅色**：MahApps 隐式样式把右上角最小化 / 最大化 / 关闭按钮的字形固定为 `IdealForeground`（恒白），浅色模式白字形贴白底几乎不可见；现改用 `TextFillColorPrimaryBrush` 随主题热切换（close 悬停红底白字不受影响）。
- **Metro 主窗口标题栏拖动兜底**：窗口级 Preview 直连 `DragMove`（标题栏区域按下即拖、双击最大化保留、最大化时先还原再拖），不再依赖 MahApps 模板 Thumb 事件链。
- **样式资源热切换**：`HmCardAction` / `HmCard` 等卡片样式改 `DynamicResource`，主题切换后即时生效。
- **侧栏条目颜色统一**（体验修复）：Metro 侧栏悬停层此前引用了未在 MetroSkin 中定义的 `SubtleFillColorSecondaryBrush`，回落到 Wpf.Ui 半透明画刷，透明层叠在下层不同内容上导致条目深浅不一；全部改用 MetroSkin 实色键（悬停 / 分组 / 汉堡 / 边框 / 自绘标题栏按钮）。
- **下载页复选框裁切修复**（体验修复）：模组列表首列 34px 装不下 Wpf.Ui 复选框模板，居中溢出右缘被图标底裁掉，列宽放宽到 40px。
- **WebView2 缺失兜底**（体验修复）：机器没有 WebView2 运行时时不再只报错 —— 内置本地回环静态服务（`ExplorerFallbackServer`，TcpListener 裸 HTTP，无常驻），拉起系统默认浏览器打开网页探索器；不打包 WebView2 运行时（体积 +200MB），有运行时的机器仍走内嵌渲染。
- **触摸甩动惯性**（体验修复）：侧栏触摸拖动松手后内容按速度滑行减速（UWP 手感，指数平滑估速，可被任何滚动打断）。

### 种子地图（世界探索器）

- **网页探索器模式（🌐，本地 HTML + cubiomes-wasm）**：把 cubiomes 编译为 WebAssembly（~475KB，随安装包分发，完全离线），本地 Explorer.html 经系统 WebView2（虚拟域名 `hcl.web`）渲染 —— 界面与交互对齐 wkd.gg 网页版（左侧工具栏 + 画布地图：拖动平移 / 滚轮缩放 / 点击群系高亮 / 结构开关 / Y 滑条 / 三维度 / 定位最近结构 / 🎲 随机种子 / 🔗 分享链接）。种子地图工具栏新增 🌐 按钮一键切换，当前种子/版本/维度/Y 经 URL 参数预填进页面，再点回到原生地图；WebView2 运行时缺失时给出明确提示（Win10/11 一般已内置）。wkd.gg 分享链接编解码在页面内独立实现（与桌面端 WkdShareLink.cs 逐字节对齐，官方样例实测一致）。
- **版本兼容 10 → 27 个**（1.8.9 – 1.21.4，cubiomes 全支持区间）：补齐 1.21.3 / 1.20.2 / 1.19.2 / 1.18.1 / 1.16.1 / 1.15.2 … 1.8.9；默认仍为 1.21。
- **旧版本 Y 层适配**：1.18 之前主世界没有深板岩层，Y 滑条自动收紧到 0–255（此前一律 -64~320，老版本渲染结果误导人）。
- **渲染异步化**：cubiomes 网格生成 + 结构枚举移入后台线程，UI 只做位图填充 —— 大半径（64 区块）不再卡死窗口数秒；渲染期间生成按钮禁用防重入。
- **页面超长根因修复**：ToolHostWindow 此前给所有工具内容套 24px 边距 + MaxWidth=780 + 外层 ScrollViewer —— 1100px 的地图窗口里地图被压到 780px、窗口还出现纵向滚动条（"页面超长 / 体验蛋疼"的直接根因）。新增 `fullBleed` 参数，种子地图 / 世界地图满窗铺放、自管布局。

### 程序图标（任务栏）

- **根因**：主窗口 `Icon` 指向 `icon.jpg`（实为 PNG 数据、扩展名错误，个别系统 MIME 判定失败 → 图标消失），且所有工具独立窗口 / 地图查看窗根本没设 Icon（任务栏显示默认泛型图标）。
- 主窗口（Fluent / Metro）、工具窗口（ToolHostWindow）、地图查看窗统一改用 `icon.ico`（新增 32px 帧选取 helper `LoadAppIcon()`，加载失败返回 null 不致崩溃）。

### 启动速度

- **%APPDATA% 空壳清理转后台线程**：此前启动时同步递归扫描 `%APPDATA%\.minecraft`（Java 运行时残留动辄数万文件），主线程被卡数秒 —— 现在窗口创建不再等它。
- **关闭单文件压缩**（`EnableCompressionInSingleFile=false`）：压缩包每次启动要解压 ~70MB，这是"启动慢"的另一大头。体积回到 ~164MB，首屏明显更快。

### 工具页

- **顶部搜索框**：按卡片标题 / 说明即时过滤全部工具（数量 13 → 15 后的检索体验）。
- **新增「UUID / 头像查询」**：玩家名 → Mojang 官方 API 正版 UUID（连字符格式化）+ mc-heads 头像预览，一键复制（白名单 / 封禁场景）。
- **新增「MOTD 颜色代码」**：§ 代码实时黑底预览（颜色 / 粗斜体 / 下划线 / 删除线 / 重置），点色板插入代码，输出可直接粘贴进 server.properties。

### 种子地图 × wkd.gg 世界探索器链接互通

- **粘贴即导入**：种子框直接识别 wkd.gg 世界探索器分享链接（`?s=1.<base64url>`，官方 v1 格式：LEB128 + zigzag，逆向自 app.js `bvReadLinkParams`），自动导入 seed / 版本 / 维度 / Y 层并渲染；链接版本超出本地 cubiomes 支持（如 26.x）时只导入种子并提示。
- **一键分享**：侧栏新增「分享到 wkd.gg」—— 按官方编码生成分享链接复制到剪贴板，浏览器打开即得 3D 视图（[WkdShareLink.cs](../src/HardmacroCraft/Services/WkdShareLink.cs)）。

## v0.16.21

**Metro 主题可用性修复 + 世界探索器完全对齐 wkd.gg + 工具窗独立化**

### Metro（Win10 怀旧）主题

- **自绘标题栏**：ShowTitleBar=False 关掉 MahApps 原生标题栏与窗控钮，改为自绘 32px 标题栏 —— DragMove 拖动、双击最大化、右上角 46×32 方形 Win10 窗控钮（close 悬停红 #E81123）。修复标题栏拖不动、右上角按钮样式异常两个顽疾。
- **换骨层补全**（"大多数控件不可用"根因）：Win10Controls.xaml 此前缺模板的控件会落到 Win11 残留。补齐：
  - `ui:ProgressRing`：色键改走 Metro 变体（原 Win11 色键在 Metro 下解析不到 → 圈环不可见）
  - `ui:NumberBox`：完整 Win10 模板（1px 描边方角 + clear/上下步进按钮，保留 PART_ 契约）
  - `ui:PasswordBox`：完整 Win10 模板（clear + 眼睛显示/隐藏，TemplateButtonCommand 契约）
  - 标准 PasswordBox / ToggleButton 兜底隐式样式
- 组件规格按 Win10 设计语言（DubiIsland 同款取向）：方角、扁平无框、1px 描边、经典蓝强调、close 红。
- 新增第 49 节静态测试：扫描 Views 全部 xaml 的 ui: 类型，断言换骨层逐类型覆盖。

### 世界探索器（种子地图）

- **结构定位整体错位修复**：此前 Village=4 实为 Igloo、海底神庙=9 实为林地府邸、试炼密室=23 实为古迹废墟 —— 标记点位全部错。按 cubiomes Structures.h 权威枚举重铸：主世界 16 种 / 下界 3 种 / 末地 1 种。
- **生物群系 id 映射修正**：旧调色板 id≥14 整体错位（沙滩↔雪原等）。按 biomes.h 枚举重铸全表 0-186。
- 完全对齐 wkd.gg World Explorer：三维度切换（主世界/下界/末地）、任意 Y 层滑条（-64~320/0~127）、结构开关面板（勾选即叠加，cubiomes isViableStructurePos 可行性过滤 = 与游戏真实生成一致）、出生点标记（getSpawn）、定位最近结构（环形扩张搜索 ≤768 格）、导出 PNG 带 seed/版本/维度/Y 水印。
- native 胶水层新增 `hm_structure_v`（可行性过滤）与 `hm_spawn`；版本列表扩至 10 个（1.16.5–1.21.4）。

### 工具窗口

- **不再强制子窗口**：ToolHostWindow / 世界地图查看器改独立窗口（CenterScreen + 任务栏图标），可与启动器分开使用；登录等真模态场景保留 forceChild。
- **Esc 关闭**：所有走 FluentDialog.SetContent 的窗口全局生效（复核全部 FluentWindow 均有 Esc 处理）。
- **速通工具箱**：紧凑化（480×620 小窗）+ 顶部「置顶」开关（窗口 Topmost，速通多窗口挂机）。
- 种子地图窗口加大（1100×760），侧栏结构面板 + Y 滑条 + 定位 + 导出。

### 回归

- 新增第 49 节（6 项静态断言）+ 第 44 节扩充（出生点/下界引擎/调色板/结构目录）。

## v0.16.20

**微软正版登录开箱即用（免费 OAuth 方案）+ OAuth 方案调研**

### 微软登录（OAuth）

- 调研三大开源启动器的 MSA client_id 策略：
  - **HMCL**：构建期注入（系统属性 `hmcl.microsoft.auth.id` / JAR manifest），源码不含
  - **FCL**：构建期注入（环境变量 `OAUTH_API_KEY` → `resValue`），源码不含
  - **PCL SE**：源码公开 fallback 公共客户端 `d4915fd6-8245-4bd4-a150-396834b705b5`
- 采纳 PCL SE 方案：默认 `AzureClientId` 采用其公开 fallback（设备码流程已实测有效），**微软登录无需注册 Azure 应用即可使用**
- 设置页仍可覆盖为自己注册的 Azure 应用 ID（注册免费，参照 AzureGuideWindow 分步引导）
- 新增第 48 节回归（默认 ID 格式 / 硬编码存在 / 设备码端点实测接受），回归 894 全绿

### CurseForge API Key

- 无代码改动：设置页 CurseForge API Key 字段照常使用。Key 免费，console.curseforge.com 申请（详见 Release 说明），请勿使用他人授权范围之外的 Key。

## v0.16.19

**修复：工具窗口打开即崩溃（"already logical child of another element"）**

v0.16.16 统一标题栏改造时，ToolHostWindow / MapViewer / Migration / ScreenshotViewer 四处先执行 `win.Content = X` 又把 X 传给 `FluentDialog.SetContent` 重新挂入 Grid，导致 WPF 抛 `InvalidOperationException`——每次打开种子地图、世界地图、截图查看、迁移工具等窗口必崩。已移除四处预挂载（SetContent 自行承载），并新增第 47 节静态扫描（遍历全部 SetContent 调用点，检测 15 行内的重复挂载模式），回归 891 全绿。

## v0.16.18

**离线账号纤细模型（slim）皮肤完整支持 —— 借鉴 PCL SE（PCL-Symbio-Edition）的本地 Yggdrasil 方案**

### 背景

PCL SE（PCL 启动器社区魔改版）的一大亮点是离线/离线验证账号也能用任意模型（Alex 纤细 3px 臂）皮肤。HCL 原方案是 jar 补丁注入默认皮肤，受 steve（classic）骨架限制，slim 皮肤会显示为粗臂错位。本轮落地 PCL SE 同款正解：**本地 Yggdrasil 服务 + authlib-injector**。

### 新增

- **本地 Yggdrasil 皮肤服务**（`LocalYggdrasilService`）：启动时在 `127.0.0.1` 随机端口起 HttpListener，实现 authlib-injector 协议所需的 `/yggdrasil`（meta，skinDomains 放行 127.0.0.1/localhost）、`/yggdrasil/api/profiles/{uuid}`（profile + base64 textures payload，含 `metadata.model`）与 `/textures/{token}`（贴图字节）端点。
- **slim 模型选择**：账号管理器皮肤菜单新增「皮肤模型」子菜单（经典 classic / 纤细 slim），按账号持久化（`OfflineSkinModel`）。
- **启动链路**：离线账号启动时优先注入本地 Yggdrasil 服务（`-javaagent:{authlib-injector.jar}={apiRoot}`），服务不可用或无 UUID 时自动回退原 jar 补丁方案。

### 对照说明

PCL SE 其余特性（离线换肤 jar 补丁、Mod 禁用、启动日志诊断、Modrinth、第三方皮肤站、基岩版工具等）HCL 此前版本均已覆盖，本轮补齐 slim 模型为最后一个缺口。

## v0.16.17

**工具页可用性大巡检：种子地图对齐 wkd.gg 体验 + level.dat 快速编辑 + 入口与 hover 全面优化**

### 种子地图 · 世界探索器（对齐 wkd.gg：输入种子即可看，无需存档）

- **生物群系模式设为默认**：此前默认史莱姆、入口卡片也叫"史莱姆挂机点查询"，生物群系
  地图被埋没 —— 现在打开即"输种子 → 看地图"（v0.16.14 功能本就无需存档，入口与默认
  模式误导了用户）。
- **Y 层切换**（cubiomes 3D biomes）：地表 (64) / 洞穴 (-40) / 深处 (0) —— 洞穴层可看
  溶洞/繁茂洞穴群系分布（wkd.gg 同款能力）。
- **🎲 随机种子**：一键随机 64 位种子并立即渲染。
- **入口卡片改名**："种子地图 · 世界探索器"，说明对齐新能力（5 版本 / Y 层 / 结构标记）。
- 画布高度 460 → 520。

### 世界存档：level.dat 快速编辑（用户点名"存档编辑"）

- 新增编辑区（选中存档即出）：**难度**（和平/简单/普通/困难）、**游戏模式**（生存/创造/
  冒险/旁观）、**游戏规则**：keepInventory（死亡不掉落）/ doDaylightCycle（锁定白天）/
  doWeatherCycle（锁定天气）/ mobGriefing（生物破坏方块）。
- **工程细节**：复用自研 NBT 全量解析/写回（零依赖 roundtrip 无损）；写回**保持原 tag
  类型**（老存档 Difficulty 是 Byte、1.13+ 是 Int，兼容两者）；写前自动备份
  level.dat.bak-HCL；gzip 压缩 + 原子替换（.tmp → Move overwrite）。
- 入口说明同步更新。

### 工具页 UI / 交互巡检

- **13 张入口卡片全部换 HmCardAction**（此前是不带悬停反馈的 HmCard）—— 鼠标悬停背景
  微亮 + 可点击语义（微软式），主题（Metro/Fluent）各自适配。
- 入口齐全性核对：13 工具覆盖种子地图 / 世界地图 / 速通 / 服务器 / 截图 / 备份 / 迁移 /
  Horizon / 基岩 / 医生 / 世界存档 / 日志 / 回收站，Mod 类入口归 Mod 页 —— 无缺漏。

### 质量

- 回归 **884 全绿**（+6：难度写回保持 Byte 类型 / GameType Int / 规则翻转与新建 /
  缺省 fallback / NBT 全量 roundtrip 无损（SpawnX 保留）/ roundtrip 后编辑字段正确）。
- 主工程 0 错误；中英文资源同步。

## v0.16.16

**修复：大量子窗口没有关闭按钮 + UI/交互巡检**

### 关闭按钮全覆盖（用户反馈"很多页面没有关闭按钮"）

- **根因**：ExtendsContentIntoTitleBar=true 的 FluentWindow 若内容里没有 `ui:TitleBar`
  控件，WPF 不绘制任何系统标题栏按钮 —— 窗口只能 Alt+F4 关闭。项目里 fix5 的
  `FluentDialog.SetContent`（标题栏 + Esc 关闭）此前只覆盖了 10 余个窗口，仍有一批
  窗口漏挂。
- **补挂 5 处**（全部走统一 FluentDialog，标题栏含最小化/最大化/关闭 + Esc 关闭）：
  1. **ToolHostWindow** —— 所有工具页独立窗口宿主（种子地图 / 世界存档 / 日志 / 回收站
     / 截图 / 速通 / 服务器状态 / 医生诊断等全部工具，用户最常点、缺口最大）
  2. **MapViewerWindow** —— 世界地图查看器
  3. **ScreenshotViewerWindow** —— 截图查看器
  4. **MigrationWindow** —— 迁移向导
  5. **UpdateModAskDialog** —— Mod 更新询问（顶部 46px 假标题留白改 16px，真标题栏到位）
- **静态盘点兜底**：脚本对全项目每个 `Show()/ShowDialog()` 调用点回溯 60 行检查
  SetContent/TitleBar —— 确认 0 缺口、无重复注入；3 个 XAML 窗口
  （MicrosoftLogin / AuthlibLogin / LoaderPicker）确认自带 ui:TitleBar + Esc。

### 质量

- 回归 878 全绿（版本断言升至 0.16.16）；主工程 0 错误。

## v0.16.15

**修复：工具页无法打开（XamlParseException 崩溃）**

- **根因**：工具页迁移向导卡片使用 `SymbolIcon Symbol="ArrowTransfer24"`，但 WPF-UI 4.3.0 的
  `SymbolRegular` 枚举中没有该值 —— ToolsPage `InitializeComponent` 即抛
  `XamlParseException`（"ArrowTransfer24 is not a valid value for SymbolRegular"），
  点击《工具》导航必崩。v0.16.7 引入的遗留问题（WPF-UI 包升级后枚举值缺失）。
- **修复**：改用语义相同的 `ArrowSwap24`（双向交换，贴合迁移向导）。
- **加固**：以 .NET 反射对全项目 XAML 的全部 `Symbol="..."` 值与 `SymbolRegular`
  枚举（9235 个值）精确对照校验，确认无第二颗同型地雷。
- 回归测试保持 878 全绿（版本断言升至 0.16.15）。

## v0.16.14

**世界探索器：生物群系种子地图（参考 wkd.gg/minecraft/world-explorer，本地化离线实现）**

### 新功能：世界探索器（种子地图工具升级）

- **生物群系地图模式**：种子地图工具新增模式切换（史莱姆区块 / 生物群系地图）——输入种子
  + 选择 MC 版本（1.21 / 1.20.6 / 1.19.4 / 1.19.2 / 1.18.2），不启动游戏即可预览该种子
  生成的世界生物群系分布（Amidst 风格配色 + 中文名），建世界前先"验种"。
- **cubiomes 引擎本地化**：引入 MIT 开源的 cubiomes C 引擎（Minecraft 生物群系/结构生成
  算法事实标准），mingw-w64 交叉编译 win-x64 `Cubiomes.dll` + Linux 测试用 `libCubiomes.so`
  （native/bin/），`hm_glue.c` 胶水层把 Generator/Range 结构体封装成基元类型 P/Invoke
  接口（Services/CubiomesEngine.cs），全程离线计算、无网络依赖、不访问 wkd.gg。
- **热门结构定位**：渲染网格上叠加村庄 / 沙漠神殿 / 掠夺者前哨 / 海底神庙 / 远古城市 /
  试炼密室标记（外白内彩方点），快速找落点。
- **光标生物群系查询**：悬停实时显示 区块/方块坐标 + 生物群系中文名与 id。
- **版本映射走官方**：版本字符串 → cubiomes 内部枚举由官方 `str2mc` 完成，不硬编码。

### 质量

- cubiomes 官方测试套件（tests.c）静默全绿；新增回归断言 6 项：引擎加载 / 版本枚举对照
  （1.21=28）/ scale4 网格值域 / seed0 biome 对照（river）/ 村庄定位非空 / 调色板覆盖与
  未知 id 回落。测试在 Linux 以同源 libCubiomes.so 跑通同一份 C# 包装。
- 原 870 断言全部保留。

## v0.16.13

**皮肤头像全面对齐 PCL（离线不再显示首字母）+ 原生触摸支持（UWP 式体验）**

### 头像：皮肤头像管线统一重写（像 PCL 那样自动显示）

- **离线账号不再显示"用户名首字"**：此前离线账号在皮肤 URL 的 switch 里落 `_ => null`，
  UI 永远回落首字母圆形。现在按用户名走 mc-heads.net/avatar/{name}：撞名正版玩家显示
  其皮肤头部，查不到给 Steve 默认头像 —— 与 PCL 的"离线也有头像"体验一致。
- **统一管线 AvatarPipeline**：首页账号卡与账号管理面板此前各自实现拉取逻辑，现合并
  为五级回退链（每一级失败自动下落，最终**永不为字母头像**）：
  ① 离线本机自定义皮肤（config/skins/，无网络）→ ② 类型皮肤链（Mojang sessionserver /
  authlib 验证站）裁 8×8 脸 → ③ 离线按名 mc-heads（已裁剪头部，含盔甲层）→
  ④ 程序化默认脸（Steve / Alex 8×8 像素脸，与游戏内 UUID 奇偶选脸规则一致）。
- **程序化默认脸**：此前默认脸走 pack URI 加载 Assets 伪 jpg（真机偶发异常导致整链
  catch 回落首字母）；改为纯色数组程序化生成，零资源依赖、可无头测试、永不抛异常。
- **7 天磁盘缓存**：离线按名头像缓存于便携 config/cache/avatars/（PNG 魔数校验，
  任何缓存 IO 异常退化为直拉，不影响主链）。
- 像素风 NearestNeighbor 缩放保持（PCL 同款锐利小像素）。

### 触摸：原生触摸支持（跟手丝滑，类 UWP 体验）

- **触摸按下视觉反馈**：WPF 触摸不触发 IsMouseOver / IsPressed 视觉态，此前触摸点击
  按钮"毫无反应像没按上"。现在全局 ButtonBase 触摸按下整钮 60% 不透明度反馈
  （EventManager 类处理器，页面零侵入）。
- **左缘右滑后退手势**（UWP 灵魂手势）：触摸起点在窗口左缘 ≤36px、水平右滑 >110px
  且基本水平（水平 ≥2× 垂直，防误伤纵向平移）→ 后退上一页；双壳统一通过
  IBackNavigation 实现（Metro 壳同步还原侧栏选中态）。
- **导航历史栈**：Metro / Fluent 双壳各自记录页面历史，后退手势 / 后续标题栏后退键
  共用 TryNavigateBack()；首页即根不可再退。
- **TextBox 触摸调起系统触摸键盘**：Win10 桌面模式不自动弹起，TabTip.exe 兜底
  （5s 节流；Win11 自动弹不受影响；任何失败静默）。
- **惯性平移调优**：沿用 v0.15.2 的 PanningMode=VerticalOnly + 0.006 减速（实测接近
  系统手感）；双壳根元素显式 Stylus.IsFlicksEnabled=False 防系统 Flicks 手势冲突。

### 质量

- 回归测试 851 → **870 全绿**（+19：mc-heads URL 构造 / 磁盘缓存命中与降级 /
  程序化默认脸数组契约 / 触摸增强注册与手势常量 / 后退栈文本契约 / 管线接入断言）。
- Metro 壳契约断言保持（MetroWindow / PaneScroll / NavList Disabled / Frame PageHost /
  页面级换骨合并 / 选中态均未破坏）。

## v0.16.12

**Metro 交互架构修复（针对"只能看不能用"）+ 侧栏滚轮根治 + 异常风暴自愈升级**

### Metro：交互死局根治（"只能看不能用"）

- **异常风暴自愈扩展**：Metro 模式下任何同签名异常风暴（60s 内 ≥6 次）都自动回退
  Fluent 并提示重启。此前只有 "Page can have only Window or Frame" 一条消息触发回退，
  其余风暴被静默兜底 —— 界面可见但交互全被吞，呈现"只能看不能用"的死局；现在任何
  Metro 风暴都有自愈出路（crash.log 仍完整记录）。
- **导航失败可见兜底页**：Metro 壳切页异常此前只落日志、内容区无提示留白（用户侧
  表现"点了没反应"）；现在给出页面名 + 错误摘要 + 处理引导的兜底页。
- **汉堡按钮 Button → ToggleButton**：侧栏全部标签的
  `Visibility={Binding IsChecked, ElementName=Hamburger}` 此前从未生效（Button 没有
  IsChecked，绑定静默失败）——窄轨不隐藏标签、悬停提示错位。改用 ToggleButton +
  内联 Win10 无框模板，IsChecked 真驱动标签可见性与折叠状态（224 ↔ 48）。

### 侧栏滚轮：直连根治

- **PaneBorder 直连滚轮**：鼠标在侧栏任意位置时直接手动滚动 PaneScroll（`PreviewMouseWheel`
  + `ScrollToVerticalOffset`），不再依赖"内层 ListBox 空滚轮器让位 → 外层兜底"的多级
  事件链；App 全局兜底处理器遇到已处理事件自动让位，不重复滚动。
- **全局滚轮 any-delta**：移除 ±120 整格过滤 —— 高分辨率滚轮 / 精密触控板每格 delta
  常为非 120 倍数，旧过滤让这类设备整页滚动全部失效（"侧栏滚轮还是有问题"的第二根因）。

### 质量

- 回归测试 846 → **851 全绿**（+5：侧栏滚轮直连 / any-delta / ToggleButton 汉堡 /
  ShowNavError 兜底页 / Metro 风暴自愈回退）。
- Metro 壳契约断言保持（MetroWindow / PaneScroll / NavList Disabled / Frame PageHost /
  页面级换骨合并 / 选中态均未破坏）。

## v0.16.11

**页面切换过渡动画 + Metro 强调色跟随系统 + 桌面快捷方式 + 版本设置全面完善（生效预览 / Java 快选 / 隐藏版本）**

### Metro / 过渡动画（DubiIsland 设计手法）

- 页面切换过渡动画：侧栏切页时内容淡入 + 轻微上移进入（CubicEase EaseOut，180/220ms），Fluent 与 Metro 双壳同款；设置页可关
- Metro 强调色跟随系统（可开关）：Metro（Win10 怀旧）风格不再钉死经典蓝 #0078D7，改用 Windows「个性化颜色」（DWM 玻璃色），系统换色即时跟随；玻璃色为空 / 全黑自动回落经典蓝（防整窗变黑）；强调色梯度按 Win10 官方规则推导（Wpf.Ui 三档 + MahApps 五键，与 Metro.xaml 钉死值梯度一致）

### 桌面快捷方式（新，HMCL 同款）

- 版本设置 → 「创建桌面快捷方式」：桌面生成 .lnk，双击 = 启动器带 --launch <版本> 自启并自动拉起该版本游戏
- 非法版本名（引号 / 路径字符 / 空版本名）拒绝生成；版本名含空格自动加引号
- --launch 参数在 Fluent / Metro 双壳统一消费：启动器就绪后自动启动；版本已删除时弹提示不启动

### 版本设置完善（PCL 式）

- 生效预览卡：实时显示该版本启动时将真正使用的隔离 / Java / 内存 / 窗口 / JVM 参数 / 进服地址（版本覆盖 > 全局设置），随编辑即时刷新
- Java 快速选择：已下载的托管运行时一键填入，免手动浏览路径
- 隐藏版本（PCL 同款）：一键隐藏 / 取消隐藏（立即落盘），隐藏后不出现在版本列表 / 首页下拉 / 最近启动，文件保留
- 布局与窗口优化：默认 640×660（原 620×680），MinWidth 560，分组间距收紧

### 其他

- 新增词条双语各 29 个
- 测试 817 → 8xx 全绿（第 42 节：强调色回落与梯度 / 快捷方式参数构造与拒绝规则 / 生效预览合成规则 / 隐藏版本落盘与过滤 + 五处源码断言）

---

## v0.16.10

**回收站管理（独立窗口）+ 启动前存档自动备份（可选安全网）——删档后悔药与防手滑双保险**

### 回收站管理（新，《工具》页第 13 格）

- 统一管理删除进 .hcl-trash 的内容（目前是世界存档）：恢复 / 永久删除 / 一键清空 / 定位
- 恢复规则：含 level.dat 判定为世界 → 移回共享 saves；其余 → 移回游戏根；重名自动 -restored-N 不覆盖
- 永久删除与清空均有二次确认弹窗（不可找回操作防误触）

### 启动前存档自动备份（新，设置页 · 启动前存档自动备份卡）

- 开关默认关；开启后每次启动前把共享 saves 与各隔离版本的存档各打一份 zip 到游戏目录 .hcl-backups/saves
- 滚动保留 1/3/5/10/20 份（默认 5，超出按修改时间删最旧）
- 后台线程执行，失败只记日志不阻断启动；没有存档不产空备份

### 其他

- 新增词条双语各 12 个；《工具》页 12 → 13 宫格
- 测试 799 → 817 全绿（净 +18：回收站列表/恢复/重名/清空 + 备份命名/内容/空目录跳过/滚动清理 + 启动钩子源断言）

---

## v0.16.9

**启动器自更新（About 页一键检测 / 下载 / 自动重启换新）+ 多游戏目录管理（HMCL 式一键切换）**

### 启动器自更新（新，《关于》页检查更新卡）

- 从 GitHub Releases latest 检测新版本：语义化版本比较（v 前缀 / 段数不齐补零 / 预发布与构建后缀清洗），仅升不降
- 资产选择：便携全量包优先、单文件包兜底、同前缀 zip 再兜底（全量扫描取最优——列表顺序不定，不能命中即走，首个实现被此坑咬、测试抓包后改为 rank 全扫描）
- 下载（DownloadEngine 复用：断点续传 + 大小校验 + 进度条）→ staging 解压（zip-slip 防护）→ 写 upgrade.bat（等旧进程退出 → xcopy 整目录覆盖 → 重启 → 自删）→ 关闭自身自动换新

### 多游戏目录管理（新，设置页 · 游戏目录卡）

- 保存多个 .minecraft 根目录（上限 8），下拉一键切换 = 写入目录框自动保存；版本 / 存档 / mod 页面按 Loaded 用新根刷新
- 归一化（相对路径按启动器目录补全 / 收尾分隔符）+ 去重（大小写不敏感）+ 上限保护，全部纯逻辑可测

### 其他

- 新增词条双语各 8 个；新文件显式 using（v0.16.8 编译事故教训入册）
- 测试 782 → 799 全绿（净 +17：版本比较 / release 解析四态 / 解压 zip-slip / 升级脚本四要素 / 目录归一化增删改与上限 / 源码断言）

---

## v0.16.8

**世界存档管理 + 日志查看器（mclo.gs 一键分享）+ JVM 性能档位——PCL / Prism / Modrinth App 标配工具补齐**

### 世界存档管理（新，《工具》页第 11 格）

- 扫描共享 saves 与隔离 versions/*/saves 的世界，解析 level.dat（gzip NBT，复用零依赖解析器）显示世界名 / 种子 / 模式 / 难度 / 最后游玩时间 / 游戏版本
- 备份为 zip（存下载目录）、从 zip 恢复（重名自动 -restored-N 不覆盖；zip-slip 防护 + 顶层目录名净化，"."/".." 逃逸路径也被拦）；扁平包（无顶层目录）按 zip 文件名建目录
- 删除进回收站目录 .hcl-trash（不直接物理删除，可手工找回）

### 日志查看器（新，《工具》页第 12 格）

- 汇总运行日志（latest.log / .log.gz 滚动日志）与崩溃报告，游戏根 + 隔离版本都扫，按修改时间倒序（上限 200 条防老玩家卡顿）
- .gz 自动解压；超大日志只显示尾部（报错在尾部），省略提示不卡死 UI
- 一键复制 / 上传 mclo.gs 生成公开分享链接（求助帖标配，自动复制并打开）/ 资源管理器定位

### JVM 性能档位（设置页 · 游戏内存卡）

- 一键预设：低内存（2GB · SerialGC）/ 均衡（4GB · 默认优化）/ 高性能（6GB · G1 低停顿调优，Aikar 简化版）
- 选择后自动关内存自动检测并填充滑杆与 JVM 参数框，仍可手动微调；与既有「自定义 GC 跳过 UseG1GC」逻辑天然兼容（实跑断言覆盖）

### 其他

- 《工具》页 10 → 12 宫格；新增词条双语各 30 个，check_lang_keys 全仓通过（root 路径过期顺手修正）
- 测试 757 → 782 全绿（净 +25：level.dat 新老种子字段解析 / 备份恢复 roundtrip / zip-slip / 回收站 / 日志列表与 .gz 读取 / mclo.gs 拦截式上传 / 档位与 GC 冲突消解 / 源码断言）

---

## v0.16.7

**Metro 完美复刻 Win10（配色蓝 + 窗控无框）+ 《工具》页全面窗口化 + 速通工具箱 + 服务器状态查询**

### Metro（Win10 怀旧）样式完善

- 配色钉死经典 Win10 蓝 #0078D7：补齐此前漏铸的 Wpf.Ui accent 填充/描边/文字键（AccentFillColorDefault / AccentControlElevationBorder / AccentTextFillColor 等，浅/深双变体），系统主题色不再渗进 Metro
- 右上角窗控钮"边框露出来"根治：真因 = MahApps 窗控钮在样式触发器不匹配的无样式默认态落到 Wpf.Ui 主字典的 Win11 隐式 Button（1px 描边）。standard Button 隐式样式以 Win10 扁平无框规格回归换骨层（透明底 + 悬停淡灰 + 按下蓝底白字，v0.15.15 注销理由已失效），并随深浅色变体显式同步 WindowButtonCommands Theme（Light/Dark 触发样式 = close 悬停红 #E81123 的 Win10 规格）
- 导航选中项从灰色改为经典蓝底（浅 #CCE4F7 / 深 #3A4E63）+ 保留 3px 圆头强调条
- 浅色窗格 #F2F2F2 经查证与 Win10 设置 NavigationView 一致，维持不变

### 《工具》页全面窗口化

- 主窗口只留 10 宫格入口（图标 + 标题 + 一句说明，整卡可点）；种子地图 / 世界地图 / 速通工具箱 / 服务器状态查询 / 截图管理 / 实例备份 / 导入其他启动器 / Horizon（Rust 版 MC）/ 基岩版 / 一键诊断全部迁移到独立 FluentWindow（ToolHostWindow 宿主，880×660 可多开并排，不影响主窗口）
- 工具 UI 迁入 Views/Tools/*（XAML UserControl），逻辑原样搬移；工具窗口吃应用级 Metro 换骨样式（窗口内容不受 Frame 隔离限制）

### 速通工具箱（新）

- 计时器：空格 开始/暂停、R 重置、随时记段（MM:SS.mmm / H:MM:SS.mmm）
- 传送门坐标换算：主世界 ↔ 下界 1:8 双向即时换算（含负数向零取整）
- 末影之眼三角定位：两次投掷点 + F3 yaw 角 → 射线交汇 = 要塞位置与距离（平行射线给出提示）
- 资源计数器：珍珠 / 烈焰棒 +−计数，实时提示可合成几颗末影之眼
- 纯数学独立成 SpeedrunUtil（传送门换算、三角定位、计时格式 headless 可测）

### 服务器状态查询（新）

- Server List Ping（TCP 1.7+ 协议）：输入 host[:port] → MOTD（含 chat 组件颜色还原）/ 版本 / 在线人数 / 玩家样本 / 延迟；连接与响应各 5s 超时
- VarInt 编解码、地址解析、JSON 解析为纯函数 headless 可测

### 修复

- 整合包页 9 个从未定义的 S.Mp.* 词条补齐（此前对应位置显示原始键名）——check_lang_keys 从此全仓 exit 0

### 其他

- 测试 737 → 757 全绿（净 +20：速通纯数学、SLP 解析、窗口化源断言、Metro 蓝/窗控断言；v0.16.0-0.16.6 的工具页旧断言随迁移更新到 Tools/* 路径）

## v0.16.6

**Metro/Win10 风格整体重铸（下拉菜单根治）+ 设置自动保存 + 内置种子地图 + 截图管理 + Horizon 下载/启动完善**

### Metro（Win10 怀旧）风格根治 ——「下拉菜单不能用」三处根病

- ComboBox 重铸：此前可见骨是内层 ToggleButton（透明底），ComboBox 自身的白底/悬停底色永远画不出来，悬停态只换内层描边；现改为外层 Border 承载 `TemplateBinding Background/BorderBrush`，色随 ComboBox 触发器（悬停/展开/键盘焦点），全尺寸透明 ToggleButton 垫底（点击任意处展开）
- 下拉弹层不再挪用页面背景色（浅色下灰底）：独立配色键 —— 白弹层 + 1px 灰描边 + 悬停灰 #DEDEDE + 选中强调蓝实底白字（浅/深双变体各补 13 键）
- 可编辑 ComboBox（第三方验证站地址输入）：PART_EditableTextBox 契约保留，ToggleButton 垫在文本之下 —— 空白处点击展开、文本处进入编辑，与 Win10 行为一致；修复此前悬停底色永不生效
- 右键菜单（ContextMenu / MenuItem / Separator）与 ToolTip 首次纳入换骨层：白弹层方角 + 悬停浅灰；ToolTip 深灰底白字（Win10 XAML 提示样式）
- 修复 v0.16.3 基岩卡漏闭合标签导致的布局嵌套（导入/地图/备份/诊断四张卡此前全嵌在基岩卡内部）

### 设置自动保存（「保存设置」按钮移除）

- 全部设置项改动即自动落盘：遍历页面输入控件统一挂钩，600ms 防抖合并提交；离开设置页时把防抖窗口内的最后一次编辑立即提交
- 不再弹窗：常规保存在提示行显示「✓ 已自动保存 HH:mm:ss」；游戏目录不可用改为提示行警示并跳过本次落盘（原值继续生效），不打断输入

### 滚轮滚动设置项（跟随系统 / 手动）

- 新设置「设置 → 启动器维护 → 滚轮滚动」：跟随系统 = Windows 鼠标设置「滚轮滚动行数」× 30px（系统默认 3 行 ≈ 90px；设为整屏时一格滚一页）；手动 = 固定像素步长，默认 90px（替代 v0.15.2 的 66px，用户反馈偏小），30-300 可调
- 改动即时生效，随自动保存落盘

### 内置种子地图（工具页 · 史莱姆区块图层）

- 静态网格升级为交互地图：拖动平移 / 滚轮以光标为锚点缩放（1×–12×，最近邻缩放保持像素锐利）/ 光标实时显示区块与方块坐标 / 拖丢不迷路（平移边界钳制）
- 最佳挂机点连片区块黄色高亮（绿=史莱姆区块，黄=推荐塔位），统计与推荐文案保留
- 「打开大图窗口」导出 PNG 复用地图查看器（1×–16× 缩放 + 定位文件夹）；「重置视图」一键复位
- 口径如实标注：不含地形群系渲染（需 cubiomes 级移植，v0.15.10 已评估放弃）

### 截图管理（KAMUCL 同类实用功能）

- 工具页新卡：扫描游戏根目录与隔离 versions/*/screenshots/ 的 PNG（按修改时间倒序）
- 缩略图墙查看窗口：按 160px 解码不整图驻留内存（上限最新 500 张）、双击系统查看器打开、删除所选（确认弹窗）、打开所在文件夹
- ScreenshotService 纯文件系统逻辑，rootOverride 注入设计，headless 可测

### Horizon（Rust 版 MC）下载与启动完善

- 下载完成后 zip 版本包自动解压到 downloads/Horizon-\<版本\>/（zip-slip 防护），解压即达可直接「启动 Horizon」
- setup.exe 安装包自动亮出「运行安装包」按钮（shell 执行触发 UAC），下载→安装→检测→启动全链路打通
- 安装检测面扩大（LocalAppData\Programs / ProgramFiles(x86)）；启动器定位下探一级子目录（自动解压的内层结构可启动）
- 资产选择补充 zip 版本包（setup.exe 优先级不变）；UA 版本号对齐 0.16.6

### 其他

- 启动器版本常量（UA / hcl.json 所有权标记）从 0.15.8 陈旧值对齐到 0.16.6
- 测试 716 → 737（+21：截图服务目录发现/排序/删除、SanitizeVersion、滚轮默认值与 roundtrip、Win10 换骨层源断言、设置页自动保存与滚轮 UI、种子地图交互、截图卡、基岩卡闭合、双语词条成对；v0.16.2 下拉命中区断言随重铸更新为语义等价版本）

## v0.16.5

**整合 KAMUCL（卡慕SaMa《我做了一个MC启动器》）实用功能：世界地图 + 实例备份/恢复，全部进《工具》页**

### 世界地图（顶视图渲染 + 查看窗口）

- 扫描共享 saves 与隔离 versions/*/saves 的存档（有 level.dat 才算），解析 region/*.mca（Anvil）
- 每列取最顶非空气方块着色（40+ 常见方块色表 + 未收录哈希稳定色）+ 高度明暗，拼装顶视图 PNG（尺寸上限自动抽样缩放）
- 查看窗口：滚轮 / 滑杆 1×–16× 缩放 + 打开 PNG 所在文件夹
- 纯 BCL 实现：NBT 复用 ServerList 解析器；PNG 手写编码器（ZLibStream + CRC32）；headless 可测
- 区块格式支持 1.18+ sections/block_states（1.16+ 连续打包位）；1.17- 旧格式跳过并注明

### 实例备份 / 恢复（KAMUCL 实例管理中心同款）

- 备份：整个版本目录（含隔离实例数据）→ HmBackup-&lt;版本&gt;-&lt;时间戳&gt;.zip（下载目录，完成后自动定位）
- 恢复：zip → versions/&lt;顶层目录名&gt;，重名自动 -restored / -restored-N 后缀，绝不覆盖现有版本；zip-slip 防护

### 质量

- 回归测试 710 → **716 全绿**（+6，含合成 region 文件 / 4096 项打包位 / PNG 编码 / 备份恢复 roundtrip 运行期验证）
- 实跑断言抓出并修复两个渲染器 bug：① air“占位”导致整列停在顶部段、永远找不到地表（真实区块顶部全是空气）② 4bit 打包 per=0 除零（堆栈被内联吞掉，靠插桩定位）

## v0.16.4

**侧栏滚轮彻底修复 + Metro 对齐 Win10 设置 + Horizon 启动 + 迁移向导 + 一键更新版本 + 诊断报告**

### 侧栏滚轮（终于）

- 根因：NavList 自带内部 ScrollViewer（Auto）——内容不超过视口时它"吞掉"滚轮（标记 Handled）却没有可滚内容，外层又没有能滚的容器。现在内部滚动 Disabled + 外置 PaneScroll（DockPanel 填充子项）统一承担，滚轮事件自然冒泡到能滚的容器。

### Metro 对齐《Windows 10 设置界面》

- 浅色：窗口/导航 #F2F2F2、卡片白底 + #E6E6E6 描边、悬停 #DADADA、选中 #CCCCCC + 左侧强调条；深色同步调校
- 页面标题 28px Light 字重、卡片与列表项全部方角（仅 Metro 模式覆盖，Fluent 不受影响）

### Horizon 启动 + 实用功能

- **启动 Horizon**：候选 exe 定位（候选名 + 唯一顶层 exe 兜底）+ 下载目录版本包扫描兜底，一键拉起
- **一键诊断报告（doctor）**：系统/根目录/磁盘/内存/Java/源/代理/已装版本/Horizon 与基岩版检测 → HmDoctor-report.txt

### 从其他启动器导入（用户友好迁移）

- 工具页向导：一键扫描内置位置（官方 .minecraft / Prism / PolyMC / MultiMC / 二级版本目录布局）→ 下拉选候选 → 隔离语义导入（saves/mods/config/资源包/光影/options.txt 并入实例目录）→ 后台复制不卡 UI

### 一键更新版本（一键配置页）

- 输入目标 MC 版本 → 安装（fabric 自动带最新 loader）→ 隔离语义迁移实例数据
- mods 逐个 SHA1 反查 Modrinth 自动匹配最新兼容文件；未收录/无兼容文件时先按 jar 内 fabric.mod.json 的 minecraft 依赖范围评估能否沿用；仍不行弹窗询问：**保留旧版本 / 不安装此 mod**，可勾选**对余下未匹配项全部执行此操作**（仅当前/全部）
- 依赖范围评估器（* / = / >= / > / <= / < / 空格 AND / 1.21.x 前缀）配 13 项运行期断言——实跑抓出并修掉两处方向性 bug（比较参数反序、运算符未剥即参与比较）

### 质量

- 回归测试 702 → **710 全绿**（+8）

## v0.16.3

**MCBE 启动推进（LeviLauncher 对标）+ 多包检测 + 深链一键加服**

### 调研结论：LeviLauncher 授权模型澄清

- LeviLauncher（LiteLDev，GPL-3.0）README 明确要求 **"A legitimate licensed copy of Minecraft Bedrock Edition" + 微软账号登录** —— 并不存在"无授权微软账号登录"。本版本对标其正版能力做集成与增强。

### 基岩版启动增强

- **多包检测**：同时识别正式版（Microsoft.MinecraftUWP）与 Preview（Microsoft.MinecraftWindowsBeta），正式版优先；解析器拆为 `ParseAppxList`（列表 + 排序）并保持旧接口兼容。
- **minecraft:// 深链一键加服**：输入 服务器名 + `host:port`，经官方 `addExternalServer` 协议注册外部服务器并拉起游戏（游戏内「服务器」列表直接出现该条目）。
- **LeviLauncher 集成**：一键抓取 GitHub 最新 Release（优先 windows 资产）→ DownloadEngine 下载（重试/续传）→ 资源管理器定位；附官方文档入口。明确标注其正版授权要求。

### 质量

- 回归测试 701 → **702 全绿**（+1：MCBE 启动推进）。

## v0.16.2

**Metro 点击/样式二次修复 + 定时内存清理 + Horizon 修正（release=Rust MC 版本包）+ 基岩版（正版路径）**

### Metro：下拉菜单与按钮点击无响应 + 样式补齐

- **ComboBoxItem 隐式样式**（47 处下拉项此前漏铸，仍是系统默认模板——暗色变体下黑字黑底、系统高亮蓝、选中态错乱）：方角 Win10 规格 + 悬停/选中/禁用三态换骨层画刷。
- **ComboBox 主模板 ToggleButton 命中区保底**：显式 `Background="Transparent"`，杜绝主题默认 Background=null 的点击死区。
- **Expander 兜底样式**：方角 + 字形切换箭头（E70D/E70E）+ 悬停反馈。

### 性能：定时自动清理内存（可选项）

- 设置页新增**定时自动清理**周期选项：关闭 / 每 5 / 15 / 30 / 60 分钟（默认 15）。
- 既有 MemoryManager（GC 2 代压缩 + SetProcessWorkingSetSize 工作集裁剪）接入可配周期：`ApplyInterval(min)` 重建定时器，启动即按设置应用；游戏启动/下载进行中自动跳过（忙碌豁免不变）；0 = 不定时（保留重大操作后清理与手动「立即清理」）。

### Horizon 修正：release = Rust MC 版本包（非安装包）

- 措辞全面修正：卡片标题「Horizon（Rust 版 Minecraft）下载」、按钮「下载 Rust 版 MC」、提示「下载内容为 Rust 版 Minecraft 版本包（含启动器），解压即用、无需安装」；移除所有"双击安装包"表述。

### 基岩版（Bedrock）下载与启动——只走正版路径

- **Store 版检测**：`Get-AppxPackage Microsoft.MinecraftUWP` 解析版本/安装位置。
- **一键启动**：`shell:AppsFolder` 协议拉起已购商店版（微软账号随系统登录，单机/离线由商店版自身支持）。
- **官方 BDS 服务端下载**：爬取 minecraft.net 官方下载页拿 `bedrock-server-*.zip` 直链，DownloadEngine 复用（重试/续传/进度）。
- **购买/安装引导**到 minecraft.net 官方入口。
- 明确**不提供绕过正版验证的登录方式**（无授权微软账号登录 = 绕过付费授权）：已在功能内说明并引导正途。

### 质量

- 回归测试 697 → **701 全绿**（+4：下拉/按钮点击修复 / 定时清理 / Horizon 修正 / 基岩版）。

# 更新日志

所有 notable 变更记录于此。格式参照 [Keep a Changelog](https://keepachangelog.com/)，版本号遵循语义化。

## v0.16.1

**Metro 模式可用性修复 + 侧栏滚轮 + Horizon 去广告化（直连爬取下载入口）**

### Metro（Win10 怀旧风）修复——针对"只能看不能用"反馈

- **滚动条横竖不分（关键交互损坏）**：v0.16.0 单模板把竖版 Track 强加给横向滚动条 → 一切横向滚动（宽表格/宽内容）失灵。重铸为 **竖/横两套模板**：竖版 `PageUp/Down + IsDirectionReversed=True`，横版 `PageLeft/Right + IsDirectionReversed=False`，`Track.Orientation` 显式绑定。
- **ProgressBar 不确定态冻结**：自定义模板必须自带动画——补 Win10 式短蓝条循环跑动（`DoubleAnimation` + `StopStoryboard`），不再是冻住的一条蓝。
- **TextBox/ui:TextBox 只读态**：补 `IsReadOnly` 触发器（灰底 + 次级字色），不再与可编辑框无差别。
- **可编辑 ComboBox**：PART_EditableTextBox 漏改字体 → 微软雅黑（v0.16.0 字体统一收尾）。
- **ui:NumberBox / ui:PasswordBox**：补换色样式（背景/描边/光标/选区/字体随 Win10 变体），不再残留 Fluent 配色。
- Slider / ProgressBar 补禁用态视觉。

### 侧栏滚轮修复

- 根因：`NavList` 在 DockPanel 里 `Dock=Top`（按内容高布局），内部 ScrollViewer 永不激活——导航项一多（展开下载分组）整个侧栏溢出、滚轮无处生效。改为 **NavList 作 DockPanel 最后的填充子项**（`FooterNav` 提前），显式 `VerticalScrollBarVisibility=Auto`，滚轮 + 细滚动条正常工作。

### Horizon 去广告化（用户反馈）

- 移除三段推广文案（"Rust 重制版介绍 / 运行时说明 / 出处大段文字"）与"打开官网"按钮；保留一行来源标注（github.com/horizon-rust/horizon · LGPL-3.0 · playhorizon.dev）。
- 改为**直接爬取的下载入口**：进入工具页即拉取 GitHub 最新 release，状态栏直接显示 `版本 · 安装包名 · 体积`；按钮保留：应用内下载（重试/续传/进度条）/ 浏览器手动下载 / 检测本地安装。运行时提示移入下载完成后的状态文案。

### 质量

- 回归测试 694 → **697 全绿**（净+3：Horizon 两断言合并为一、新增滚动条双模板/进度条动画/侧栏布局/只读态换色四项：滚动条双模板 / 进度条动画 / 侧栏填充布局 / 只读态+换色+字体收尾 / Horizon 去广告断言更新）。

## v0.16.0

**Horizon（Rust 重制版 Minecraft）整合 + 四项市面启动器实用功能 + Metro 观感收尾**

### Horizon 整合（备注出处，工具页新卡片）

- **出处**：[horizon-rust/horizon](https://github.com/horizon-rust/horizon)（Minecraft 26.3 rewritten in Rust，LGPL-3.0-or-later）｜官网 [playhorizon.dev](https://playhorizon.dev)。**澄清**：官方 README 明确称"从零重写"，并无"无损转译器"；社区流传的"无损转译为 Rust"实指其用 **281 套差分测试**对比 Rust 版与 Java 原版输出、保证行为级无损。本启动器整合的是**获取/管理 Horizon 启动器**这一真实功能，UI 内如实标注。
- 工具页卡片：检测本地安装 / **应用内下载**启动器（复用 DownloadEngine：重试/续传/进度条）/ **浏览器手动下载**（发布页）/ 打开官网。
- 运行时提示内置：无需 rustc/cargo；需正版 Minecraft Java 26.3（官方启动器跑过一次）；Java 运行时由 Horizon 启动器自动安装。

### 实用功能（对照 PCL2/HMCL/BakaXL/Prism/Modrinth App 调研，取低成本高收益四项）

- **崩溃智能分析**（PCL2/BakaXL 同类）：本地规则引擎（12 条：Java 版本不匹配/内存不足/Mixin 注入失败/模组缺失或重复/显卡驱动/权限拦截/网络失败/版本 JSON 损坏/存档损坏等），游戏异常退出时自动诊断最新崩溃报告 + latest.log，结论直接写进运行日志；纯本地匹配不上传。
- **启动前/退出后命令**（Prism 同类）：全局设置，cmd.exe 执行，`%EXIT%` 占位传退出码；启动前命令等待完成（线程池，不卡 UI），失败不阻断启动。
- **网络代理**（HMCL 同类）：HTTP/SOCKS5，作用于启动器下载管线（Mojang/BMCLAPI/CurseForge/Modrinth），v0.15.2 连接池调优保留；改后重启生效。
- **游戏时长统计**（HMCL/PCL2 同类）：按版本累计，退出落账 `config/playtime.json`，实例详情窗口展示"累计游玩"。

### Metro（Win10 怀旧风）观感收尾

- **字体改微软雅黑**（用户指定）：换骨层全部字体 setter + Metro 壳 → `Microsoft YaHei UI, Microsoft YaHei, Segoe UI`（MDL2 图标字体不受影响）。
- 换骨层补齐 Win10 规格：**ProgressBar**（4px 扁条经典蓝）、**Slider**（4px 轨道 + 14×14 方角蓝拇指）、**ScrollBar**（12px 扁平方角拇指，悬停加深，横竖双向），双变体滚动条画刷键齐备。

### 质量

- 回归测试 687 → **694 全绿**（+7：Horizon 出处与下载/崩溃分析/时长/代理/前后命令/字体与三模板断言）。

## v0.15.15

**页面级换骨（v0.15.14 用户截图实证：换骨层没到达页面）**

- **截图破案**：v0.15.14 运行截图显示——窗控钮变灰底方框、汉堡按钮无框（换骨层
  在**窗口层生效**的铁证），但页面里管理账号 / 一键进服 / ComboBox 全部还是
  Fluent 圆角（**Frame 里 Page 内的 ui: 控件完全没吃到** app 级隐式样式）。
  根因：Frame/Page 的资源隔离把 app 级 implicit 样式挡在页外——这也解释了
  v0.15.9 以来页身为什么一直没变过。
- **修复**：Navigate 创建页面实例时把 `Themes/Win10Controls.xaml` 直接合并进
  `page.Resources.MergedDictionaries`（页面资源查找链无条件命中）；画刷仍走
  app 级 MetroSkin 变体键，深浅色热切换不受影响。
- **窗控钮回归**：换骨层移除 standard Button 隐式样式（页面不用标准 Button，
  它只漏到 MahApps 窗控钮上变灰底方框）；窗控钮回归 MahApps 默认（扁平无框、
  close 悬停红 = Win10 规格）。
- **导航选中条修复**：v0.15.14 截图实证 SelPill 从未亮过 —— Navigate 只切内容
  不建立 ListBox 选中态；首航时 `NavList.SelectedIndex = 0` 点亮选中条。
- 回归测试 685→**687 全绿**（+2：standard Button 移除断言 / 页面级合并与选中态断言）。

## v0.15.14

**Win10 换骨层（用户实测 v0.15.13 反馈"还是不像"的根治）**

- **根因**：Metro 模式此前只把 ui: 控件**换色**（MetroSkin 压住 Wpf.Ui 填充键），
  模板骨仍是 Wpf.Ui 的 Win11 Fluent 形状（圆角 / WinUI 结构）；页面里 74 个
  ui:Button、23 个 ui:TextBox、21 个 ComboBox、16 个 CheckBox 全部如此。
  标准控件则是 MahApps 默认形状（非系统 Win10 规格）——壳是 Metro 了，页身不是。
- **修复**：新增 `Themes/Win10Controls.xaml` 换骨层，Metro 模式压轴加载，按
  Win10 桌面控件规格整体重铸模板：方角、1px 描边（#ADADAD 正常 / #767676 悬停 /
  #0078D7 焦点）、实底按钮、强调蓝 / 危险红（Appearance=Primary/Danger/Transparent
  触发器）、ui:TextBox 保留占位符渲染、ComboBox 含可编辑变体
  （PART_EditableTextBox 契约，验证站地址输入不受影响）、ListBox 选中浅蓝。
  画刷全走 MetroSkin 变体键，深浅色热切换自动生效；切回 Fluent 自动卸载（出厂组合不变）。
- 壳字体统一 Segoe UI（Win10 桌面字体）。
- 回归测试 682→**685 全绿**（+3：换骨层存在与契约断言、压轴挂载与 Fluent 可卸载断言、双变体画刷键断言）。

## v0.15.13

**Metro 标题栏 Win10 化 + 导航强调条（用户实测 v0.15.12 截图反馈：灰底白色全大写标题栏不像 Win10）**

- **标题栏**：MahApps MetroWindow 出厂默认是灰底 + 白色全大写标题——本次改对齐 Win10 度量：
  `TitleCharacterCasing=Normal`（正常大小写，出厂默认 Upper 是全大写根因）、
  标题栏白底黑字跟随深浅色（`WindowTitleBrush` / `TitleForeground` 绑定主题画刷，
  非活动窗口同位处理）、`TitleBarHeight=32`。属性名全部经 MahApps.Metro 2.4.10
  程序集字符串考古实锤后才动手（吸取 v0.15.12 枚举名教训）。
- **导航强调条**：侧栏选中项在灰底之上补 Win10 NavigationView 式 3px 经典蓝圆头竖条
  （`SystemAccentColorBrush` = #0078D7），悬停/选中底色不变。
- 回归测试 680→682（+2：标题栏属性断言、强调条断言），构建全绿。

## v0.15.12（热修二连）

**修复 v0.15.11 自身引入的 XAML 解析崩溃 + MahApps 主题字典 404**

- **崩溃**：v0.15.11 我把页面宿主 Frame 的 `JournalOwnership` 写成
  `"Owns"` —— 该枚举没有这个成员（真名 `OwnsJournal`），Metro 模式一启动
  InitializeComponent 就抛 XamlParseException，界面打不开（用户机日志
  2026-11-24 12:57）。风暴断路器按设计自愈成了 Fluent，但 Metro 恢复失败。
- **字典 404**：MahApps 2.4.x 主题字典必须带颜色段（程序集资源实测只有
  `styles/themes/light.blue.baml`，没有 `light.xaml`）——本次已改用
  `Light.Blue / Dark.Blue`（经典 Win10 蓝，本来就该如此），Metro 模式的
  MahApps 样式接管真正生效；启动期 / 运行中换肤两处路径同修。
- 回归测试 678→680（+2：枚举名断言、主题字典路径断言），构建全绿。

---

## v0.15.11（热修）

**修复 Metro 模式「报错弹窗风暴」（v0.15.9 / v0.15.10 用户必须更新）**

- **事故**：Metro 模式启动即陷入「一百万个报错弹窗」——根因是 Metro 壳用
  ContentControl 承载页面，而 WPF 规定 Page 的父级只能是 Window 或 Frame，
  布局每次测量都重抛 `InvalidOperationException: Page can have only Window or
  Frame as parent`（crash.log 2026-11-24：同一异常 30 秒内 1210 次），调度器
  又对每次异常都弹窗 → 无限弹窗循环。
- **修复**：Metro 壳页面宿主改为 `Frame`（NavigationUIVisibility=Hidden，
  页面缓存实例不变），Page 获得合法父级，Metro 模式恢复正常。
- **防复发**：UI 异常风暴断路器——同一签名异常 60 秒内 ≥6 次即停止逐次
  弹窗（继续落 crash.log），并对已知可自愈场景（Page 宿主类异常）自动把
  界面风格回退为 Fluent，重启即恢复可用，不再需要手删配置。
- 678 项自动化测试全绿（+2，含事故根因回归断言）。

---

## v0.15.10

**新增「工具」页：史莱姆挂机点查询（种子工具第一步）**

- 版本页之外新增独立「工具」导航项（Fluent / Metro 双壳同步）。
- **史莱姆挂机点查询**：输入世界种子（/seed 输出的数字）即可整片预览
  史莱姆区块分布（绿格网格，半径 ≤64 区块可调），统计占比，并自动推荐
  3×3 / 2×2 全绿连片中心作挂机塔位置（附方块坐标换算与 Y&lt;40 提示）。
- 判定按原版算法复刻：per-chunk 混种（常量 4987142 / 5947611 / 4392871 /
  389711，XOR 987234911）+ Java Random 48 位状态逐位模拟（含 nextInt 的
  do/while 溢出重试）——公式与 Java Random 语义均经两份独立开源实现交叉
  核对，多种子抽样密度稳定 ≈10%（符合原版 1/10 概率）；纯本地计算，
  不读取世界存档，主世界 / 非超平坦下与游戏内实际生成一致。
- 676 项自动化测试全绿（+2）。

---

## v0.15.9

**Metro 主题彻底换装（双壳 + 皮肤）+ 联机（局域网房间发现）+ 侧栏滚轮修复 + 从其他启动器导入版本**

- **Metro 双壳**：ThemeStyle=metro 时改用 MahApps MetroWindow 壳（Win10 方形标题栏与系统按钮，
  不再是 Win11 Mica 窗框），导航窗格为 Win10 NavigationView 式手绘侧栏（汉堡按钮 224↔48 折叠、
  可折叠下载分组、底部设置 / 关于），页面与 Fluent 壳完全共用（按类型缓存实例，切回不重建）；
  Esc 回主页 / 关闭确认 / 最大化记忆与 Fluent 壳同款。Fluent 壳一切不变。
- **Metro 皮肤**：MetroSkin.Light / MetroSkin.Dark 变体字典压住 Wpf.Ui 主题字典的 WinUI 半透明
  填充键——ui: 按钮 / 文本框 / 组合框 / 复选框 / 开关保留模板与图标，填色换 Win10 经典实底
  （按钮 #E1E1E1 实底 + #ADADAD 描边，悬停蓝描边 #0078D7，按下浅蓝底；深色 #333333 系）；
  深浅色切换 / 跟随系统同步换肤；卡片实色、焦点框回归 Win10 黑白。
- **新增联机页（P2P 风格第一步）**：开放本机世界——填 Minecraft「对局域网开放」给出的端口即生成
  5 位房间码，UDP 广播信标（每 2 秒）；局域网房间自动发现列表（同网启动器自动出现，3 个信标周期
  自动过期）；加入 = 房间码 / 地址:端口 一键复制 → Minecraft「直接连接」；中转服务器配置
  （RelayEndpoint）已预留，服务端就绪后公网房间入口自动开放。
- **修复侧栏滚轮**：窗格 ListView 默认逻辑滚动（单位 = 条目）与全局滚轮处理器的像素步长
  （66px/格）单位错位，导致侧栏滚动跳动 / 失效——窗格列表统一转像素滚动。
- **新增「从其他启动器导入版本」**：扫描常见启动器目录（.minecraft、Prism / PolyMC / MultiMC 的
  instances），列出可导入版本（含分目录二层级结构）；导入 = 版本目录复制进本启动器 GameRoot，
  版本隔离开时实例数据（saves / mods / config / 资源包 / 光影 / options.txt）随版本并入
  versions/<名称>（与启动隔离语义一致）；支持扫描自定义文件夹，重名自动加 -imported 后缀。
- 674 项自动化测试全绿（+8）。

---

## v0.15.4

> **已撤下**：该版为过渡方案（只叠加样式、两套设计语言混排），发布后被用户否决并删除，由 v0.15.5 取代。

**主题风格重做：接入 MahApps.Metro（真 Metro 库）替换手绘覆盖层**

- v0.15.3 的手绘覆盖层只压了圆角与强调色，视觉仍偏 Win11 —— 本版换真库方案：
  - **MahApps.Metro 2.4.10**（WPF 生态事实标准的 Metro 库）隐式样式接管全部
    标准控件：ComboBox(67) / ListBox(17) / CheckBox(16) / ProgressBar(5) 等
    105 处换成 MahApps 的 Win8/Win10 式平面直角样式；
  - Wpf.Ui 侧 87 处派生控件（ui:Button / ui:TextBox / NumberBox / PasswordBox）
    按第三方库无法作用于派生类型的 WPF 规则，继续走资源覆盖（直角 + 经典蓝 #0078D7）；
  - **关闭 Win11 DWM 圆角窗体**（DoNotRound），切回 Fluent 恢复 Round。
- 深浅色正交联动：Metro.Dark.xaml / Metro.Light.xaml 双变体，跟随系统时经
  Wpf.Ui 主题变化事件同步重挂（SystemThemeWatcher 只切 Wpf.Ui 字典，MahApps 侧需自行跟进）。
- 云母关闭 + MahApps 主题实色底，窗体观感对齐 Win10。
- 测试 +6（MahApps 引用 / 双变体字典合并断言 / 直角与经典蓝）→ **657 全绿**。

## v0.15.3

**主题风格设置：Fluent（Win11）/ Metro（Win10 怀旧），与深浅色正交叠加**

- **新增「主题风格」设置**（与深浅色下拉同排）：
  - **Fluent（Win11）**：默认，Mica 云母 + 圆角，保持现状；
  - **Metro（Win10 怀旧）**：直角形状语言（按钮 / 输入框 / 下拉框 / 卡片 / 弹层全部归零圆角）+ 经典 Win10 系统蓝 #0078D7 强调色 + 关闭云母（不透明实色窗体底），深浅色仍由深浅色下拉控制。
- 实现：Metro 为资源字典覆盖层（`Themes/Metro.xaml`），叠加在 Wpf.Ui 主题字典之后（后位优先）；每次应用主题后重新挂载，切回 Fluent 自动移除，运行时切换即时生效无需重启。
- 跟随系统模式兼容：Metro 下系统深浅色监听器保持无云母，系统切换不会把 Mica 拉回来。
- 测试 +5（ThemeStyle 持久化往返 / Metro 字典直角与经典蓝断言）→ **651 全绿**；语言键 621=621。

## v0.15.2

**启动崩溃根治（urlmon MIME）+ 下载停滞双重看门狗 + 触控支持 + 任务失败重试 + 分目录版本管理（对齐 PCL）**

- **修复启动致命错误（crash.log 2026-11-09）**：根因是 .NET WPF 的静态 MIME 表只有 xaml/baml/jpg/xbap（**没有 png/ico**），所有 pack:// 资源图片（含窗口图标）都会走 urlmon `FindMimeFromData` 探测 MIME；个别系统 urlmon 组件异常时启动即崩（Bloxstrap #2624 同款问题）。现已把全部资源图片改名为 `.jpg`（**字节内容不变**，WPF 解码器按内容嗅探格式，静态表直接命中，彻底绕开 urlmon）。另加主窗口创建防护：XAML 解析失败不再裸崩，给出可操作提示并落盘 crash.log。
- **修复「任务未完成直接关闭启动器导致致命错误」**：关闭窗口若有任务进行中先弹确认（PCL 同款）；退出时统一取消全部运行中任务再释放服务，后台任务不再撞上已释放的 HttpClient。
- **修复「下载快结束的时候经常卡住」**：ResponseHeadersRead 之后的流读取不受 HttpClient.Timeout 约束——服务器挂流时 ReadAsync 永不返回，批量最后几个文件在此拖死整批。现单次读取 30 秒无字节即断开（Range 断点续传接着下）；安装看门狗超时按重试梯度放宽（45s→90s→135s），阶段末尾校验/解包不再被误断。
- **下载继续提速**：镜像连接池 MaxConnectionsPerServer 放宽到 128（此前默认 2，并行安装器全在跟同一个镜像域名握手）；并行安装器并行度上调（64 线程 → 16 并行）；触控板小步长滚轮改走系统原生链路（不再被平滑引擎拖慢）。
- **原生触控支持**：所有 ScrollViewer 自动开启竖向拖拽平移（PanningMode，带惯性），触屏可直接滑动页面 / 列表 / 日志。
- **滚动修复**：每格步长 100px → 66px（≈3 行，对齐浏览器 / PCL），侧栏 / 详情页等较矮容器不再一格接近半屏；滚动方向语义校准。
- **修复首页日志「选择经常成为全选」**：用户拖选期间挂起日志文本更新（环形修剪触发的整段重设是全选退化根因），松开鼠标后一次性补上。
- **详情页实时速度补齐**：字节聚合器 TotalBytes 未知（多文件阶段）时不再跳过速度计算，安装全程速度可见。
- **新增任务失败重试（PCL 同款）**：装载器安装、Java 下载失败后任务卡片出现「重试」按钮，无 UI 后台重跑（支持取消源，可重复重试）。
- **修复设置-内存清理默认文案**：清理收益此前用「完整工作集」口径、默认文案用「专用工作集」口径，同页两个口径互相打架；现统一为专用工作集（任务管理器同口径）。
- **Java 下载路径支持「浏览」**：目录选择对话框回填（其余路径输入框已有浏览能力，已排查）。
- **版本管理对齐 PCL**：支持**分目录管理版本**（versions/{目录}/{id}/{id}.json 二层嵌套全链路：发现 / 启动 / 删除）；版本列表按目录分组，展示目录路径、占用大小、更新时间；版本独立设置窗口显示版本信息行（PCL 同款），分目录版本正确解析目录。
- 语言键检查通过（618=618）。

## v0.15.1

**版本命名实证修正（<MC>-<加载器>_<版本>）+ 下载停滞看门狗（修卡住）+ 并行下载安装（速度大幅提升）+ 安装详情速度补齐 + 加载器版本备注**

- **版本默认命名实证修正**：v0.1.14 的「无游戏版本前缀」方案是误改——经 PCL 崩溃日志实证（`Launched Version: 1.20.1-Forge_47.4.0`、`1.20.1-Forge_47.2.20` 等），PCL 的装载器版本默认名是 `<MC版本>-<加载器>_<加载器版本>`：`1.20.1-Forge_47.2.0`、`1.19.2-Fabric_0.16.9`（+build 剥离）、`1.12.2-OptiFine_HD_U_I7`、`1.20.1-NeoForge_20.1.80`、`1.20.1-Quilt_0.26.0`、`1.12.2-LiteLoader`；原版仍为纯版本号。用户自定义名不受影响。
- **修复下载游戏卡住**：安装链路内置**下载停滞看门狗**——45 秒无任何字节 / 文件进展即断开当前连接按瞬时网络错误自动重试（此前镜像 / 官方源偶发挂流要等 HttpClient 整体超时，看起来像永远卡死）；看门狗断开本身可重试 2 次，仍失败才报错且错误信息明确。
- **游戏 / 装载器下载提速**：游戏文件安装从默认的逐文件串行（BasicGameInstaller）换为 CmlLib 的 ParallelGameInstaller 多连接并行校验 + 下载，并行度按下载线程数设置推导（64 线程 → 16 并行，8–32 钳制）；数百个支持库 / 数千个资源文件的全量安装速度提升数倍。
- **安装详情速度补齐**：修复「任务详情不显示下载速度」——游戏 / 装载器安装链路此前只走 Update()（不写 SpeedBps / CurrentFile / 字节），任务中心卡片与详情页的「下载速度」「正在下载」两行对安装任务永远空白；现在与 Mod / 整合包下载一致实时刷新。
- **下载安装文案对齐 PCL**：文件级进度文案改为「正在下载文件（x/y）：文件名」；阶段日志改为「阶段 1/2：下载装载器安装器并运行处理链」/「阶段 2/2：下载游戏必要文件（主文件 / 支持库 / 资源文件）」。
- **加载器版本备注（PCL 同款信息位）**：装载器版本下拉框每项带 tooltip——最新版标注「推荐（最新版本，兼容与稳定性修复最全）」，最早版本标注「最早支持的版本」；兼容说明行同时备注当前游戏版本支持的加载器版本范围（推荐 x / 最早 x）。
- 633 项自动化测试全绿（+6）；语言键检查通过（616=616）。

## v0.15.0

**下载页 PCL 式翻页 + 侧栏滚动 + 一键配置搜索挑选（mods / 光影 / 资源包 / 数据包）+ 资源包 / 数据包独立下载页 + 首次内存读数修复**

- **超大列表改 PCL 式翻页**：Mod / 整合包 / 光影 / 资源包 / 数据包搜索结果不再「加载更多」无限累积，改为 PCL 同款页码翻页条（« 首页 · ‹ 上一页 · 数字页码 · 下一页 › · 末页 »，页码过多自动折叠省略，当前页高亮）；勾选跨页保持；翻页条旁显示「第 x / y 页 · 共 N 个结果」。
- **下载游戏版本列表翻页化**：原版列表不再 Take(300) 截断（远古版 / 全部分类可完整浏览），每页 50 条 PCL 式翻页。
- **加载指示器页面居中**：整合包 / 光影 / 资源包 / 数据包 / 下载游戏页的加载指示统一为页面居中的过渡层（与 Mod 页同款「正在搜索」），不再挤在底部。
- **去除底部常驻提示行**：下载各页底部的状态 / 提示条整体移除（PCL 式）——搜索状态由居中过渡层承载、下载进度由任务中心承载，页面只在有错误反馈时短暂显示一行文本，空闲不占版面。
- **一键配置支持自行挑选（不从游戏导入）**：一键配置页新增「添加条目」——在启动器内直接搜索 Modrinth / CurseForge 并勾选（Mod / 光影 / 资源包 / 数据包四类，平台 / 类型可选，PCL 式翻页条浏览，勾选跨页保持），「新建预设」同样改为命名后直接搜索挑选；从已装版本导入（SHA1 反查）保留为可选路径。
- **一键配置支持光影、资源包**：预设条目类型扩展至光影 / 资源包 / 数据包（此前预设只能从 Mod 页保存，mods 目录导入只认 jar）——安装 / 移除按条目类型落到对应目录（shaderpacks / resourcepacks / datapacks，版本隔离自动跟随）。
- **新增资源包下载页**：Modrinth resourcepack 分类独立成页（默认显示推荐内容），下载到所选版本的 resourcepacks 目录，支持目录直达。
- **新增数据包下载页**：Modrinth datapack 分类独立成页，下载到所选版本的 datapacks 目录，安装完成后提示「数据包需放入具体存档的 datapacks 文件夹才会生效」。
- **侧栏超长时滚动**：下载分组展开等条目超出窗口高度时导航窗格可滚动查看（滚动宿主自动启用滚动条），小窗不再被裁切。
- **修复首次显示的内存占用不正确**：设置页首次进入时「内存占用」可能虚高数百 MB——QueryWorkingSetEx 缓冲区余量不足时统计静默回落到完整工作集口径（含大量共享系统库映射）；现在首轮缓冲余量 +100%、重试 3 → 5 轮，瞬时失败沿用上一次成功值，首次就失败则回落提交大小口径（量级接近），不再回落完整工作集。
- 627 项自动化测试全绿（+20）；语言键检查通过（613=613）。

## v0.1.14

**下载源三档方案 + 启动流程修复 + 游戏退出看门狗 + 版本命名再对齐 PCL + 版本管理页收纳**

- **下载源三档（对齐 PCL「下载源」）**：设置页新增「自动（镜像优先，失败回退官方）/ BMCLAPI 镜像 / 官方直连」三档，切换立即生效无需重启；**修复旧镜像开关从未接入下载器的问题**（此前勾选框的值从未应用到网络层，实际恒为镜像）；auto 模式下镜像连接失败 / 5xx 自动回退官方源重试。
- **启动流程修复**：修复「点启动按钮毫无反应、不变『启动中』样式、版本选择框不变进度条」——根因是页面被导航缓存后不再订阅进度中枢（切页回来即失聪）；现在 Loaded 时重订阅并回放状态，实例日志同样恢复；启动按钮在启动中变为「启动中 / 下载中 xx%」禁用态（对齐 PCL），版本选择行替换为进度条 + 阶段文本 + 取消。
- **游戏退出检测看门狗**：CmlLib 的 Exited 事件存在不触发的情况——游戏窗口关了，启动器永远显示「游戏运行中」；新增每 2 秒轮询 `HasExited` 的看门狗（退出收尾幂等），退出后空闲文案同步更新为「游戏已退出（退出代码 x）」。
- **语言切换即时生效（修复「切换语言没有作用」）**：此前语言只在点「保存」后才应用；现在下拉选中即切换并落盘（PCL 式）。
- **版本默认命名再对齐 PCL**：装载器默认名**不再包含游戏版本前缀**——`1.20.1-Forge_47.2.0` → `Forge 47.2.0`、`Fabric 0.16.9`、`OptiFine HD_U_I7`、`Legacy Fabric` 等（游戏版本在版本列表副标题与版本 json 中另有记录）；原版仍为纯版本号。
- **版本管理页收纳（对齐 PCL 布局）**：工具按钮从 10 个收敛到「启动 / 版本设置 / 刷新 / 删除」；重命名 / 复制 / 打开版本目录 / 存档 / Mod / 资源包 / 日志目录全部收纳进版本独立设置窗口；**修复「打开版本目录」永远打开游戏根目录的 bug**。
- **最近启动卡迁移**：自首页迁移到「版本管理」页（版本相关操作集中一处），点击 chip 直连启动。
- **版本设置支持自定义图标**：版本设置窗口顶部新增「版本」组——自定义图标（png/jpg/gif/bmp/ico，优先于加载器自动图标，存 config/version-icons/，恢复默认一键清除）+ 重命名 / 复制 / 删除操作入口。
- **装载器版本选择增强**：下载游戏 → 装载器版本下拉框带滚动条（长列表不再撑满全屏），新增实时兼容说明（需要 Java X+ / 可用范围 / 仅适用于 Minecraft Y）。
- **任务详情日志去噪**：逐字节的进度行（百分比 / 速度 / 字节数）不再写入任务日志——此前 Java 下载会刷出 100+ 行无意义进度；日志只保留阶段变更，实时速度与文件名仍在卡片与详情页信息行展示。
- **版本 Mod 管理细化**：目录行实时显示条目数（「… · 42 项」）。
- 607 项自动化测试全绿（+14）。

## v0.1.13

**下载中心重组（光影包 / 折叠分组 / 推荐内容）+ 账号系统键级重构 + 内存口径终修 + 速度全面展示**

- **新增光影包下载页**：Modrinth shader 分类独立成页（默认显示按下载量排序的推荐光影包，PCL 同款），下载到所选版本的 shaderpacks 目录（版本隔离自动跟随），支持目录直达。
- **侧栏「下载」折叠分组**：下载游戏 / Mod 资源 / 整合包 / 光影包 / 一键配置 Mods 五个入口整合进侧栏默认折叠的「下载」菜单，主导航只剩「启动 / 下载 / 版本管理 / 任务中心 / 实例管理」更清爽。
- **Mod / 整合包下载页默认显示推荐内容**：进入页面自动展示热门列表（空关键词 + 下载量排序，对齐 PCL 推荐位）。
- **账号系统键级重构**：账号唯一键 = 类型 | 验证站 | 名字 —— 同名账号跨登录方式 / 跨验证站和平共存（两个验证站登录同一角色名不再互相顶替），历史重复条目启动时自动清理归一；修复账号管理「所有账号都高亮显示当前」的问题（键级精确判定当前账号），样式改侧栏式（当前账号左侧强调色竖指示条 + 微强调背景，非当前账号透明底、悬停才有反馈）。
- **启动器内存占用口径终修**：新增「专用工作集」口径（QueryWorkingSetEx 逐页统计 Valid 且非 Shared 的物理页，与任务管理器「内存」列完全同口径），设置页实时展示「专用工作集 + 提交大小」双口径，此前 500+ MB 与任务管理器 31 MB 的巨大偏差即源于口径差异。
- **下载速度全面展示**：任务条目新增速度 / 当前文件 / 字节字段，任务中心卡片显示「12.5 MB/s · 正在下载 xxx」，任务详情页分两行分别显示速度与正在下载的文件（PCL 文案「下载速度」）；Mod / 整合包 / 光影包 / Java / 启动补全全链路任务全部接入。
- **任务详情文案对齐 PCL**：阶段名「下载游戏文件」等对齐 PCL，任务标题改「启动 Minecraft {版本}」。
- **界面刷新频率实时应用修复**：设置保存后广播事件，任务中心 / 实例管理 / 任务详情 / 实例详情立刻重新应用刷新策略（手动 FPS 档即时生效）；事件限频模式新增挂起尾沿冲刷（被节流的最后一次状态变化必达，卡片不再停在旧状态）。
- **版本默认命名进一步对齐 PCL**（对照 PCL-CE 源码 GetSelectName）：Fabric 版本号剥离 +build 后缀（0.16.9+build.1 → 0.16.9.1）、OptiFine 剥离版本号前缀（1.20.1 HD U I7 → HD_U_I7）、整合包默认实例名直接用整合包名（不再 pack-xxx 小写化）。
- **去除各标签页主标题**（侧栏已标明页面，仅保留副标题）；**底部进度条改旋转指示器**：游戏 / Mod / 整合包下载页底部进度条全部替换为容器内旋转加载指示器 + 状态文本；**一键配置 Mods 页布局防溢出**（工具行 WrapPanel 换行）；**全局按钮高度适当减小**（38/36/34 档统一压缩）。
- 593 项自动化测试全绿（+19）。

## v0.1.12

**一键配置 Mods 独立成页 + 账号多角色免密切换 + 内存占用口径修复 + 启动与取消体验修复**

- **新增「一键配置 Mods」标签页**：预设 = 一组云端 Mod 清单，一键「开始配置」安装到任意版本（按所选版本 / 加载器自动匹配最新兼容文件，已装自动跳过，可取消）或一键「开始移除」（先备份到 config/mod-backup/ 再删，可在设置关闭备份）；预设既可来自「Mod」页勾选保存，也可从已装版本一键导入——逐 jar 算 SHA1 反查 Modrinth 项目自动生成清单；支持重命名 / 删除，安装时自动记录文件名作为移除依据。
- **账号多角色直切**：第三方验证站登录保存全部可用角色，账号管理里「切换角色」凭 accessToken 直接绑定，无需重新输入密码。
- **选择账号改为点击账号卡片**（移除「切换」按钮），当前账号左侧显示 Fluent 强调色竖指示条。
- **启动器内存占用口径修复**：此前展示完整工作集（与任务管理器对不上且不刷新），现改为「专用内存（提交大小）+ 工作集」双口径实时刷新，内存清理收益同步展示真实数字。
- **启动卡住修复**：创建游戏进程阶段每 30 秒输出心跳日志（不再无提示干等）、取消令牌即时生效，等待安装闸门期间每 10 秒输出等待日志，第三方验证站校验 / 续期补齐 15/20 秒超时。
- **启动提速**：Java 版本探测按路径缓存（每次启动不再重复起子进程等待）。
- **取消任务不再「卡住」**：点取消立即显示「正在取消…」并写入任务日志，预设安装改为可取消任务。
- 界面人性化：账号管理窗口可调整大小 + 账号多时可滚动、更多弹窗支持 Esc 关闭。
- 574 项自动化测试全绿（+16）。

## v0.1.11

**启动进度体验全面对齐 PCL + 实例管理独立成页 + 设置页整理**

- **启动进度条不再乱蹦**：查明根因是下载文件阶段「字节尺」（已下载字节 / 总字节）与「文件尺」（已完成文件数 / 总数）两把刻度不同的进度尺交替写入进度条导致百分比来回横跳，新增统一进度计算器（字节尺稳定时优先、逐文件上报 / 进度回退时自动降级回文件尺），显示值按 PCL 同款公式平滑逼近真实值（上升逼近不越过、下降快速滑落）。
- **补全文件显示下载速度**：字节 / 速度 / 剩余时间文案在多线程预取与内置安装器阶段都保持显示。
- **安装失败修复**：针对「Received an unexpected EOF or 0 bytes from the transport stream」等瞬时网络错误，安装链路（原版 / Forge / NeoForge 安装器）自动重试 2 次（指数退避，确定性错误不重试）。
- **任务详情对齐 PCL**：大号进度条 + 百分比 + 速度详情 + 实时刷新（进行中的任务详情自动更新、日志增量追加），任务卡片显示百分比，启动 / 下载阶段文案对齐 PCL（「获取 Java / 补全文件 / 启动进程 / 等待游戏窗口出现」分段）。
- **详情页日志滚动修复**：修复任务日志不能滚轮滚动（显式接管 TextBox 内部滚动条路由），新增可选平滑滚动动画（设置 → 启动器维护 → 日志平滑滚动，滚动中拖动滚动条随时接管）。
- **首页滚动与日志修复**：日志卡展开导致整页滚动的问题彻底根治（外层动态滚动禁用改为带重试的多轮关闭，模板晚加载不再漏网），首页日志改为跨页面共享缓冲（切标签回来不再被清空折叠），展开状态持久化到配置（重启也恢复）。
- **首页元素瘦身**：账号卡 / 启动卡 / 最近启动容器全面缩小（头像 44px、按钮 44px 高、chips 30px），主容器在 540 高度窗口内不再出现滚动。
- **最近启动图标修复**：快捷启动 chips 不再硬编码草方块，与版本列表同一套规则（Forge / Fabric 等显示对应加载器图标）。
- **实例管理独立成页**：运行中的游戏实例自主页迁移到新的「实例管理」标签页，新增实例详情弹窗（版本图标 / 状态 / PID / 启动时间 / 已运行时长实时刷新 / 进程存活探测 / 目录直达 / 结束进程）。
- **版本 Mod 管理迁移至版本独立设置**：版本设置窗口内嵌 Mod / 资源包 / 光影 / 数据包管理（元数据列表 / 搜索 / 双击启停 / 批量删除 / 目录直达，目录随隔离状态变化）。
- **版本设置布局优化**：窗口改为可调高度 + 主容器滚动，按钮行全部换行式 WrapPanel（窄窗口不再溢出）。
- **版本默认命名对齐 PCL**：安装时自动预填默认版本名（1.20.1-Forge_47.2.0 / 1.20.1-Fabric 0.16.9 等风格，用户改过不再覆盖）。
- **新增设置 · 界面刷新频率**：自动（500ms 轮询）/ 手动（指定 FPS）/ 事件驱动（有变化立刻刷新，最省电）/ 事件驱动（限频），任务中心与实例管理页均按策略刷新。
- **新增设置 · 相对路径增强**：开启后启动器目录内的路径以相对路径保存，整个文件夹拷到其他盘符 / 电脑无需重新配置。
- **设置页全面整理**：按「外观 / 游戏目录 / 游戏内存 / 启动器维护 / Java / 启动 / 网络」七组重排。
- 551 项自动化测试全绿（+36）。

## v0.1.10

**任务中心与启动链路细节全面打磨 + 版本列表修复 + 窗口大小设置对齐 PCL**

- **启动进度更详细**：下载 / 补全文件时实时显示下载速度与预计剩余时间（按字节速度或已耗时估算，Java 下载此前只有百分比），启动文案更详细（明确告知所需 / 推荐 Java、首次启动约需下载 300–500 MB 等）。
- **任务中心修复与增强**：任务支持去重 Key（同一逻辑任务重复登记时复用同一条），点击任务卡片可查看任务详情（状态 / 进度 / 起止时间 / 耗时 / 全部进度日志，支持一键复制日志）。
- **版本列表修复**：修复安装带装载器（Forge / NeoForge / Fabric…）的版本后列表出现两个版本的问题——被装载器版本继承且无所有权标记的纯原版底座自动隐藏（用户显式下载过的原版不受影响），所有权标记也会优先打到真正的装载器版本上。
- **版本图标识别加固**：版本 json 识别增加 json 自身 id 字段与安装器参数标记（--fml.forgeVersion / forgeclient / cpw.mods.bootstraplauncher 等），Legacy Fabric（带连字符特征）不再漏判，目录改名后的自定义版本同样能正确显示加载器图标。
- **一键匹配安装预设 Mods**：模组预设一键安装按条目类型分别装入对应目录（不再因当前筛选类型不同整条跳过），已安装的同名文件自动跳过（只补缺失），全程登记任务中心任务（带进度日志）。
- **游戏窗口大小设置对齐 PCL**：新增「默认 1280×720 / 与启动器窗口大小一致 / 自定义宽高」三种模式，版本独立设置亦可按版本覆盖。
- **设置增强**：启动器内存优化支持「立即清理内存」手动触发（显示托管堆回收前后对比），版本独立设置新增「窗口大小」「Mod 与内容」分组（一键打开该版本的 Mod 管理页并自动选中目标版本，目录入口新增「打开资源包」）。
- **下载游戏提示文案更详细**：装载器安装分段提示（阶段 1 安装器处理 / 阶段 2 游戏文件下载）并显示速度与剩余时间。
- 515 项自动化测试全绿（+35）。

## v0.1.9

**Mod 管理与版本独立设置全面对齐 PCL + 首页日志滚动根治 + 推荐智能选 Java + 下载行为对齐**

- **推荐 Java 智能化**：新增 Java 兼容矩阵（<1.12→8、1.12–1.16→8–11、1.17→16–17、1.18–1.20.4→17–21、≥1.20.5→21+），缺 Java 时弹窗默认推荐「当前版本支持使用的最高 Java」（如 1.20.4 推荐 21、1.8.9 只推荐 8），自动挑选托管 Java 同样在支持范围内取最高（不再给老版本误选新 Java）；版本设置窗口新增推荐 Java 提示（含最低要求）与「浏览」按钮。
- **下载行为对齐 PCL**：安装 Forge / NeoForge / Fabric / Quilt 等装载器版本时，装载器装完立刻自动下载该版本的全部游戏文件（主 jar / 库 / 资源），装完即可直接启动（此前要等首次启动才补全）。
- **Mod 管理完全对齐 PCL**：本机 Mod 列表直接从 jar 内解析元数据（名字 / 版本 / 描述 / 加载器，支持 fabric.mod.json / quilt.mod.json / mods.toml / neoforge.mods.toml / mcmod.info 五类清单，坏文件自动回退文件名），列表支持 Ctrl/Shift 多选、双击切换启用状态、本地搜索、批量启用/禁用/删除（删除带确认）。
- **Mod 目录跟随版本独立隔离**：修复版本独立设置覆盖了隔离开关时 Mod 仍按全局目录放置的问题（版本覆盖 > 全局设置）。
- **版本独立设置对齐 PCL**：新增「目录」分组（打开版本目录 / 存档 / Mod 目录 / 日志四个快捷入口，目录位置自动跟随隔离状态）。
- **首页滚动根治**：查明根因为 Wpf-Ui NavigationView 默认把页面包在 DynamicScrollViewer 里（日志展开后 TextBox 按全部文本高度测量、整页被撑高出现外层滚动条），现已禁用外层动态滚动（各页面均自管滚动），日志展开后只在其内部滚动。
- 480 项自动化测试全绿。

## v0.1.8

**模组筛选弹出卡 + 下载页响应式 + 列表虚拟化 + 启动链路紧急修复**

- **模组筛选弹出卡（对齐 PCL）**：搜索条上平铺的 5 个下拉框（平台 / 排序 / 类型 / 加载器 / 目标版本）收进一个「筛选」按钮，点击弹出独立筛选卡片，点外部关闭；按钮上实时显示激活条件数（如「筛选（2）」），新增一键「重置」；目标版本切换即记忆，下次进页自动选中。
- **下载游戏页主容器去滚动**：版本浏览器由「整页 ScrollViewer + 列表限高 430」改为标题固定 + 列表撑满剩余空间（仅列表内滚），进度卡钉底。
- **性能优化**：模组搜索结果 / 本机列表 / 整合包结果 / 版本列表 / 原版版本列表全部启用列表虚拟化回收模式（VirtualizationMode=Recycling）；修复模组页结果列表行高不受约束可能撑爆页面的隐患（结果区改为星号行约束）。
- **启动链路紧急修复**：修复「点启动没反应」——未登录 / 未选版本 / Java 缺失 / 令牌失效 / 启动异常等前置失败此前只写进默认折叠的日志框（看起来毫无反应），现改为 PCL 式弹窗提示 + 日志自动展开；首页版本列表改为每次进入都刷新；安装完成后直接询问「是否立即启动」；版本图标对齐主流启动器自动图标——有加载器按版本 json 内容显示对应加载器图标（自定义版本名同样有效），纯净版一律原版草方块。
- 446 项自动化测试全绿。

## v0.1.7

**多实例管理 + 启动进度更完整 + 全页面响应式布局**

- **运行中的游戏实例管理**：主页实时列出每个由启动器拉起的实例（版本 / PID / 当前状态），一键结束整个进程树（含 Java 派生子进程），支持同时运行多个版本。
- **启动进度更完整**：新增「等待游戏窗口出现」阶段【4/4】，游戏进程创建后进度区持续显示阶段说明，窗口出现 / 提前退出 / 等待超时均有明确反馈，消除「已启动 → 游戏窗口出现」之间的空白期。
- **首页布局响应式**：主容器不再随窗口滚动（账号卡置顶、日志卡展开后撑满剩余空间、启动卡钉在窗口底缘），快捷入口移除。
- **各页面主容器去滚动**：模组 / 设置 / 关于等页面改为标题固定 + 内容区内滚或列表撑满剩余空间；版本管理页搜索框旁新增版本计数（搜索时显示匹配数 / 总数）。
- 432 项自动化测试全绿。

## v0.1.6

例常修复与维护版本。

## v0.1.5

**修复模组加载器版本获取（重点 NeoForge）+ 模组详情页 + 模组预设**

- 自研 NeoForge 官方目录源：补齐 **1.20.1 专属 artifact（net/neoforged/forge，此前版本列表恒为空）**、支持 2026 新版本线（26.x）与愚人节快照特例映射、修复 beta 版本排序方向、版本列表带 10 分钟缓存，NeoForge 安装改为自构安装器直链（不再依赖 CmlLib 的 NeoForge 目录，1.20.1 可正常安装）并接上详细进度。
- 模组页对齐 PCL：**单击搜索结果行直接进入模组详情页**（简介全文 / 图标 / 徽章 / 下载 / 打开网页，返回列表一键回），搜索时显示「正在搜索…」过渡层，空结果给出友好提示，平台 / 资源类型 / 加载器筛选会被记住（下次打开自动恢复）。
- **新增模组预设（一键装机单）**：勾选模组 →「保存预设」命名存档；换机器 / 换版本后点「预设安装」，按当前游戏版本与加载器自动匹配最新兼容版本批量下载并补齐依赖，预设存便携 config/mod-presets.json。
- 账号体验对齐 PCL：主页三种登录入口（微软正版 / 第三方验证站 / 离线）合并为「账号管理」一个按钮的子页面；**头像全面对齐 PCL**——有皮肤显示皮肤脸部（像素风锐利缩放），无皮肤按 UUID 奇偶显示 Steve / Alex 默认脸（与游戏内一致），账号管理面板同步生效。
- 354 项自动化测试全绿。

## v0.1.4

**紧急修复 v0.1.2 / v0.1.3 发布包在部分真机上启动即崩的问题**（双击后闪退 / 弹异常窗口，日志为 XamlParseException → TypeLoadException @ FindMimeFromData）。根因是 v0.1.2 起对自包含发布启用了 .NET 裁剪（PublishTrimmed partial）以进一步减小体积——WPF 不支持裁剪（官方会报 NETSDK1168），裁剪破坏了 WPF 加载内嵌图标资源所依赖的互操作链路，导致主窗口 XAML 初始化阶段崩溃；沙盒中的 323 项测试运行在未裁剪的普通构建上，无法暴露该问题，特此记录并**永久禁用裁剪**。v0.1.4 撤销裁剪、仅保留单文件压缩：单文件版体积由 40.2MB 回升至约 70MB（仍较未压缩的 163.9MB 小 57%），自包含免安装 .NET 特性不变，便携版不受体积变化影响。其余功能与 v0.1.3 完全一致，v0.1.2 / v0.1.3 用户请务必更新。

## v0.1.3

**启动器内存优化**（参考 PCL / HMCL 的内存管理思路）——版本安装 / 整合包导入 / 批量下载 / 游戏启动等重大操作结束后自动回收内存，空闲时段每 5 分钟定时清理（启动器忙碌时绝不干扰），显式声明工作站并发 GC；主页日志环形修剪（只保留最近 500 行，长会话不再撑爆内存）；设置页新增「启动器内存优化」开关（默认开）并显示当前内存占用。UI 对齐微软式 Fluent 风格：移除页面标题彩色强调条与卡片彩色图标芯片（更收敛的纯文字标题层级），卡片圆角统一为 Fluent 规范的 8px，任务中心状态徽章改用 Fluent 语义色（成功绿 / 失败红 / 强调蓝的 subtle 背景 + 彩色文字），快捷入口卡片新增悬停反馈，主页图标去彩色化。323 项测试全绿。

## v0.1.2

**体积大幅瘦身**——partial 裁剪 + 单文件压缩，自包含单文件 70.8MB → **40.2MB（-43%）**，免运行环境特性不变；修复下载断流重试后进度膨胀（服务器不支持断点续传时进度可超 100%）；修复 .hmc-part 满长时 Range 416 导致下载卡死；修复校验缓存戳文件名碰撞（极端路径/版本名下 A 的戳被 B 误用）；启动结束后切页回来不再丢失「已取消 / 启动失败 / 游戏运行中」终态文案。315 项测试全绿。

## v0.1.1

**多线程下载**（线程数可在设置页调整，1-256 默认 64，与 PCL 一致，启动补全 / 资源预下载全面提速）；**校验缓存**——每个版本完整校验一次后快速启动，不再每次启动都重新补全全部游戏文件（怀疑损坏可在设置中重新开启全量校验）；修复启动过程中切换标签页导致主页进度「丢失」（进度中枢跨页面回放，任何页面都能取消）；启动等待安装闸门期间也可取消；修正 README 中残留的历史版本号文案。

## v0.1.0

**下载页五分类对齐主流启动器**（全部 / 正式版 / 快照版 / 愚人节版 / 远古版），收录 2013–2026 历届共 10 个愚人节版本（附年份与简介徽章）；全量文案清理；默认 JVM 优化参数、自定义 JVM / 游戏参数、全屏启动；进度双行显示、任务取消、Esc 返回。
