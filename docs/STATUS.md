# CuRmlGUI 现状与路线图

> 记录「把 Casualties Unknown 的 UGUI 换成玻璃 UI」这件事到目前为为止：
> 发现的瓶颈、已经实现的、还没实现的、以及要把范围扩到**全部 UI** 时需要的资源清单。
> 踩坑细节见 `docs/PITFALLS.md`。

---

## 0. 一句话结论

RmlUi 本身没问题，问题在**渲染管线是「整篇文档级脏判定 + 全屏 CPU 光栅 + 全量纹理上传」**。
把它改成「两遍渲染 + 脏区域重绘 + 脏区域上传」之后，暂停菜单在鼠标移动时从 20~30fps 回到接近本体。
剩下的性能瓶颈都在「动态背景/复杂动效」这类场景，不在静态面板。

---

## 1. 性能瓶颈（按影响排序）

| # | 瓶颈 | 层级 | 现象 | 现状 |
|---|---|---|---|---|
| 1 | 脏判定是整篇文档级：任意 `SetElementProperty`/`SetElementText`/hover → `wg_render` 全量重光栅 1920×1080 + 8MB 纹理整张上传 | 库 | 10~20ms/帧，188fps→20~30fps | **已修**（两遍渲染 + 脏区域） |
| 2 | 每帧写 CSS 属性（镜面高光每帧 2 次 `left/top`；tooltip 每帧写 `left/top`） | 模组 | 鼠标不动也永久「脏」，空闲 30fps | **已修**（去重 + 移出文档） |
| 3 | 呈现层没有动画通道，入场动画只能改文档属性 → 每帧重绘 | 库 | 「要动画」=「要掉帧」 | **已修**（`PresentOnGui(alpha, scale, interlude)`） |
| 4 | 磨砂每帧抓屏 + 重算高斯 | 库/模组 | 暂停期间 GPU 空转 | **已修**（`StaticSource` 由调用方显式开启） |
| 4b | `MarkSourceDirty` 只置 `_sourceDirty`，没清 `_captured` → Blur 先于 Capture 跑，把脏标记清掉，Capture 永远跳过 → **磨砂定格在第一次抓到的画面** | 库 | 暂停菜单第二次打开时背景不变 | **已修**（`MarkSourceDirty` 同时置 `_captured = false`） |
| 4c | `SaveLayerAsTexture` 把阴影纹理补成正方形，与 RmlUi 记录的 w×h 不一致 → v 被放大 side/h 倍 | 库 | 非方形卡片的光影整体变形/错位 | **已修**（纹理尺寸严格等于 scissor，新增 `BoxShadowShapeTest`） |
| 5 | 后端是 flipY（Unity bottom-up）但核心不知道 → `box-shadow: 0 24px` 画到元素**上方** | 库 | 「偏移的副本卡片」 | **已修**（`wg_set_flip_y` + 核心取反） |
| 6 | `SaveLayerAsTexture` 在 flipY 下把源矩形和目标各翻一次 | 库 | 阴影纹理里面板背景错位（真·重影） | **已修** |
| 7 | 位图 → 纹理只能全量（premul→unpremul 2M 像素 + 8MB 上传） | 库 | 小改动也要付全屏代价 | **已修**（脏区分块上传） |
| 8 | 几何句柄是原生堆指针，释放后被复用 | 库 | 白方块 / 楔形 / 只有首个图标 | **已修**（顶点指纹校验） |
| 9 | 文字光栅没有字形图集缓存层 | 库 | 文本一改就重栅该段 | 未做 |
| 10 | 记录遍在带 `filter`/`backdrop-filter` 的文档上会再执行一次图层合成 | 库 | 这类文档重绘成本 ×2 | 部分缓解（跳过基座合成） |
| 11 | RmlUi 硬限制：`border-radius` 不支持 `%`、`transition` 不能带 `ease`、`<img>` 透明 PNG 变白块 | 文档 | 样式写不出来/图标白方块 | 已记入 PITFALLS |

---

## 2. 已实现

### 2.1 库级（`src/Render`、`src/WebGuiView.cs`）

