# CuRmlGUI / RmlUi 踩坑记录

> 实现「把游戏 UGUI 界面替换成 CuRmlGUI 玻璃 UI」过程中遇到的全部问题。
> 重点是：**RmlUi 支持某个效果，但不接受现代浏览器写法**，需要变通。
> 每个问题都标注了「现代写法 → RmlUi 写法 → 验证方式」。

---

## 一、CSS 能力边界：支持，但不支持现代写法

### 1.1 `border-radius` 不支持百分比
- 现代写法：`border-radius: 50%`（画圆）。
- RmlUi：**不接受 `%`**，只认 `px`；写 `50%` 会退化成直角方块（亲眼所见「把圆画成正方形」）。
- 变通：用 px 半径 —— 600×600 → `border-radius: 300px`；120×120 → `60px`。

### 1.2 外阴影「泛光」在 offset=0 且 spread=0 时完全不可见
- 现代写法：`box-shadow: 0 0 40px rgba(150,190,255,0.9)`（四周泛光）。
- RmlUi：外阴影被裁剪到「边框盒之外」；当 **x/y 偏移与 spread 都为 0** 时没有可绘制区域 → 一点都不显示。
- 变通：**必须给 spread 或 offset**，例如 `box-shadow: 0 0 40px 12px rgba(150,190,255,0.9)`。
- 验证：`tools/render-test/GlowTest.cs`（离屏出图 `glow-test.png`，加 spread 后蓝色光晕出现）。

### 1.3 `image` decorator 的图片路径含空格时必须加引号
- 游戏装在 `C:\Program Files (x86)\...`，路径含空格。
- `decorator: image(C:/Program Files (x86)/.../icon.png contain)` —— 空格会被当作参数分隔，路径被截断 → 加载失败。
- 变通：`decorator: image("C:/Program Files (x86)/.../icon.png" contain)`（加引号）。

### 1.4 `<img>` 元素渲染透明 PNG 会显示成白色方块
- `<img src="...png"/>` 在游戏里显示为**白色方块**（透明度丢失 / 加载占位），不是白色图标。
- 变通：改用 `decorator: image(...)`（走 `load_texture` 回调，alpha 正常）。

### 1.5 「图标变白方块 / 阴影变楔形 / 只有第一个图标显示」——几何句柄复用导致顶点缓存串味（**最坑**）
- 症状：三个按钮只显示第一个图标；或图标位置出现一个**纯白方块**；或按钮外阴影变成大块方形/楔形光斑。换一下 DOM/CSS 就变样，看起来像「RmlUi 只支持第一个 decorator / GPU glass 干扰」。
- 真因：原生侧 `CompiledGeometryHandle` 就是**堆指针**（`reinterpret_cast<GeometryData*>`）。句柄释放后分配器会把它复用给新几何。渲染层若只按「几何句柄 + 纹理」缓存 `SKVertices`，就会把**旧几何的顶点/UV** 画到新元素上：
  - 旧顶点是白色方块的 → 新 element 显示白方块；
  - 旧顶点是阴影 quad → 阴影变成一块错位的光斑。
- 变通（已实现）：缓存项额外存**顶点指纹**（顶点数、索引数、v0 的 x/y/u/v、纹理尺寸），命中时校验，不一致立刻重建；同时原生 `ReleaseGeometry` 必须回调到 `SkiaCompositor.ReleaseGeometry()` 清缓存。
- 验证：`tools/render-test/PauseMenuTest.cs` 有一条**故意不注册释放回调**的回归用例，三个图标仍须正确渲染（靠指纹校验）。
- 教训：**离屏全绿不代表游戏正确**，反之**离屏出现的怪像也可能是测试宿主缺回调**。先对齐宿主回调，再判断是库还是文档的问题。

### 1.5b 离屏宿主必须注册 `wg_set_geometry_callbacks`
- 只注册 `draw/create/destroy/scissor` 而漏了 `release_geometry`，会让上面的缓存串味必然发生——离屏测试会稳定出现「白方块/楔形阴影」，而游戏里反而是好的。
- 正确姿势：`wg_set_geometry_callbacks(ctx, 0, (u, g) => comp.ReleaseGeometry((ulong)g))`。

