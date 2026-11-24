# 液态玻璃（Liquid Glass）资料与实现说明

> 本文是「把 UGUI 换成玻璃 UI」这件事的材质研究记录：先把**磨砂玻璃**和**液态玻璃**讲清楚，
> 再把公开实现里最贴近 Apple Liquid Glass 的那套做法（ReGlass / Minecraft）拆到公式级，
> 最后说明本库怎么落地（`GlassRefraction` + `GpuGlassLayer.Mode = Liquid` +
> `LiquidGlassTheme`）。结论先给：**两者不是同一种材质的强弱档位，是两种不同的光学现象。**

---

## 1. 一句话区分

| | 磨砂玻璃（Frosted / Ground Glass） | 液态玻璃（Liquid Glass） |
|---|---|---|
| 核心光学现象 | **散射**（高斯模糊） | **折射**（斯涅尔定律） |
| 背景细节 | 被抹掉，只剩明暗与色块 | **完整保留**，只是被弯折/放大/挤压 |
| 能否看清背景内容 | 不能 | 能，而且边缘会被压成一条「镜面」 |
| 透明感来源 | 半透明 tint（0.12~0.25 白） | tint 极淡（0.05~0.10），主要靠边缘 |
| 边缘 | 一圈柔和高光 + 内阴影 | 1px 硬高光 + 强畸变带 |
| 立体感来源 | 阴影塑形 | **折射率差**（透镜） |
| 常见实现 | `backdrop-filter: blur()` | SDF + Snell + Fresnel |
| 典型参考 | macOS 侧栏、iOS 控制中心、Win7 Aero | Apple Liquid Glass、ReGlass、真实玻璃砖 |

**为什么很多人把两者搞混**：`backdrop-filter: blur()` 是 CSS 里唯一「看起来像玻璃」的东西，
所以「玻璃 UI = 模糊」成了一个默认联想。真实世界里随手一块厚玻璃（瓶底、窗玻璃边角）
根本不糊，它**扭曲**。Apple 的 Liquid Glass 就是把「扭曲」做成了 UI 材质。

---

## 2. 公开实现调研：ReGlass

- 仓库：<https://github.com/RedxAx/ReGlass>（MIT），CurseForge / Modrinth 上的 *ReGlass*
- 定位：把 Minecraft 的全部 UI 重画成液态玻璃，同时提供 `ReGlassApi` 给其它模组用
- 关键事实：它的默认样式 `blurRadius(0)` —— **默认模糊半径为 0**，
  也就是说「液态玻璃」在它那里是**零模糊、纯折射**。要糊得自己开 blur。
  （同时验证了用户的那句判断：液态玻璃通常不使用高斯模糊。）

### 2.1 核心 shader 的数学

`src/main/resources/assets/reglass/shaders/program/liquid_glass_gui.fsh`，逐点采样背景：

```glsl
// 1) 圆角矩形 SDF —— 拿到「离边缘多深」和「外法线」
vec3 sdgBox(vec2 p, vec2 b, vec4 ra);          // 返回 (dist, normal.xy)，dist 内部为负

// 2) 深度 → 入射角
float nmerged = -merged * inSize.y;            // 内部深度（像素，正值）
float xR      = 1.0 - nmerged / refThickness;  // 边缘 1 → 厚度处 0
float thetaI  = asin(pow(clamp(xR,0,1), 2.0)); // 掠射极限：边缘 θi=π/2
float thetaT  = asin((1.0/refFactor) * sin(thetaI));   // 斯涅尔定律，refFactor = 折射率
float edgeFactor = -tan(thetaT - thetaI);      // 位移量（恒正）

// 3) 位移方向 = 朝玻璃内部（−法线）
vec2 refrOffset = -normal * edgeFactor * 0.08 * vec2(inSize.y/inSize.x, 1.0);

// 4) 色散：R/G/B 三个通道用略微不同的位移
dispPixel.r = sample(uvPix + refrOffset * (1.0 - (0.985-1.0)*refDisp)).r;
dispPixel.g = sample(uvPix + refrOffset * (1.0 - (1.000-1.0)*refDisp)).g;
dispPixel.b = sample(uvPix + refrOffset * (1.0 - (1.015-1.0)*refDisp)).b;

// 5) 叠加 tint 与菲涅尔边缘
outColor = mix(dispPixel, vec4(tint.rgb,1.0), tint.a * 0.8);
outColor = mix(outColor, vec4(fresTint,1.0), fresnelFactor * refFresFac * 0.7 * nlen);
```

要点：

1. **位移量随深度平方收敛**：`xR²` → `asin` 让位移在紧贴边缘的 ~20% 厚度带里急剧变化，
   再往里迅速趋近 0。所以「强畸变」出现在边缘，越往中心越平。
   **要让整块面板都成透镜，折射带必须够宽**：库默认取短边的一半（`DefaultThicknessRatio = 0.5`），
   带刚好盖到中心 —— 于是边缘是强压缩镜面，内部是缓和放大，最中心一点才完全平。
   老版 ReGlass 的 `defaultRefThickness = 20` 在它几十像素高的按钮上就是这个比例，
   所以看起来整块按钮都在扭曲。