- **两遍渲染 / 局部更新**
  - 记录遍：只收集绘制调用（句柄、纹理、顶点哈希、包围盒），与上一帧比较。
    完全一致 → 整帧跳过（不光栅、不上传）。
  - 渲染遍：只擦脏区域 + 把绘制夹到脏区域 + 跳过不相交的调用。
  - 脏区域 = 首尾不同命令段 ∪ 上一帧同段包围盒（+2px），超过 65% 视口就退回整帧。
  - 记录遍里「图层内」的绘制照常真实执行（box-shadow 纹理由图层内容生成）。
- **脏区域上传**：256×256 暂存纹理 + `Graphics.CopyTexture`（带探针与整张回退）。
- **零重绘动画通道**：`PresentOnGui(alpha, scale, betweenGlassAndUi)`、
  `GpuGlassLayer.PresentScale/PresentAlpha`；黑幕改成「玻璃之后、UI 之前」的 GPU 四边形。
- **flipY 阴影方向**（核心 + `wg_set_flip_y`）、**`SaveLayerAsTexture` 双翻转**、**几何指纹校验**。
- **GPU 玻璃**：圆形网格 + 边缘 UV 折射 + 8-tap 盒式模糊降/升采样；暂停期间只算一次。
- **按需渲染**：`MaxRenderFps`、`RequestRender(linger)`、`wg_update_delay`。
- **诊断**：`TakeRenderStats()` 输出 `partial / dirty WxH / skipped` 等分项。

### 2.2 模组级（暂停菜单）

- 布局逐像素对齐 Prefab（面板 600×600、三个按钮 120×120）。
- 图标离线抠中心图形（丢掉外圈白描边）→ 120×120 最近邻 3× → 内嵌 `.rgba`。
- 点击代理按 `Button.onClick.GetPersistentMethodName(0)` 映射（Settings / TryQuit / TogglePause）。
- tooltip 单浮层跟随鼠标 + 限屏 + 0.12s 淡入。
- 自爆 4 段变红（5 张预着色骷髅）。
- 设置页打开时：暂停页 UI / 磨砂 / 黑幕全部让位，黑幕交还原版 `PauseHandler.background`。
- 入场「从大往小砸入」（1.55× → 1×，三次缓出），退场放大 + 淡出；全程零重绘。

### 2.3 回归测试（`tools/render-test`）

| 测试 | 守什么 |
|---|---|
| `PauseMenuTest` | 暂停菜单黄金图：图标都画出来、无白描边、句柄复用不画旧顶点 |
| `PartialUpdateTest` | 无变化跳过、脏区域收缩、局部结果 == 整帧逐像素（合成文档 + 真实暂停菜单文档） |
| `ShadowFlipTest` | flipY 下阴影不能跑到元素上方 |
| 其它 | backdrop / effects / csscompat / controls / glow / decor / theme |

实测脏区域：tooltip 移动 280×26、文案变化 182×26、图标变色 124×124，局部与整帧 **0 像素差**。

---

## 3. 未实现

| # | 缺口 | 说明 / 想要的样子 |
|---|---|---|
| 1 | 多矩形脏区 | 现在只有「首尾命令段并成一个矩形」；两个远距离元素同时变会退化成一整块 |
| 2 | 脏区上传仍走 CPU 同步读回 | 只有脏区，但仍是 `ReadPixels`；理想是 Skia 直接写共享纹理 / 全 GPU 合成 |
| 3 | 字形图集缓存 | 文本改动仍重栅整段文字 |
| 4 | 库没有统一动画/时间线 API | 现在动画靠模组手写 `pauseProgress`；RmlUi `transition` 走属性 → 会重绘，不能当动效方案 |
| 5 | 玻璃只支持「世界静止」 | 运动场景要每帧抓屏+高斯（只有 `FastMode` 半速）；没有脏区玻璃 |
| 6 | 记录遍在 filter/backdrop 文档上重复合成 | 需要真正的「只记录不执行」模式（box-shadow 纹理必须真跑，需区分） |
| 7 | 液态玻璃没有「玻璃融合」/hover 光晕 | ReGlass 的 `opSmoothUnion` + `RIM_LIGHT_VEC` specular 只在 hover/focus 启用，我们按元素矩形独立成网格 |
| 8 | `_forceFull` 在纹理内容替换时整帧重绘 | 正确但可再收窄 |
| 9 | **只替换了暂停菜单** | 见第 4 节清单 |
| 10 | 皮肤层没沉淀成库组件 | 槽位解析 / 点击代理 / tooltip 还是 `PauseMenuSkin` 单例写法，换面板要复制 |