### 1.6 TextMeshPro 字体 ≠ RmlUi 字体
- 游戏 UI 是 TextMeshPro（SDF 字体）；RmlUi 用普通 TTF/OTF（如 Liberation Sans）。
- 即使文字**内容**一致（已用 `SetElementText` 读原版文字），**字形 / 字距 / 行高 / 对齐**仍会不同——「文字与原版相差过大」的根因。
- 变通：导出游戏实际字体（非 SDF 的 TTF/OTF）喂给 RmlUi，或按原版字号/行高逐项精调。

### 1.7 磨砂玻璃有两条互斥路径
- GPU 玻璃：`EnableGpuGlass(ids)`（库推荐）—— 抓屏 + 1/8 模糊 + 圆角网格；`GpuGlassLayer.CornerRadius` 会 **clamp 到 min(w,h)/2**（所以 300 能让 600×600 成大圆、120×120 成小圆）。
- RmlUi 原生：`backdrop-filter: blur()` —— 需 `SetBackdrop(游戏像素)` 注入模糊源（CPU 路径）。
- 两者不要混用。

### 1.8 离屏 render-test 的 `box-shadow` 纹理尺寸超过窗口会被裁剪
- 日志会报 `desired box-shadow texture dimensions (220,220) larger than window region (220,180)`。
- **这不只是"可能被裁"**：`RenderManager` 会把 scissor 裁成非正方形（如 1130×1080），
  而 RmlUi 仍按 `<texture_dimensions>`（1130×1130）采样 → 面板/泛光被**纵向压扁成椭圆**。
- 修法：`SaveLayerAsTexture` 按 scissor 区域输出（纹理尺寸 = 区域尺寸，不再补成正方形）。
- 变通（测试侧）：测试窗口也要留足空间。

### 1.9 `transition` 不接受 `ease` 关键字
- 现代写法：`transition: opacity 0.12s ease;`
- RmlUi：`transition: <property> <duration> [<delay>]`，带 `ease` 会报 syntax error；
  整段样式解析失败会连带丢掉后面的规则（现象：图标突然变白方块）。用 `transition: opacity 0.12s;`。

### 1.10 元素盒是 dp，鼠标/屏幕是 px
- `wg_get_element_box` 返回 RmlUi 布局单位（dp）；磨砂网格、命中测试都要 `× dpiScale`。
- 用 `Screen.width / 位图宽度` 缩放只在 dpi=1 时成立，否则磨砂圆与 CSS 圆尺寸不一致 → 「错位的圆」。

### 1.11 动效不要靠改 width/height/margin 逐帧驱动
- 布局每变一次，box-shadow 的 1130×1130 模糊纹理就重算一次，一秒几十次 → 直接卡死。
- 用 `transform: translate() scale()`（只变矩阵，不触发布局/阴影），并让 GPU 磨砂网格用同一份变换
  （`GpuGlassLayer.SetElementTransform`），否则磨砂会脱节；动画期间可开 `FastMode`（降采样 + 隔帧重烘）。

---

## 二、把游戏 UGUI 替换成 CuRmlGUI 的坑

### 2.1 布局必须来自 Prefab（编译期），不能运行时读
- 运行时读 `RectTransform` 会：拖性能、不准确（布局动画中间态、噪声）。
- 正确做法：**开发时**用 UnityPy 离线解析 Prefab，把数值写死成常量。
- 例：暂停菜单从 `level1` 的 `PauseMenu` 读到：面板 600×600、文本 555.72×197.04、
  Return 120×120@(-240,-349)、Suicide 120×120@(0,-421.2)、Settings 120×120@(240,-349)。

### 2.2 Canvas 的 UI 缩放
- Canvas 的 `localScale` 在 Prefab 里是 **0**，运行时由 `PlayerCamera.uiScale` 设置。
- RmlUi 用 UI 单位：`new WebGuiView(w, h, dpiScale: uiScale)`，使 RmlUi 的 px 等于 Canvas UI 单位。
- 否则整体位置/大小会偏（屏幕适配参数，不是布局）。

### 2.3 GPU glass 与 RmlUi 层的关系
- `EnableGpuGlass(ids)` 是 Unity 侧用 `Graphics.DrawMeshNow` 画圆角磨砂网格，和 RmlUi 的 IMGUI 输出是两层，**不会**影响 RmlUi 的纹理/图标（曾误判成「只有第一个图标」，真因见 1.5 的几何句柄复用）。
- `CornerRadius` 是**单个值**，对所有 id 生效并 clamp 到 `min(w,h)/2`：所以同一个值（如 300）在 600×600 上是大圆、在 120×120 上是小圆，正好可用。
- GPU 玻璃的磨砂档只负责模糊、液态档只负责折射；圆角/描边/阴影仍必须由 CSS 的 `border-radius` / `box-shadow` 提供，两者要对齐。