2. **方向朝内**（`-normal`）：边缘显示的是**玻璃内侧折出来的背景**，视觉上就是
   「瓶底那圈把远处景物压扁的环」。
3. **强度按屏幕高度缩放**（`0.08 * inSize.y`，@1080p ≈ 86px），所以不同分辨率观感一致。
4. **色散**用三通道微小位移差（0.985 / 1.000 / 1.015）实现，是「真实玻璃」最便宜的破绽补丁。
   （本库当前**只算不画**这组 UV，见 §3.2 —— 零自定义 shader 下做不了通道掩码。）
5. **菲涅尔**：`pow(1 + merged*..., 5)`，边缘亮度随掠射角 5 次幂上升 —— 这就是玻璃边缘那圈白线。
6. 它用 `smoothing` 做 SDF **平滑并集**（两块玻璃靠近时会「融」在一起），
   以及 `opHardSubtract` 做镂空 —— 这是 Apple 那种「玻璃会融合」的观感来源。

### 2.2 其它参考

- **Kirri's UI**（CurseForge）：明确是 *frosted glass*（"translucent panels with real blur"），
  说明「磨砂」在社区里是另一个独立品类，且需求很稳定。
- **WindUI**（Modrinth）：基于 ReGlass 起家，后来换成自己的 *Frosted Glass engine*。
- Apple Liquid Glass 的公开描述：不模糊背景；高光/阴影集中在边缘；元素靠近时形态会
  互相影响（smooth union）；受光照方向影响（顶部亮、底部暗）。

---

## 3. 本库的实现

### 3.1 分层

| 层 | 组件 | 职责 |
|---|---|---|
| 数学 | `src/Render/GlassRefraction.cs` | 纯 float 计算：玻璃单位 SDF（`GlassUnitSdf`）、斯涅尔位移（`ReGlassDisplacement`）、色散倍率（`DispersionScale`）、菲涅尔/眩光/阴影 alpha。**不依赖 Unity**，可离线回归测试。 |
| 档位 | `src/Render/GlassMode.cs` | `Frosted` / `Liquid` 两个材质档位。 |
| 几何 | `src/Render/GlassMeshBuilder.cs` | 把折射场烘进顶点 UV（环形细网格）：`BuildLiquid`（折射 + 色散三通道）、`BuildRim`（菲涅尔亮边）、`BuildShadow`（外阴影）。 |
| 渲染 | `src/Render/GpuGlassLayer.cs` | 单趟中性折射（全彩采样画透镜）、胶囊圆角、阴影层、菲涅尔亮边。色散因 SrcAlpha 混合做不了通道掩码，暂不画（见 §3.2）。 |
| 样式 | `src/LiquidGlassTheme.cs` | 极淡 tint、1px 硬亮边、胶囊面板/按钮、文字投影。 |

### 3.2 为什么折射是「烘进网格顶点」而不是写在 shader 里

本库的一个硬约束是**不引入自定义 shader**（发布包只有 DLL，没有 AssetBundle；
运行时也拿不到 `Shader.Find` 之外的东西）。所以折射不能像 ReGlass 那样在 fragment 阶段算
—— 只能用 Unity 内置的 `UI/Default` 采样一张纹理，而它只认顶点 UV。

于是把 `GlassRefraction` 的位移场**在 CPU 上算一次、烘进每个顶点的 UV**：

```
顶点位置 p  →  玻璃单位 SDF(p) → 法线 n → ReGlassDisplacement(depth, n, ...) → 采样点 p+offset
顶点 UV = (p + offset) / 屏幕尺寸
```

只要网格够细，顶点 UV 的线性插值就等价于逐像素位移。

色散（R/G/B 三通道位移差）在「零自定义 shader」下**做不到**：内置 `UI/Default` 是
`SrcAlpha/OneMinusSrcAlpha` 直通混合，按**整个 RGB** 加权，不是按通道掩码。给同一网格烘三组 UV
（中性/绿 = `Uvs`，红 = `RedUvs`，蓝 = `BlueUvs`）再画三趟、每趟用 `_Color` 挑一个通道，
会在 `alpha=1` 时把整块像素**完整替换**成该通道的采样 —— 后一趟覆盖前一趟，末趟（蓝）胜出，
整块面板变成纯蓝。所以要真正的色散需要自定义 shader 三次采样（ReGlass 原版
`liquid_glass_gui.fsh` 的做法）。

**当前实现**：液态档只画**中性（绿）通道** `Uvs` 的全彩折射 —— 折射透镜正确、背景细节弯折保留，
但没有彩边。三组 UV 仍全部计算（`GlassMeshBuilder.BuildLiquid`），供离线回归验证 ReGlass 的
色散数学（`R=1.105 / G=1.0 / B=0.895`），也为将来接自定义 shader 预留。

### 3.3 网格形状：为什么是「环形带」

折射位移**只存在于离边缘 `thickness` 以内**（再往里恒为 0）。所以：