---

## 4. 全部 UI 清单（玻璃化范围）

来源：`level1`（游戏内）、`level0`（主菜单）。用 `tools/ui-assets/dump_ui.py` 可重新导出。

### A. 主菜单（`level0` → Canvas order 0）

`MenuBackground`（Sky / Sun / BackClouds / FrontClouds / Back-Mid-CloseMountains / CaveBackground /
Floor / DropCapsule / Shadows / SleepingBag / TutorialRadio，视差）、`Logo`、`Version`、`VersionWarning`、
`LANGWARNING`、`LANGOUTDATED`、`TutorialWarning`、`Warning`、`Cover`、`Credits`、`RunSettings`。

### B. 游戏内 HUD（`level1` Canvas order 0 → `MainView`）

`PinnedRecipe`、`GunMenu`（Rack/Eject/Safety/BulletImage/Keybind…）、`CurrentlyHolding`×2、
`DepthMeter`、`Status1/2`、`CraftButton`、`HoldingImageContainer`、`Crosshair`、
`RadialMenu`（1197×918）、`AltHover`（ItemLabel）、`ItemCustomizer`、`CraftPanel`（1197×973）、`CurrentItem`。

### C. 覆盖式面板 / 全屏页（同一 Canvas 的其它直接子节点）

`PauseMenu`（**已完成**）、`SaveMenu`（**已完成**，保存并离开 / 继续）、`StatMenu`、`EndScreen`、
`Consciousness`、`Moodles`、`TalkText`、`TimeScaleShow`、`BrainFlash`、`DragItem`、
`MinigameScreen`（1048×1048，内含 Bandage/AED/Shrapnel/Cargo/Defib/Dislocation/Amputation/Syringe/
HandCrank/Keypad/Lockpick/SelfHarm/ProsthesisRepair 等小游戏）、`TraderMenu`、`ContainerMenu`、
`Suicide`、`Button`。

### D. 确认排除：医疗 / 肢体面板

`WoundView`（414 节点：Limbs 下 Head/Thorax/Abdomen/Arm/Forearm/Hand/Thigh…，每段还有
`Head (1)` / `Disf` / `Eye` / `Cargo` 之类的叠加层）—— **已确认不碰**。

### 建议顺序

1. **存档/结束类**（SaveMenu、EndScreen、Suicide）：纯文本+按钮，直接复用暂停菜单那套。
2. **主菜单**：视觉权重最大（视差背景 + Logo），需要先决定背景是否整体玻璃化。
3. **常驻 HUD**：CurrentlyHolding、Status1/2、GunMenu、DepthMeter、Moodles、CraftButton。
4. **容器/交易/合成**：格子 + 列表 + 拖拽，工作量大，要先把「物品图标」管线做好。
5. **小游戏**：圆形表盘 + 指针交互，最后做。

---

## 5. UnityPy 资源工作流

```powershell
py tools/ui-assets/dump_ui.py list                 # 所有 Canvas（level1 是游戏内，level0 是主菜单）
py tools/ui-assets/dump_ui.py canvastree 0         # 整个 Canvas 层级（含 Image 的 sprite 名、TMP 文本）
py tools/ui-assets/dump_ui.py tree MainView        # 按名字找一棵子树（UI_MAXDEPTH 控制深度）
py tools/ui-assets/dump_ui.py sprites button       # 按名字筛 Sprite → PNG（%TEMP%\opencode\unityui）
py tools/ui-assets/montage.py <目录> <输出.png> 4 200   # 拼成对照表一次看完
```

已经确认的事实：