### 2.4 cull 原生 UI 仍会拦截点击
- `CanvasRenderer.cull = true` 只隐藏**绘制**，`GraphicRaycaster` 仍会拦截点击（与 RmlUi 的点击冲突/双触发）。
- 变通：同时关掉对应 `GraphicRaycaster`（`enabled = false`），或用输入拦截层（仿 FrostedGlassDemo 的 Input Blocker）。

### 2.5 点击代理要覆盖多种交互机制
- 标准 `Button.onClick`。
- 自定义交互：例如 `AdaptiveButton` 在 `Update()` 里用 `Input.GetMouseButtonDown` + 距离判断触发，不走 onClick。
- 「完美还原交互」= RmlUi 点击 → 反射调用/转发到各自的原生逻辑，不能简化布局。

### 2.6 动态文字不能在 C# 里写死
- 暂停语录是运行时 `Locale.GetPauseQuote(type)` 生成的，随游戏状态变。
- 变通：运行时读 `pauseText.text` → `view.SetElementText(id, text)`。

### 2.7 RmlUi(IMGUI) 在 UGUI 之上 → 面板背景有层序限制
- 用 RmlUi 画「面板背景」会盖住 UGUI 同区域的图标/文字（RmlUi 在 UGUI 上层）。
- 只能：RmlUi 画整个面板（含内容），或改渲染层序（让 RmlUi 处于 UGUI 下方）。

### 2.8 游戏贴图的透明区域是「白色 + alpha 0」
- 导出的 Sprite 透明像素常为 RGB=(240,240,240)、alpha=0（不是纯黑）。
- 抠图要按 **alpha** 判断；只保留目标色（如白色图标），透明像素保持 alpha=0。
- 暂停按钮其实是**两张贴图**：`pauseMenuCircle.png`（黑圆底）+ `pauseMenuReturn/Exit/Settings.png`（**外圈白描边 + 中心图标**在同一张 40×40 里）。
  只贴中心图标时必须按**半径**过滤（本机：描边在半径 18–20，图标在半径 <15），否则白描边和黑圆底会一起带出来。
- 抠好的图标统一放到 **120×120 透明画布**上（中心图标按原尺寸 2.5 倍、居中），这样 `image(... contain)` 在任何按钮尺寸下都能居中且比例稳定。

---

## 三、离屏测试(render-test)与真实游戏的差异

- **无 `load_texture` 回调** → `<img>` 和 `image` decorator 都不会加载纹理（需手动加 `wg_set_load_texture_callback`）。
- **无 `wg_set_geometry_callbacks`** → 几何句柄复用会把旧顶点画到新元素上（白方块/楔形），见 1.5b。**必须注册**。
- **无 GPU glass**（`EnableGpuGlass` 是 Unity 侧）。
- **无 uiScale**（`dpiScale` 默认 1；游戏里是 `PlayerCamera.uiScale`）。
- **无 UGUI 层**（不存在层序干扰）。
- **无游戏后处理**（暗角/泛光会放大亮度差，游戏里看起来比离屏「更亮更晕」）。
- 结果：离屏能验证「文档/样式/缓存」是否正确，但**最终观感必须在游戏里看**。
- 推荐做法：把游戏里用的那份文档抽成纯 C#（`PauseMenuDocument.Build()`），离屏**直接加载同一份**（`PauseMenuTest`），而不是复制一份 CSS——否则两边会漂移。

---

## 四、工程/工作流坑

- 部署前必须杀游戏进程，否则 `CuRmlGUI.dll` 被占用、复制失败。
- 主工程与 `render-test` 要分别 build；改主工程后要重新 build 主工程再部署（不能只 build render-test）。
- git 历史里若混入 token，GitHub 的 secret scanning 会拦截 `push`（用 `git filter-branch` 从历史移除后 force push）。
- 改 CG 风格控件时：RmlUi 的 `inset 0 0 0 1px`（spread 无 blur 的一圈边）会**画在顶部高光之上**，把高光压淡——需要调整 shadow 顺序或去掉。