- 中心区域：2 个三角形，恒等 UV（平玻璃）；
- 边缘带：9 环 × 88 点的四边形带，环间距用 `(i/(R-1))²` **往边缘加密**
  （掠射极限附近函数变化最剧烈）。

`thickness` 的自动值取短边一半（`DefaultThicknessRatio = 0.5`），带刚好盖到面板中心：
于是整块面板都在带内、整个面都成透镜，只有最中心一点是恒等映射。

结果：1197×973 的面板也只要 ~800 个顶点，而「为了边缘够细的均匀网格」要几万个。
而且顶点数**与面板大小无关**，只在矩形/参数变化时重建（不是每帧）。

### 3.4 参数（`GpuGlassLayer`）

默认值以 ReGlass 的 `ReGlassConfig` 为基准，但 `RefractionIndex` / `RefractionStrength` /
`ShadowStrength` 已按用户观感调过（见各行「本库」注）：

| 参数 | 默认 | 含义 / 调法 |
|---|---|---|
| `Mode` | `Frosted` | 磨砂 / 液态。**液态不走高斯模糊**，抓屏后原样直通。 |
| `CapsuleRadius` | `true` | 液态圆角自动取 `min(宽,高)/2`（ReGlass 的 `cornerRadiusPx`），胶囊形面板/按钮。 |
| `RefractionThickness` | 0 → 短边一半 | 折射带宽度（像素）。`0` = 按面板尺寸自动：短边的 `DefaultThicknessRatio`（0.5，上限 `DefaultThicknessMax` 200）—— 带盖到中心，整面成透镜。 |
| `RefractionIndex` | 1.5（ReGlass 1.4） | 折射率。1 = 不折射；本库调到 1.5 —— 边缘折得更深、镜面环更锐，体积感更强。 |
| `RefractionStrength` | 0.12（ReGlass 0.08） | 位移 ≈ `系数 × 屏幕高度`（@1080p 边缘最大 ≈ 126px）。本库调强到 0.12，透镜「浮」得更明显。 |
| `RefractionDispersion` | 7.0 | 色散强度（ReGlass `defaultRefDispersion`）。**当前只算不画**（见 §3.2 限制）：UV 数学在，但 GPU 因 SrcAlpha 混合做不了通道掩码，只画中性通道。将来接自定义 shader 才有彩边。 |
| `RimIntensity` | 0（ReGlass 0.20） | 菲涅尔亮边强度。本库默认 0 = 关（用户要求去反光，液态只留纯折射）。方向无关。 |
| `ShadowStrength` | 0.35（ReGlass 0.208） | 外阴影强度。本库调强到 0.35 —— 玻璃板「浮」在背景上的体积感更强。0 = 关。 |
| `ShadowStrength` | 0.208 | 外阴影强度（ReGlass `defaultShadowFactor`）。0 = 关。 |
| `CornerRadius` | 30 | 磨砂档圆角半径（液态档由 `CapsuleRadius` 接管）。 |

### 3.5 和 ReGlass 的差异（已知限制）

- **没有平滑并集 / 镂空**：ReGlass 能把相邻玻璃「融」在一起（`opSmoothUnion`）、用 `opHardSubtract`
  做镂空；我们按元素矩形独立成网格，不做布尔组合。
- **没有交互形变与 hover/focus 光晕**：ReGlass 的 `RIM_LIGHT_VEC` specular、`HoverScalePx` /
  `FocusScalePx` 只在 hover/focus（`hoverK/focusK`）时启用，需要把指针位置传进 shader；
  我们只能改网格（成本高）或改 CSS，静态面板没有这些。**参考图里的「顶部强高光」来自
  CSS 的 decorator 渐变 + 菲涅尔亮边，不是 shader 的定向光。**
- **每 widget 独立模糊档位**（`blurIndex` → `sampleBlur`）：液态档 `blurRadius=0`，本库液态
  直接用当帧抓屏，不做模糊；磨砂档的模糊强度是全局的，不是按元素。

---

## 4. 回归测试

- `tools/render-test/GlassRefractionTest.cs`：SDF 距离/法线、位移方向恒朝内、随深度单调递减、
  厚度处精确为 0、边界极限 `√(ior²−1)×0.08×sh`、各向异性 `×(sh/sw)`、色散倍率
  `R=1.105/G=1.0/B=0.895`、菲涅尔/眩光/阴影边缘解析值、全域无 NaN。
- `tools/render-test/LiquidGlassRenderTest.cs`：把 `GlassMeshBuilder` 生成的**同一份网格**
  （游戏里也是它）软件光栅化，逐像素断言：中心恒等、四边朝内且与解析场 ±4px、
  色散 R/G/B 三通道位移关系、菲涅尔上下边缘都有亮边、胶囊圆角、外阴影延伸到轮廓之外。
  同时输出 `liquid-glass-refraction.png` / `liquid-glass-full.png` 供目检。
- `tools/render-test/ThemeTest.cs`：两套主题的 CSS 契约，且**断言二者不相同**
  （防止某次改动把「液态」复制成「磨砂」）。