- **UI 贴图几乎都是「黑底 + 纯白形状」的像素画**（`pauseMenuCircle` 黑圆、`Circle` 白圆、
  `pauseMenu{Death,Merc,Return,Settings,Exit}` 40×40 图标、`sleepcircle` 圆环、`woodpanel` 木纹）。
  所以「只抠中心图形 + 最近邻整数倍放大」是正确管线，不需要插值。
- 圆形面板是**黑圆 + 白环**两张（`pauseMenuCircle` + `normalCircleAlpha`/`Circle` 这类遮罩），
  玻璃化时直接换成 CSS 圆 + GPU 磨砂，不需要这两张贴图。
- 小游戏表盘（`bandageCircleInner`、`aedbutton`、`liquiddraincircle`…）是**整块像素画**，
  要先把盘面、指针、刻度拆开再判断哪些能换成 CSS。

### 5.1 UnityPy 读不到 level1 的 MonoBehaviour → 直接扫原始字节

`level1`/`level0` 里的 `Image` / `TextMeshProUGUI` / `Button` 用 `read_typetree()` 读不出来
（`Expected to read N bytes, but only read 32 bytes`，场景文件把 MonoBehaviour 的 type tree 剥了）。
能直接读的只有 `RectTransform` / `Canvas` / `CanvasRenderer`，也就是**尺寸与锚点**。

但是**原始字节是完整的**，`tools/ui-assets/scan_scene.py` 直接按 4 字节对齐扫：
- **PPtr**（`fileID:int32 + pathID:int64`）→ 解析出 `Sprite`，就得到这个节点用的图；
- **Unity 字符串**（`int32 长度 + UTF-8`）→ 得到 `UILocalizer` 的本地化 key、
  `Button.onClick` 的方法名、TMP 的默认文本。

```powershell
py tools/ui-assets/scan_scene.py SaveMenu level1
```
```
SaveMenu/Button  256x256 @(-150.0,-155.0)  sprite=uiBlockSmall
                 str=WorldGeneration, Assembly-CSharp,SaveAndExit, UnityEnginesaveexit,saveexitdsc
  SaveMenu/Button/Image  96x96  sprite=saveicon
```
这样离线就能拿到「布局 + 图 + 文本 key + 点击方法」，不需要进游戏按任何键。

插件里另有一个 `F9` 诊断（`UiProbe.cs`）作为补充：它读的是**运行时真实值**
（TMP 实际文本、Image 的实际颜色、CanvasGroup alpha），样式类问题用它更快。


### 5.2 图标抠图管线（`cut_icons.py`）

```powershell
py tools/ui-assets/cut_icons.py <in.png> assets/icons/<name> 0.40 3 0           # 白图形 + 外圈描边
py tools/ui-assets/cut_icons.py <in.png> assets/icons/<name> 0.75 3 0 invalpha  # 白色实心块 + 图形被挖空
```

- **亮度转 alpha**：黑→透明、白/彩色保留（红色强调不会丢）；
- **半径过滤**（`<0.7` 时启用）：丢掉 40×40 图标外圈的白描边；
- **invalpha**：有些图标是「白色实心块，图形被挖空（alpha=0）」，图形只能从 alpha 的补集恢复
  （`saveicon` 就是这种）；
- 裁包围盒 → 居中补成正方形 → **最近邻整数倍放大**（`x3`）→ 透明像素 RGB 归零；
- 输出 `<name>.rgba` + `-preview.png`。

`IconAssets.SizeOf()` 由资源长度反推（`sqrt(len/4)`），所以正方形这个约束必须保持。
已用 `pauseMenuDeath.png` 复现了现有的 `suicide.rgba`，管线验证通过。



--- 

## 6. 约定（写代码前先对齐）

- 只改样式，不改布局/交互；面板位置尺寸取 Prefab 的 `anchoredPosition` / `sizeDelta`。
- 光影只用库预设（`FrostedGlassTheme` / `LiquidGlassTheme` 的 `.card` / `.lg-button`），不自己写贴图光影。
- 图标：**开发期离线**抠图，运行时不读文件、不解码 PNG（内嵌 `.rgba`）。
- 泛光要白光、也要往内照，不要白描边圈。
- 像素风图标必须最近邻放大。
- 日志/注释不翻译，玩家可见文本走 `I18n`。