### 4.1 每帧全屏重绘是帧率杀手（已内置「局部更新」）

RmlUi 的脏判定是**整篇文档**级别：`SetElementProperty` / `SetElementText` / 鼠标 hover 只要改了
任何东西，`wg_render` 就会把整屏（1920×1080）重新光栅化，再把 8MB 纹理整张传上 GPU。
实测：tooltip 跟随鼠标 = 每帧 10~20ms，帧率从 188 掉到 20~30。

库里的做法（`SkiaCompositor` + `WebGuiView.Update`）是两遍渲染：

1. **记录遍**：`BeginRecordPass()` → `wg_render()`。只记录绘制调用（句柄、纹理、顶点哈希、包围盒），
   **不写基座位图**；和上一帧命令列表比较：
   - 完全一致 → 本帧直接跳过（不光栅、不上传）。这就是「静止时零成本」。
   - 不一致 → 取首尾不同的命令段，并上两帧的包围盒，得到脏区域。
2. **渲染遍**：`BeginFrame(partial, dirty)` 把脏区域擦成透明，再用 `wg_render()` 重放所有调用
   （不相交的直接跳过，相交的夹到脏区域），最后只上传脏区域的纹理分块（256×256 暂存 + `Graphics.CopyTexture`）。

几个必须遵守的细节（踩过的坑）：

- **记录遍不能跳「图层内」的绘制**。box-shadow 的纹理是在 `PushLayer` 之后用图层内容生成的
  （`GeometryBoxShadow::GenerateTexture` → `SaveLayerAsTexture`），记录遍若把图层绘制也跳过，
  缓存下来的阴影纹理就是空的。因此：基座上的绘制跳过，**图层内的绘制照常真实执行**。
- **记录遍不能往基座合成图层**（`CompositeLayers(dst=基座)`）：跳过后保守地整帧重绘，
  否则基座的脏区域外会残留不完整的合成结果。
- **脏区域要并上「上一帧」的包围盒**，否则元素移走后旧位置不会被擦掉。
- **比较纹理内容变化**：纹理句柄不变但内容被替换（`RegisterTexture` 重注册）时几何完全一样，
  比较不出差异 → `InvalidateCommands()` 直接强制整帧。
- **裁剪遮罩不能进哈希用「版本号」**：遮罩每帧重建，版本号每帧递增会把所有绘制都判定成变化
  （永远整帧重绘）。要哈希**路径点本身**（同形状每帧给同样的点）。
- 动画/呈现层不要走文档：入场缩放、黑幕淡入、鼠标镜面高光都是 `OnGUI` 里的 GPU 四边形 /
  投影矩阵（`PresentOnGui(alpha, scale, betweenGlassAndUi)`、`GpuGlassLayer.PresentScale`），
  一次文档重绘都不用。
- 回归：`tools/render-test/PartialUpdateTest.cs` 断言「无变化 → 跳过渲染」、
  「脏区域收缩到变化元素附近」、「局部结果与整帧重绘逐像素一致」，并跑在真实暂停菜单文档上。

---

## 五、浏览器写法 → RmlUi 等价（CuRmlGUI 的 CssCompat 已自动重写）

RmlUi 6.3 未注册这些现代 CSS 属性，`WebGuiView.CssCompatEnabled`（默认开）会在送进原生前改写：

| 浏览器写法 | RmlUi 等价 | 说明 |
|---|---|---|
| `text-shadow: x y [blur] color` | `font-effect: shadow(x y color)` | **模糊半径会被丢弃**（RmlUi 的 font-effect 没有 blur），告警一次 |
| `outline: w style color` | `box-shadow: 0 0 0 (w+offset) color` | 非 `solid` 退化为 solid；`outline-offset` 并入 spread |
| `background: linear-gradient(...)` | `background-color: transparent; decorator: linear-gradient(...)` | 仅当整条声明是**单个**渐变函数；与颜色/多层混合则原样保留 |

其它注意：
- `text-shadow: none` / `outline: none` 被忽略（不做处理）。
- 无法安全转换的声明**逐字节保留**并告警，绝不静默改变语义。
- 排查样式问题时把 `view.CssCompatEnabled = false` 关掉兼容层，直接用原生 RmlUi 写法定位。
- 原生 RmlUi 推荐写法（无需兼容层）：`font-effect: shadow(...)`、`font-effect: outline(...)`、`decorator: linear-gradient(...)`。

