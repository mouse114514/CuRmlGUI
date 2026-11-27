using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace CuRmlGUI.Render
{
    /// <summary>
    /// GPU 玻璃层，两种材质档位（<see cref="GlassMode"/>），全部在 GPU 上合成、
    /// 零 CPU 读回、零自定义 shader：
    ///
    /// <para><b>磨砂（<see cref="GlassMode.Frosted"/>，默认）</b>：</para>
    ///  1. 宿主在 OnGUI 里先用 <c>alpha = 0</c> 画一次 UI（触发合帧），再调 <see cref="Capture"/>，
    ///     用 <c>ScreenCapture.CaptureScreenshotIntoRenderTexture</c> 抓「游戏画面、但不含我们 UI」；
    ///  2. 下一帧 Update 里 <see cref="Blur"/>：全屏 → 1/2 → 1/4 → 1/8，
    ///     在 1/8 上做可分离的「密集 8 tap 盒式模糊」（采样点间距 1 个 1/8 像素，
    ///     相邻采样不会产生重影），用两两 50% 平均的归约树等权合成（alpha 恒为 1，不变暗），
    ///     再逐级双线性放大回全屏；
    ///  3. <see cref="Draw"/> 用程序化圆角矩形网格（三角扇 + 边缘 UV 偏移）采样模糊图。
    ///
    /// <para><b>液态（<see cref="GlassMode.Liquid"/>）</b>：<b>完全不模糊</b>。
    /// 抓屏原样使用，改由 <see cref="GlassRefraction"/> 把「圆角矩形 SDF + 斯涅尔定律」算出的
    /// 折射位移场烘进一张<b>环形细网格</b>的顶点 UV（中心是恒等映射的 2 个三角形，
    /// 边缘是一条 9 环 × 88 点的弧形带），再用顶点色画一圈菲涅尔高光边。
    /// 因此背景细节完整保留、只是被弯折 —— 看上去是「透明的厚玻璃」而不是「糊掉的毛玻璃」。
    /// 代价：网格必须在矩形变化时重建（磨砂只需要 1 圈顶点，液态需要 ~800 个）。</para>
    ///
    /// <para><b>关于色散（彩边）。</b>ReGlass 的 R/G/B 三通道各采一次样，边缘会有一圈彩边。
    /// 但「零自定义 shader + 内置 UI/Default（<c>SrcAlpha</c> 混合）」做不到按通道掩码合成：
    /// <c>SrcAlpha</c> 是整块 RGB 加权，分三趟会互相覆盖（末趟胜出 → 整块纯蓝）。
    /// 所以液态档目前<b>只画中性（绿）通道</b>的全彩折射 —— 透镜正确，但没有彩边。
    /// 要真正的色散需要自定义 shader（ReGlass 原版 <c>liquid_glass_gui.fsh</c> 三次采样）。</para>
    ///
    /// <para>绘制永远发生在抓屏之后、UI 纹理之前 —— 所以玻璃不会被自己抓进去（无反馈）。</para>
    ///
    /// 注意：一个屏幕建议只让一个视图启用；每个实例会占用数张全屏 RT。
    /// </summary>
    public sealed class GpuGlassLayer : IDisposable
    {
        private sealed class Panel
        {
            public string Id;
            /// <summary>磨砂档的圆角网格。</summary>
            public Mesh Mesh;
            /// <summary>液态档的折射网格（中性/绿通道 UV —— 单趟全彩采样，画出折射透镜）。</summary>
            public Mesh MeshG;
            /// <summary>液态档的菲涅尔高光边（纯白叠光）。</summary>
            public Mesh RimMesh;
            /// <summary>液态档的外阴影（黑色叠暗）。</summary>
            public Mesh ShadowMesh;
            public Rect Rect;
            public int ScreenW, ScreenH;
            public int Radius;
            public float Refraction;
            public bool Built;

            // 液态档位的形状签名（任一变化都要重建网格）
            public GlassMode Mode;
            public float Thickness, Index, Strength, Rim, Disp, Shadow, LensK, LensExponent, Stretch;
            public GlassRefraction.GlassLensMode LensMode;

            public bool Matches(Rect r, int sw, int sh, int radius, float refraction,
                                GlassMode mode, float thickness, float index, float strength,
                                float rim, float disp, float shadow, float lensK,
                                GlassRefraction.GlassLensMode lensMode, float lensExponent, float stretch)
                => Built
                   && Rect == r
                   && ScreenW == sw && ScreenH == sh
                   && Mode == mode
                   && RadiiEqual(radius, refraction)
                   && FloatsEqual(Thickness, thickness)
                   && FloatsEqual(Index, index)
                   && FloatsEqual(Strength, strength)
                   && FloatsEqual(Rim, rim)
                   && FloatsEqual(Disp, disp)
                   && FloatsEqual(Shadow, shadow)
                   && FloatsEqual(LensK, lensK)
                   && LensMode == lensMode
                   && FloatsEqual(LensExponent, lensExponent)
                  && FloatsEqual(Stretch, stretch);

            private bool RadiiEqual(int radius, float refraction)
                => Radius == radius && Mathf.Abs(Refraction - refraction) < 0.01f;

            private static bool FloatsEqual(float a, float b) => Mathf.Abs(a - b) < 0.001f;
        }

        private const int TapCount = 8;

        private readonly List<Panel> _panels = new List<Panel>();
        private Material _material;
        private Material _blitMat;
        private Material _rimMat;
        private Material _shadowMat;
        // 液态档的**色散**材质：自定义 shader（Unity 预编译进 AssetBundle）按 R/G/B 三通道
        // 各自采样（R 用 uvR、G 用中性 uv、B 用 uvB）→ 边缘出现一圈彩边。
        // 游戏运行时 Shader.CreateShader 不可用，必须用 Unity 编辑器预编译的 bundle。
        // 找不到 bundle/shader 时为 null，Draw 回退 _material（只画中性，无色散）。
        private Material _dispMaterial;
        private AssetBundle _dispBundle;
        private Texture2D _white;
        private Texture2D _black;

        // 抓屏 → 1/2 → 1/4 → 1/8（在 1/8 上模糊）→ 逐级放大回全屏。
        private RenderTexture _screen, _half, _quarter, _eighth, _glass;
        private RenderTexture _h8, _v8;
        private RenderTexture[] _taps8, _red4, _red2;
        private int _w, _h;
        private bool _captured, _ready;
        private int _fastTick;

        /// <summary>
        /// 玻璃材质档位（默认 <see cref="GlassMode.Frosted"/>）。<b>这是「磨砂 / 液态」的开关，
        /// 不是强度旋钮</b>：液态档不走高斯模糊，改走折射网格。
        /// </summary>
        public GlassMode Mode { get; set; } = GlassMode.Frosted;

        /// <summary>圆角半径（屏幕像素）。磨砂档直接用这个值。</summary>
        public int CornerRadius { get; set; } = 28;

        /// <summary>
        /// 液态档的圆角是否自动取<b>胶囊形</b>（<c>min(宽, 高) / 2</c>）。
        /// <para><b>默认 false = 关</b>：面板是<b>圆角矩形</b>，用 <see cref="CornerRadius"/>
        /// （28px）。真实 UI 面板不是胶囊型（只有按钮才可能是胶囊，且不会有这么大的按钮）；
        /// 胶囊会让大圆角把面板两端削掉、文字溢出面板范围。要胶囊按钮/胶囊面板再显式设 true
        /// （ReGlass 参考图里那排胶囊形面板是它自己的风格，本库不默认）。
        /// 磨砂档不看这个值，仍用 <see cref="CornerRadius"/>。</para>
        /// </summary>
        public bool CapsuleRadius { get; set; } = false;

        /// <summary>
        /// 磨砂档的边缘折射量（屏幕像素），只作用于网格最外一圈顶点；0 表示不做边缘折射。
        /// <para>液态档不用这个值 —— 它用的是 ReGlass 的逐顶点折射场。</para>
        /// </summary>
        public float RefractionPixels { get; set; } = 5f;

        /// <summary>
        /// 液态档的「玻璃厚度」= 折射影响带宽度（屏幕像素，从边缘往内算）。
        /// <b>默认 <see cref="GlassRefraction.DefaultThickness"/> = 13.15（ReGlass 默认）</b>——
        /// 折射只发生在边缘那一条带里，中间是平的：这才是「液态玻璃」的观感
        /// （<b>边缘弯曲 + 中间轻微错位</b>），强调扭曲而不是缩放。
        ///
        /// <para><b>注意</b>：厚度越大，折射带越宽；到<b>短边一半</b>就盖满整个面板，
        /// 中间也变成最大位移 → 看起来是<b>放大镜</b>而不是玻璃。要放大镜感请显式给大值，
        /// 不要当作默认。传 0 = 按面板尺寸自动（短边的 0.5，即放大镜那套）。</para>
        /// </summary>
        public float RefractionThickness { get; set; } = GlassRefraction.DefaultThickness;

        /// <summary>
        /// 液态档的折射率（默认 <see cref="GlassRefraction.DefaultIndex"/> = 1.5）。1 = 不折射；
        /// 越大边缘畸变越强。
        /// </summary>
        public float RefractionIndex { get; set; } = GlassRefraction.DefaultIndex;

        /// <summary>
        /// 液态档的色散强度（ReGlass <c>defaultRefDispersion</c> = 7.0）。0 = 关。
        /// <para>色散是 R/G/B 三通道用 <c>NR=0.985 / NG=1.000 / NB=1.015</c> 各采一次样，
        /// 边缘因此出现一圈彩色 —— 参考图上「边缘彩边」就是它。<b>但本库只画中性（绿）通道</b>：
        /// 内置 UI/Default 的 SrcAlpha 混合按整个 RGB 加权，三趟会互相覆盖成纯蓝，
        /// 零自定义 shader 约束下做不到真正的三通道色散（见本文件 BuildLiquid 处注释）。</para>
        /// </summary>
        public float RefractionDispersion { get; set; } = GlassRefraction.DefaultDispersion;

        /// <summary>
        /// 液态档的位移强度：ReGlass 用一个<b>固定的</b> 0.08 乘屏幕高，
        /// 所以边缘最大位移 ≈ <c>RefractionStrength × 屏幕高度</c>（默认 @720p 约 58px）。
        /// </summary>
        public float RefractionStrength { get; set; } = GlassRefraction.DefaultStrength;

        /// <summary>
        /// 液态档的<b>透镜强度</b>（径向透镜，中心放大/缩小、边缘压成一条缝）。
        ///
        /// <para><b>默认 0 = 关</b>：走 ReGlass 的边缘折射公式（见 <see cref="RefractionStrength"/>）。
        /// 用户实测 ReGlass 边缘折射是「<b>边缘放大、中心正常</b>」（放大镜反了），
        /// 所以本库默认<b>不做透镜</b>，只保留边缘折射 + 按形状拉伸；
        /// 要放大镜观感再显式给 <see cref="GlassRefraction.DefaultConvexK"/>（0.30，
        /// 中心放大 <c>1/(1−k)</c> ≈ 1.43 倍）。凸 / 凹由 <see cref="LensMode"/> 决定。</para>
        /// </summary>
        public float LensStrength { get; set; } = 0f;

        /// <summary>液态档的<b>透镜模式</b>：凸透镜（中心放大，默认）或凹透镜（中心缩小）。
        /// 仅当 <see cref="LensStrength"/> &gt; 0 时生效，否则走 ReGlass 边缘折射。</summary>
        public GlassRefraction.GlassLensMode LensMode { get; set; } = GlassRefraction.GlassLensMode.Convex;

        /// <summary>
        /// 液态档的<b>透镜边缘压缩指数</b> <c>p</c>（<c>s = 1 ∓ k·dr^p</c>，默认
        /// <see cref="GlassRefraction.DefaultLensExponent"/> 0.22）。
        /// <para>中心放大 <c>1/(1−k)</c> 只由 <see cref="LensStrength"/> 决定、与 <c>p</c> 无关；
        /// <c>p</c> 越小边缘压缩越强、越集中在轮廓附近成<b>一条缝</b>（球体轮廓），
        /// <c>p→1</c> 越接近「边缘逐渐恢复的小山包」。</para>
        /// </summary>
        public float LensExponent { get; set; } = GlassRefraction.DefaultLensExponent;

        /// <summary>
        /// <b>按面板形状的各向异性拉伸</b>（<see cref="GlassRefraction.EllipticalLensDisplacement"/>）：
        /// 面板中心是透镜轴心（不动），离中心越远采样点被拉得越多，<b>长轴比短轴拉得多</b>——
        /// 真实的长透镜反射出来的结果也较长，所以中间不能是平的，要跟着形状走。
        /// 0 = 关（中间完全平，只有边缘折射）。
        /// </summary>
        public float StretchStrength { get; set; } = GlassRefraction.DefaultStretchK;

        /// <summary>
        /// 液态档的菲涅尔高光边强度（ReGlass <c>defaultRefFresnelFactor / 100</c> = 0.20）。
        /// <b>默认 0 = 关</b>（用户要求液态只留纯折射，去掉那圈白色反光边）。
        /// 光从<b>上方偏左</b>来（ReGlass <c>RIM_LIGHT_VEC = normalize(-1, 1)</c>），
        /// 所以上边缘和左右上角最亮 —— 这是「玻璃边缘那圈白线」的来源。
        /// </summary>
        public float RimIntensity { get; set; } = 0f;

        /// <summary>
        /// 菲涅尔<b>光源方向</b>（屏幕像素空间，<b>y 向下</b>，<b>指向光源</b>）。
        /// 默认左上 45°（<see cref="GlassRefraction.DefaultRimLightX"/>/<see cref="GlassRefraction.DefaultRimLightY"/>），
        /// 配合 <see cref="RimPower"/> = 6 让高光只压在<b>左上角</b>：上/左边缘一点、右/底边没有。
        /// 内部会归一化；改它可模拟不同方向的环境光。
        /// </summary>
        public Vector2 RimLight { get; set; } =
            new Vector2(GlassRefraction.DefaultRimLightX, GlassRefraction.DefaultRimLightY);

        /// <summary>
        /// 菲涅尔聚光指数（默认 <see cref="GlassRefraction.DefaultRimPower"/> = 6）：
        /// <c>pow(dot, 6)</c> 把高光死死压在正对光源的角上，其余边快速归零 —— 避免高光铺满一圈。
        /// </summary>
        public float RimPower { get; set; } = GlassRefraction.DefaultRimPower;

        /// <summary>
        /// 菲涅尔光带宽度（像素）。<b>越窄越像反光、越宽越像白描边</b>：
        /// ReGlass 默认 39.71 会铺出一圈 ~11px 的宽亮带（观感像白边），
        /// 默认压到 26 ≈ ~2.4px 的细线，才像玻璃边缘的高光反射。
        /// </summary>
        public float RimRange { get; set; } = GlassRefraction.DefaultRimRange;

        /// <summary>
        /// 菲涅尔硬度。抬高 <c>pow</c> 的常数项、让边缘几像素内饱和成一块（白边来源之一），
        /// 默认压到 0.05 让高光保持「贴着边缘的细渐变」而不是平坦亮带。
        /// </summary>
        public float RimHardness { get; set; } = GlassRefraction.DefaultRimHardness;

        /// <summary>
        /// 菲涅尔高光色（默认冷白，带一点蓝——玻璃边缘反光通常偏冷，纯白显假）。
        /// 只乘在 rim 网格的 RGB 上，alpha 仍由顶点菲涅尔衰减决定。
        /// </summary>
        public Color RimColor { get; set; } = new Color(0.92f, 0.97f, 1.0f, 1f);

        /// <summary>液态档的外阴影强度（本库默认 <see cref="GlassRefraction.DefaultShadowFactor"/> = 0.35）。
        /// ReGlass 原版是 0.208，本库调强。0 = 关。</summary>
        public float ShadowStrength { get; set; } = GlassRefraction.DefaultShadowFactor;

        /// <summary>
        /// 模糊采样间距，单位是 1/8 分辨率像素。默认 1（相邻采样，无重影）。
        /// 观感模糊半径 ≈ 间距 × 2.3 个 1/8 像素（默认约 18 屏幕像素 @1080p）。
        /// </summary>
        public float BlurStepPixels { get; set; } = 1f;

        /// <summary>是否可见（不可见时跳过抓屏、模糊与绘制）。</summary>
        public bool Visible { get; set; } = true;

        /// <summary>
        /// 「画面是静止的」优化（默认 <b>false</b>）：开启后，抓屏与模糊只在
        /// <see cref="MarkSourceDirty"/> 之后重算一次，之后复用结果 —— 适合暂停菜单这类
        /// 世界完全不动的场景，能省掉每帧抓屏 + 高斯。
        ///
        /// <para>**只有调用方确认背景静止时才应开启**：开启期间背景变化不会反映到玻璃上
        /// （HUD/演示页等动态场景必须保持默认 false）。</para>
        /// </summary>
        public bool StaticSource { get; set; }

        /// <summary>
        /// 呈现缩放（以屏幕中心为原点，1 = 原尺寸）。只影响绘制时的投影矩阵，
        /// 不重算抓屏/高斯 —— 入场缩放动画可以每帧改它而几乎没有成本。
        ///
        /// <para>注意：它会把**模糊图本身**一起放大，缩放期间模糊纹路会被拉伸。若希望
        /// 「模糊按最大尺寸算一次、只改可见区域」，请改用 <see cref="RectScale"/>。</para>
        /// </summary>
        public float PresentScale { get; set; } = 1f;

        /// <summary>
        /// 面板矩形的整体缩放（以**屏幕中心**为原点，1 = 原尺寸）。与 <see cref="PresentScale"/>
        /// 的区别：它只改网格覆盖的区域，模糊图仍按 1:1 采样 ——
        /// 也就是「模糊按最大尺寸算一次，再用蒙版按面板大小裁剪可见区域」。
        /// 入场/退场动画应该用这个，而不是放大模糊图。
        /// </summary>
        public float RectScale { get; set; } = 1f;

        /// <summary>整体平移（屏幕像素，y 向下为正）。用于「从上方滑入」之类的入场动画：
        /// 网格位置在缩放之后、绘制之前整体偏移，与 <c>WebGuiView.PresentOnGui</c> 的
        /// <c>offsetY</c> 使用同一个值即可保证磨砂和 UI 不错位。默认零（无平移）。</summary>
        public Vector2 PresentOffset { get; set; } = Vector2.zero;

        /// <summary>呈现不透明度（入场/退场淡入淡出；只改材质颜色，不重算高斯）。</summary>
        public float PresentAlpha { get; set; } = 1f;

        /// <summary>是否可用（shader 缺失时会被禁用）。</summary>
        public bool IsAvailable => _material != null;

        // ------------------------------------------------------------------ 生命周期

        /// <summary>创建网格与材质，并登记需要玻璃背景的元素 id。</summary>
        public void Attach(IEnumerable<string> elementIds)
        {
            Dispose();

            // 与 GUI.DrawTexture 使用同一套 UI shader（直通 alpha）；Sprites/Default 是预乘混合。
            var ui = Shader.Find("UI/Default");
            if (ui == null) ui = Shader.Find("Sprites/Default");
            if (ui == null)
            {
                // 发布包可能裁掉了这两个内置 shader：优雅降级而不是让调用方在 Awake 里崩溃。
                Debug.LogError("[CuRmlGUI] GPU glass disabled: neither 'UI/Default' nor " +
                               "'Sprites/Default' is available (shader stripped?).");
                return;
            }

            _material = new Material(ui) { hideFlags = HideFlags.HideAndDontSave };

            // 模糊用的 blit 材质：同一个 shader，靠 _Color.a 控制「复制 / 50% 混合」。
            _blitMat = new Material(ui) { hideFlags = HideFlags.HideAndDontSave };

            // 液态档的菲涅尔高光边：纯白 1×1 纹理 + 顶点色 alpha 画一圈渐变亮边。
            // 不需要自定义 shader —— UI/Default 的 straight-alpha 混合正好能当「叠光」用。
            _white = new Texture2D(1, 1, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
            _white.SetPixel(0, 0, Color.white);
            _white.Apply();
            _rimMat = new Material(ui) { hideFlags = HideFlags.HideAndDontSave };
            _rimMat.mainTexture = _white;

            // 液态档的外阴影：纯黑 1×1 纹理 + 顶点色 alpha 画一圈柔和暗影（正常混合下
            // 黑×alpha 就是把背景按 (1-alpha) 压暗，正好当「叠暗」用）。
            _black = new Texture2D(1, 1, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
            _black.SetPixel(0, 0, Color.black);
            _black.Apply();
            _shadowMat = new Material(ui) { hideFlags = HideFlags.HideAndDontSave };
            _shadowMat.mainTexture = _black;

            if (elementIds != null)
            {
                foreach (string id in elementIds)
                {
                    if (string.IsNullOrEmpty(id)) continue;
                    _panels.Add(new Panel
                    {
                        Id = id,
                        Mesh = NewMesh(),
                        MeshG = NewMesh(),
                        RimMesh = NewMesh(),
                        ShadowMesh = NewMesh(),
                    });
                }
            }

            TryLoadDispersionMaterial();
        }

        /// <summary>
        /// 从插件目录 <c>assets/shaders/curaglglass</c> 加载预编译的液态玻璃色散 shader。
        /// 游戏运行时 <c>Shader.CreateShader</c> 不可用，只能加载 Unity 编辑器编译的 AssetBundle。
        /// 失败时保持 <see cref="_dispMaterial"/> 为 null（Draw 回退 <see cref="_material"/>，无色散）。
        /// </summary>
        private void TryLoadDispersionMaterial()
        {
            try
            {
                string dir = Path.GetDirectoryName(typeof(GpuGlassLayer).Assembly.Location);
                if (string.IsNullOrEmpty(dir)) return;
                string bundlePath = Path.Combine(dir, "assets", "shaders", "curaglglass");
                if (!File.Exists(bundlePath))
                {
                    Debug.LogWarning("[CuRmlGUI] dispersion bundle not found: " + bundlePath +
                                     " (liquid glass will have no chromatic dispersion)");
                    return;
                }

                _dispBundle = AssetBundle.LoadFromFile(bundlePath);
                if (_dispBundle == null)
                {
                    Debug.LogWarning("[CuRmlGUI] dispersion bundle failed to load: " + bundlePath);
                    return;
                }

                // AssetBundle 的资产名是「小写的工程相对路径 + 扩展名」：实测 bundle 里是
                // assets/curmlgui/shaders/liquiddispersion.shader。不区分大小写按文件名扫描，
                // 直接用找到的实际资产名加载（此前按内部名 CuRmlGUI/LiquidDispersion 取必为 null）。
                string shaderName = null;
                Shader shader = null;
                foreach (string n in _dispBundle.GetAllAssetNames())
                {
                    if (n.IndexOf("LiquidDispersion", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        shaderName = n;
                        shader = _dispBundle.LoadAsset<Shader>(n);
                        break;
                    }
                }
                if (shader == null)
                {
                    Debug.LogWarning("[CuRmlGUI] dispersion shader not found in bundle: " + bundlePath +
                                     " (asset names: " + string.Join(", ", _dispBundle.GetAllAssetNames()) + ")");
                    return;
                }

                _dispMaterial = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
                Debug.Log("[CuRmlGUI] liquid dispersion shader loaded: " + shader.name + " (asset " + shaderName + ")");
            }
            catch (Exception e)
            {
                Debug.LogWarning("[CuRmlGUI] TryLoadDispersionMaterial: " + e.Message);
            }
        }

        private static Mesh NewMesh() => new Mesh { hideFlags = HideFlags.HideAndDontSave };

        public void Dispose()
        {
            ReleaseTargets();

            if (_material != null)
            {
                UnityEngine.Object.Destroy(_material);
                _material = null;
            }
            if (_blitMat != null)
            {
                UnityEngine.Object.Destroy(_blitMat);
                _blitMat = null;
            }
            if (_rimMat != null)
            {
                UnityEngine.Object.Destroy(_rimMat);
                _rimMat = null;
            }
            if (_shadowMat != null)
            {
                UnityEngine.Object.Destroy(_shadowMat);
                _shadowMat = null;
            }
            if (_dispMaterial != null)
            {
                UnityEngine.Object.Destroy(_dispMaterial);
                _dispMaterial = null;
            }
            if (_dispBundle != null)
            {
                _dispBundle.Unload(true);
                _dispBundle = null;
            }
            if (_white != null)
            {
                UnityEngine.Object.Destroy(_white);
                _white = null;
            }
            if (_black != null)
            {
                UnityEngine.Object.Destroy(_black);
                _black = null;
            }

            foreach (var p in _panels)
            {
                if (p.Mesh != null) UnityEngine.Object.Destroy(p.Mesh);
                if (p.MeshG != null) UnityEngine.Object.Destroy(p.MeshG);
                if (p.RimMesh != null) UnityEngine.Object.Destroy(p.RimMesh);
                if (p.ShadowMesh != null) UnityEngine.Object.Destroy(p.ShadowMesh);
            }
            _panels.Clear();
        }

        // ------------------------------------------------------------------ 每帧

        /// <summary>每帧把玻璃面板对齐到 UI 元素矩形（矩形或相关参数变化时才重建网格）。</summary>
        /// <param name="source">元素矩形解析器。</param>
        /// <param name="scaleX">视图像素 → 屏幕像素的横向比例。</param>
        /// <param name="scaleY">视图像素 → 屏幕像素的纵向比例。</param>
        public bool FastMode { get; set; }

        public void SetElementTransform(string id, float scale, float translateX, float translateY)
        {
            if (string.IsNullOrEmpty(id)) return;
            if (scale <= 0f) scale = 0.001f;
            _animScales[id] = scale;
            _animTranslates[id] = new Vector2(translateX, translateY);
        }

        public void ClearElementTransforms()
        {
            _animScales.Clear();
            _animTranslates.Clear();
        }

        /// <summary>诊断用：把当前每个磨砂网格的屏幕矩形拼成一行日志。</summary>
        public string DescribeRects()
        {
            var sb = new System.Text.StringBuilder();
            foreach (var p in _panels)
            {
                if (!p.Built) continue;
                if (sb.Length > 0) sb.Append(" | ");
                sb.Append(p.Id + "=(" + p.Rect.x.ToString("0.0") + "," + p.Rect.y.ToString("0.0")
                          + "," + p.Rect.width.ToString("0.0") + "x" + p.Rect.height.ToString("0.0") + ")");
            }
            return sb.ToString();
        }

        private readonly Dictionary<string, float> _animScales = new Dictionary<string, float>();
        private readonly Dictionary<string, Vector2> _animTranslates = new Dictionary<string, Vector2>();

        /// <summary>诊断节流：玻璃 rect 明显偏大时的最近日志时间。</summary>
        private float _lastBigLog = -10f;

        public void UpdateLayout(IGlassRectSource source, float scaleX, float scaleY)
        {
            if (!Visible || source == null || !IsAvailable) return;
            if (scaleX <= 0f) scaleX = 1f;
            if (scaleY <= 0f) scaleY = 1f;

            int sw = Screen.width, sh = Screen.height;

            foreach (var p in _panels)
            {
                // 元素被隐藏（IsVisible=false / display:none / 被祖先 overflow 裁成空盒）或
                // 文档重载后不存在时，TryGetElementRect 返回 0 矩形（native wg_get_element_box
                // 对这些情况返回 0）。此时必须清 p.Built，否则 Draw() 继续画上一次的旧玻璃
                // （屏幕上留一块冻结在旧位置的模糊矩形，且不会自己消失）。
                if (!source.TryGetElementRect(p.Id, out Rect r))
                {
                    if (p.Built) p.Built = false;
                    continue;
                }

                var rect = new Rect(r.x * scaleX, r.y * scaleY, r.width * scaleX, r.height * scaleY);

                // 诊断（节流）：玻璃 rect 明显偏大时打印一次，便于确认相机移动时玻璃盒是否失控。
                if (rect.width > 400f || rect.height > 400f)
                {
                    float now = Time.unscaledTime;
                    if (now - _lastBigLog > 1f)
                    {
                        _lastBigLog = now;
                        Debug.Log("[CuRmlGUI] glass bigrect id=" + p.Id + " box=(" + r.x + "," + r.y + "," + r.width + "," + r.height
                            + ") rect=(" + rect.x + "," + rect.y + "," + rect.width + "," + rect.height
                            + ") scale=(" + scaleX + "," + scaleY + ") view=(" + sw + "x" + sh + ")");
                    }
                }

                // 防御消费端误读「垃圾巨盒」：wg_get_element_box 忠实返回写入值（不裁剪到视口），
                // 若消费端把超屏原生矩形写进 DOM，元素盒变巨 → 玻璃（折射网格 + CSS 背景/阴影）
                // 一起铺满整屏。这里以视口为界：超屏矩形清 Built 并跳过，不把巨玻璃画上屏。
                // DocRect 已在上游挡住，这里是通用防线（其它消费端同样误读巨盒时兜底）。
                if (rect.width > sw + 0.5f || rect.height > sh + 0.5f)
                {
                    if (p.Built) p.Built = false;
                    continue;
                }

                if (_animScales.TryGetValue(p.Id, out float animScale))
                {
                    float cx = rect.x + rect.width * 0.5f, cy = rect.y + rect.height * 0.5f;
                    float w = rect.width * animScale, h = rect.height * animScale;
                    Vector2 t = _animTranslates.TryGetValue(p.Id, out var tv) ? tv : Vector2.zero;
                    rect = new Rect(cx - w * 0.5f + t.x, cy - h * 0.5f + t.y, w, h);
                }

                // 以**屏幕中心**整体缩放：模糊图保持 1:1 采样，只是可见区域跟着面板走。
                float rs = RectScale;
                int radius = CornerRadius;
                float refraction = RefractionPixels;
                if (Mathf.Abs(rs - 1f) > 0.0005f)
                {
                    float scx = sw * 0.5f, scy = sh * 0.5f;
                    rect = new Rect(scx + (rect.x - scx) * rs, scy + (rect.y - scy) * rs,
                                    rect.width * rs, rect.height * rs);
                    radius = Mathf.Max(0, Mathf.RoundToInt(CornerRadius * rs));
                    refraction = RefractionPixels;
                }

                if (rect.width <= 0f || rect.height <= 0f) continue;

                // 入场滑动：在缩放之后整体平移（屏幕像素）。
                rect.x += PresentOffset.x;
                rect.y += PresentOffset.y;

                bool liquid = Mode == GlassMode.Liquid;

                // 液态档：圆角取胶囊形（min(宽,高)/2，ReGlass 的做法）；厚度默认 13.15px 固定
                // （RefractionThickness 的默认值，ResolveThickness 只对显式 0 走短边自动）。
                if (liquid && CapsuleRadius)
                    radius = Mathf.Max(1, Mathf.RoundToInt(Mathf.Min(rect.width, rect.height) * 0.5f));
                float thickness = liquid
                    ? GlassMeshBuilder.ResolveThickness(rect.width, rect.height, RefractionThickness)
                    : 0f;
                float index = liquid ? Mathf.Max(1.0001f, RefractionIndex) : 0f;
                float strength = liquid ? Mathf.Max(0f, RefractionStrength) : 0f;
                float rim = liquid ? Mathf.Clamp01(RimIntensity) : 0f;
                float disp = liquid ? Mathf.Max(0f, RefractionDispersion) : 0f;
                float shadow = liquid ? Mathf.Clamp01(ShadowStrength) : 0f;
                float lensK = liquid ? Mathf.Max(0f, LensStrength) : 0f;
                GlassRefraction.GlassLensMode lensMode = liquid ? LensMode : GlassRefraction.GlassLensMode.Convex;
                float lensExp = liquid ? Mathf.Max(0.001f, LensExponent) : GlassRefraction.DefaultLensExponent;
                float stretch = liquid ? Mathf.Max(0f, StretchStrength) : 0f;

                if (p.Matches(rect, sw, sh, radius, refraction, Mode, thickness, index, strength,
                              rim, disp, shadow, lensK, lensMode, lensExp, stretch))
                    continue;

                if (liquid)
                {
                    // ReGlass 的 strength 是固定的 0.08 常数，位移在 ReGlassDisplacement 里
                    // 乘屏幕高转成像素 —— 这里直接传原始值，不要预先乘 sh。
                    // lensK > 0 时改用径向透镜（凸/凹，中心成像、边缘无缝）。
                    GlassMeshBuilder.BuildLiquid(_scratch, rect.x, rect.y, rect.width, rect.height,
                        radius, thickness, index, sw, sh,
                        dispersion: disp, fresnelFactor: rim, strength: strength,
                        lensK: lensK, lensMode: lensMode, lensExponent: lensExp,
                        stretchK: stretch);

                    // 折射网格：三通道各按自己的色散 UV 采样（中性 / R / B）。
                    // 色散 shader（Unity 预编译 bundle）在 Draw 里把 R/G/B 分开采样 → 边缘彩边；
                    // bundle 缺失时回退中性通道（无色散）。
                    // GlassMeshBuilder 始终计算 R/B 两套 UV（同时供离线回归验证 ReGlass 色散数学）。
                    ApplyLiquidMesh(p.MeshG, _scratch);

                    GlassMeshBuilder.BuildRim(_scratch, rect.x, rect.y, rect.width, rect.height,
                        radius, rim, sw, sh,
                        RimRange, RimHardness,
                        RimLight.x, RimLight.y, RimPower);
                    ApplyMesh(p.RimMesh, _scratch, _scratch.Uvs);

                    GlassMeshBuilder.BuildShadow(_scratch, rect.x, rect.y, rect.width, rect.height,
                        radius, GlassRefraction.DefaultShadowExpand, shadow,
                        GlassRefraction.DefaultShadowOffsetY, sw, sh);
                    ApplyMesh(p.ShadowMesh, _scratch, _scratch.Uvs);
                }
                else
                {
                    BuildRoundedMesh(p.Mesh, rect, radius, refraction);
                    p.MeshG.Clear();
                    p.RimMesh.Clear();
                    p.ShadowMesh.Clear();
                }

                p.Rect = rect;
                p.ScreenW = sw;
                p.ScreenH = sh;
                p.Radius = radius;
                p.Refraction = refraction;
                p.Mode = Mode;
                p.Thickness = thickness;
                p.Index = index;
                p.Strength = strength;
                p.Rim = rim;
                p.Disp = disp;
                p.Shadow = shadow;
                p.LensK = lensK;
                p.LensMode = lensMode;
                p.LensExponent = lensExp;
                p.Stretch = stretch;
                p.Built = true;
            }
        }

        /// <summary>
        /// 在 OnGUI Repaint、绘制自己的 UI **之前**调用：GPU 抓屏。
        /// 调用前必须先以 <c>alpha = 0</c> 画一次 UI，让画面合帧成「不含我们 UI」的最终屏幕。
        /// </summary>
        public Texture SourceTexture { get; set; }

        public UnityEngine.UI.RawImage BackdropImage { get; set; }

        public void Capture()
        {
            if (!Visible) return;

            EnsureTargets();
            int w = Mathf.Max(1, Screen.width), h = Mathf.Max(1, Screen.height);
            if (_w != w || _h != h)
            {
                MarkSourceDirty();
                EnsureTargets();
            }

            // 静止源优化：只有调用方显式打开 StaticSource 时，才允许「抓一次就不再抓」。
            // 默认每帧都抓 —— 库不能假设调用方的背景是静止的（HUD/演示页/其它模组）。
            if (StaticSource && _captured && !_sourceDirty) return;

            // Graphics.Blit / ScreenCapture 都会把「当前激活的 RenderTexture」改到目标 RT，
            // 而且不会自动还原。这里是在 OnGUI 里被调用的：一旦不还原，同一个 OnGUI
            // 之后画的玻璃网格、以及 PresentOnGui 末尾那张 UI 纹理，全部会画进这张 RT
            // 而不是后备缓冲 —— 屏幕上的表现就是「整个视图（连文字）一个像素都没有」。
            // 磨砂档之所以没这个毛病，是它在 Update 的 Blur() 里自己做了保存/还原。
            RenderTexture prevActive = RenderTexture.active;
            try
            {
                if (SourceTexture != null)
                {
                    Graphics.Blit(SourceTexture, _screen);
                }
                else
                {
                    ScreenCapture.CaptureScreenshotIntoRenderTexture(_screen);
                }
                _captured = true;

                // 液态档的「抓屏 → _glass」**不能在这里做**：
                // ScreenCapture.CaptureScreenshotIntoRenderTexture 是帧末才把画面填进 _screen 的，
                // 同一次 OnGUI 里紧接着 Blit 拿到的是一张还没填充的空 RT —— 液态玻璃就会采样到
                // 纯黑，屏幕上表现为「一坨黑 + 一圈白边」，完全没有折射。
                // 真正的拷贝放到下一帧的 Blur() 里（那时 _screen 已经有内容了），
                // 代价是 1 帧延迟，与磨砂档一致。
            }
            finally
            {
                RenderTexture.active = prevActive;
            }
        }

        /// <summary>
        /// 来源变了：下一次 <see cref="Capture"/> 必须重新抓屏，并且重算模糊。
        ///
        /// <para>这里必须同时把 <c>_captured</c> 置 false。否则一帧内的顺序会出错：
        /// <c>Update</c> 里的 <see cref="Blur"/> 先于 <c>OnGUI</c> 里的 <see cref="Capture"/> 执行，
        /// Blur 会拿**旧的** _screen 算完并把脏标记清掉，随后 Capture 判定「不脏」直接跳过 ——
        /// 磨砂就会永远停在上一次抓到的画面上（暂停菜单第二次打开时背景不变，就是这个 bug）。</para>
        /// </summary>
        public void MarkSourceDirty()
        {
            _sourceDirty = true;
            _captured = false;
            _ready = false;
        }

        private bool _sourceDirty = true;

        /// <summary>
        /// 在 Update 中调用（不要在 OnGUI 里）：GPU 降采样 + 密集 8 tap 可分离模糊 + 逐级上采样。
        /// <para>液态档直接跳过 —— 它不模糊，采样源由 <see cref="Capture"/> 当帧直通。</para>
        /// </summary>
        public void Blur()
        {
            // 液态档：不做模糊，但**必须**在这里（Update、即抓屏完成的下一帧）把 _screen
            // 拷进 _glass。抓屏是帧末填充的，同帧拷贝只能拿到黑图（见 Capture 的注释）。
            if (Mode == GlassMode.Liquid)
            {
                if (!Visible || !_captured || _glass == null) return;
                if (StaticSource && _ready && !_sourceDirty) return;

                EnsureTargets();
                RenderTexture prevLiquid = RenderTexture.active;
                try
                {
                    Graphics.Blit(_screen, _glass);
                    _ready = true;
                    _sourceDirty = false;
                }
                finally
                {
                    RenderTexture.active = prevLiquid;
                }
                return;
            }

            // 还没有抓屏时模糊的是未初始化的 RT：跳过，等第一次 Capture 之后再做。
            if (!Visible || _blitMat == null || !_captured) return;

            // 同上：只有 StaticSource 才复用上一次的模糊结果。
            if (StaticSource && _ready && !_sourceDirty) return;

            EnsureTargets();

            var prev = RenderTexture.active;
            try
            {
                if (FastMode)
                {
                    if (++_fastTick % 2 == 0) return;
                    Graphics.Blit(_screen, _eighth);
                }
                else
                {
                    Graphics.Blit(_screen, _half);
                    Graphics.Blit(_half, _quarter);
                    Graphics.Blit(_quarter, _eighth);
                }

                // 水平 8 tap → _h8；垂直 8 tap → _v8。
                BlurAxis(_eighth, _h8, true);
                BlurAxis(_h8, _v8, false);

                // 逐级双线性放大（每级 2×，避免一次性 8× 放大的棱角）。
                if (FastMode)
                {
                    Graphics.Blit(_v8, _glass);
                }
                else
                {
                    Graphics.Blit(_v8, _quarter);
                    Graphics.Blit(_quarter, _half);
                    Graphics.Blit(_half, _glass);
                }
                _ready = true;
                _sourceDirty = false;
            }
            finally
            {
                RenderTexture.active = prev;
            }
        }

        /// <summary>在 OnGUI 里、抓屏之后、UI 纹理之前调用：以像素坐标画圆角玻璃网格。</summary>
        public void Draw()
        {
            // 首次模糊完成之前 _glass 尚无有效内容，跳过以免显示一帧未初始化的 RT。
            if (!Visible || !IsAvailable || !_ready || _glass == null) return;

            // 低层 Canvas 模式：把模糊结果交给 RawImage，由 UGUI 在游戏 UI 之下绘制，
            // 这样只有世界被模糊，游戏/其它模组的 UI 仍然是清晰的。
            if (BackdropImage != null)
            {
                BackdropImage.texture = _glass;
                return;
            }

            _material.SetTexture("_MainTex", _glass);
            _material.SetColor("_Color", new Color(1f, 1f, 1f, Mathf.Clamp01(PresentAlpha)));

            // 色散材质同样要绑背景纹理：它是独立的 Material，_MainTex 不设的话 frag 里
            // tex2D(_MainTex, uv) 采样到的是 Unity 的默认白纹理 → 整个面板**纯白**。
            if (_dispMaterial != null)
            {
                _dispMaterial.SetTexture("_MainTex", _glass);
                _dispMaterial.SetColor("_Color", new Color(1f, 1f, 1f, Mathf.Clamp01(PresentAlpha)));
            }

            float s = PresentScale;
            if (s <= 0.001f) return;

            bool liquid = Mode == GlassMode.Liquid;
            bool prevSrgb = GL.sRGBWrite;
            GL.PushMatrix();
            try
            {
                // 网格是自定义 GL 绘制，不会像 GUI.DrawTexture 那样自动处理 sRGB 写入。
                // Linear 色彩空间下必须显式打开，否则线性值直接写进 sRGB 后备缓冲 → 整体变暗。
                GL.sRGBWrite = true;
                float sw = Screen.width, sh = Screen.height;
                if (Mathf.Abs(s - 1f) > 0.0005f)
                {
                    // 以屏幕中心缩放。注意：把投影矩形**缩小** 1/s 倍，内容才会放大 s 倍
                    // （投影范围越小 → 同一像素占的屏幕越大）。之前写成乘 s，方向是反的。
                    float hw = sw * 0.5f / s, hh = sh * 0.5f / s;
                    GL.LoadPixelMatrix(sw * 0.5f - hw, sw * 0.5f + hw, sh * 0.5f + hh, sh * 0.5f - hh);
                }
                else
                {
                    GL.LoadPixelMatrix(0, sw, sh, 0);
                }

                if (!liquid)
                {
                    // 磨砂档：一张圆角网格采样模糊图。
                    _material.SetPass(0);
                    foreach (var p in _panels)
                    {
                        if (p.Built) Graphics.DrawMeshNow(p.Mesh, Matrix4x4.identity);
                    }
                }
                else
                {
                    // 液态档：外阴影（黑色叠暗）→ 单趟中性折射（全彩采样，画透镜）→ 菲涅尔高光边。
                    // 色散是 ReGlass 的功能，但三通道色散需要自定义 shader 三次采样 ——
                    // 内置 UI/Default 的 SrcAlpha 混合按整个 RGB 加权，三趟会互相覆盖成纯蓝，
                    // 所以这里只画中性通道（折射正确，边缘没有彩边）。
                    float pa = Mathf.Clamp01(PresentAlpha);

                    if (AnyShadow())
                    {
                        _shadowMat.SetColor("_Color", new Color(0f, 0f, 0f, pa));
                        _shadowMat.SetPass(0);
                        foreach (var p in _panels)
                            if (p.Built && p.Shadow > 0.001f)
                                Graphics.DrawMeshNow(p.ShadowMesh, Matrix4x4.identity);
                    }

                    // 主折射层：色散材质可用则三通道分离采样（边缘彩边），否则回退中性全彩。
                    Material disp = _dispMaterial ?? _material;
                    disp.SetColor("_Color", new Color(1f, 1f, 1f, pa));
                    disp.SetPass(0);
                    foreach (var p in _panels)
                        if (p.Built) Graphics.DrawMeshNow(p.MeshG, Matrix4x4.identity);

                    if (AnyRim())
                    {
                        _rimMat.SetColor("_Color", new Color(RimColor.r, RimColor.g, RimColor.b, pa));
                        _rimMat.SetPass(0);
                        foreach (var p in _panels)
                            if (p.Built && p.Rim > 0.001f)
                                Graphics.DrawMeshNow(p.RimMesh, Matrix4x4.identity);
                    }
                }
            }
            finally
            {
                GL.PopMatrix();
                GL.sRGBWrite = prevSrgb;
            }

            // 局部函数：是否有任何面板需要这一层（避免空层白跑 SetPass）。
            bool AnyShadow()
            {
                foreach (var p in _panels)
                    if (p.Built && p.Shadow > 0.001f) return true;
                return false;
            }
            bool AnyRim()
            {
                foreach (var p in _panels)
                    if (p.Built && p.Rim > 0.001f) return true;
                return false;
            }
        }


        /// <summary>诊断：抓屏/模糊后各 RT 的平均亮度（0~1）。全 0 = 抓到了黑图。</summary>
        public string DescribeSource()
        {
            if (_screen == null || _glass == null) return "rt=null";
            return "screen rgb=" + Avg(_screen) + " glass rgb=" + Avg(_glass) + " ready=" + _ready + " captured=" + _captured + " dirty=" + _sourceDirty;
        }

        private static string Avg(RenderTexture rt)
        {
            var prev = RenderTexture.active;
            try
            {
                RenderTexture.active = rt;
                var tex = new Texture2D(8, 8, TextureFormat.RGBA32, false, false);
                tex.ReadPixels(new Rect(0, 0, 8, 8), 0, 0);
                tex.Apply();
                var px = tex.GetPixels32();
                float r = 0, g = 0, b = 0;
                for (int i = 0; i < px.Length; i++) { r += px[i].r; g += px[i].g; b += px[i].b; }
                int n = px.Length * 255;
                UnityEngine.Object.Destroy(tex);
                return (r / n).ToString("0.000") + "/" + (g / n).ToString("0.000") + "/" + (b / n).ToString("0.000");
            }
            finally { RenderTexture.active = prev; }
        }

        // ------------------------------------------------------------------ 模糊

        /// <summary>在 1/8 图上做一次可分离方向上的密集 8 tap 平均。</summary>
        private void BlurAxis(RenderTexture src, RenderTexture dst, bool horizontal)
        {
            float step = BlurStepPixels / Mathf.Max(1, horizontal ? src.width : src.height);

            for (int i = 0; i < TapCount; i++)
            {
                float o = (i - (TapCount - 1) * 0.5f) * step;
                var off = horizontal ? new Vector2(o, 0f) : new Vector2(0f, o);
                Graphics.Blit(src, _taps8[i], new Vector2(1f, 1f), off);
            }

            // 归约树：8 → 4 → 2 → 1，等权平均，alpha 始终为 1。
            for (int i = 0; i < 4; i++) Average(_taps8[2 * i], _taps8[2 * i + 1], _red4[i]);
            for (int i = 0; i < 2; i++) Average(_red4[2 * i], _red4[2 * i + 1], _red2[i]);
            Average(_red2[0], _red2[1], dst);
        }

        /// <summary>dst = (a + b) / 2。先精确复制 a（alpha 1），再 50% 混合 b。</summary>
        private void Average(RenderTexture a, RenderTexture b, RenderTexture dst)
        {
            Graphics.Blit(a, dst);
            _blitMat.SetColor("_Color", new Color(1f, 1f, 1f, 0.5f));
            Graphics.Blit(b, dst, _blitMat);
        }

        // ------------------------------------------------------------------ RT / 网格

        private void EnsureTargets()
        {
            int w = Mathf.Max(1, Screen.width);
            int h = Mathf.Max(1, Screen.height);
            if (_screen != null && _w == w && _h == h) return;

            ReleaseTargets();
            _w = w;
            _h = h;
            _captured = false;
            _ready = false;

            int ew = Mathf.Max(1, w / 8);
            int eh = Mathf.Max(1, h / 8);

            _screen = CreateRt(w, h);
            _half = CreateRt(Mathf.Max(1, w / 2), Mathf.Max(1, h / 2));
            _quarter = CreateRt(Mathf.Max(1, w / 4), Mathf.Max(1, h / 4));
            _eighth = CreateRt(ew, eh);
            _glass = CreateRt(w, h);

            _h8 = CreateRt(ew, eh);
            _v8 = CreateRt(ew, eh);

            _taps8 = new RenderTexture[TapCount];
            for (int i = 0; i < TapCount; i++) _taps8[i] = CreateRt(ew, eh);

            _red4 = new RenderTexture[4];
            for (int i = 0; i < 4; i++) _red4[i] = CreateRt(ew, eh);

            _red2 = new RenderTexture[2];
            for (int i = 0; i < 2; i++) _red2[i] = CreateRt(ew, eh);
        }

        private static RenderTexture CreateRt(int w, int h)
        {
            var rt = new RenderTexture(w, h, 0, RenderTextureFormat.ARGB32);
            rt.Create();
            // 必须在 Create() 之后设置；Create 之前设置可能被重置为 Point（→ 硬像素块）。
            rt.filterMode = FilterMode.Bilinear;
            rt.wrapMode = TextureWrapMode.Clamp;
            return rt;
        }

        private static void BuildRoundedMesh(Mesh mesh, Rect rect, int radius, float refraction)
        {
            int seg = 14;
            float r = Mathf.Min(radius, Mathf.Min(rect.width, rect.height) * 0.5f);
            float sw = Screen.width, sh = Screen.height;

            var verts = new List<Vector3>(4 * (seg + 1) + 1);
            var uvs = new List<Vector2>(verts.Capacity);
            var colors = new List<Color32>(verts.Capacity);
            var tris = new List<int>(4 * seg * 3);

            verts.Add(new Vector3(rect.center.x, rect.center.y, 0f));
            uvs.Add(new Vector2(rect.center.x / sw, rect.center.y / sh));
            colors.Add(new Color32(255, 255, 255, 255));

            float[] startAngle = { 180f, 270f, 0f, 90f };
            Vector2[] centers =
            {
                new Vector2(rect.x + r, rect.y + r),
                new Vector2(rect.xMax - r, rect.y + r),
                new Vector2(rect.xMax - r, rect.yMax - r),
                new Vector2(rect.x + r, rect.yMax - r),
            };

            int first = 1;
            for (int c = 0; c < 4; c++)
            {
                for (int i = 0; i <= seg; i++)
                {
                    float a = (startAngle[c] + 90f * i / seg) * Mathf.Deg2Rad;
                    float nx = Mathf.Cos(a), ny = Mathf.Sin(a);
                    float px = centers[c].x + nx * r;
                    float py = centers[c].y + ny * r;

                    verts.Add(new Vector3(px, py, 0f));

                    float rx = px + nx * refraction;
                    float ry = py + ny * refraction;
                    uvs.Add(new Vector2(rx / sw, ry / sh));
                    colors.Add(new Color32(255, 255, 255, 255));
                }
            }

            int perimeter = 4 * (seg + 1);
            for (int i = 0; i < perimeter; i++)
            {
                int a = first + i;
                int b = first + ((i + 1) % perimeter);
                tris.Add(0);
                tris.Add(a);
                tris.Add(b);
            }

            mesh.Clear();
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetColors(colors);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
        }

        // ------------------------------------------------------------------ 液态玻璃网格

        // 几何本身在 GlassMeshBuilder —— 它不依赖 Unity，所以离线测试可以把**同一份网格**
        // 软件光栅化后逐像素检查（折射场是不是真的画出来了）。这里只做「拷进 Unity 网格」。

        private readonly GlassMesh _scratch = new GlassMesh();
        private readonly List<Vector3> _glVerts = new List<Vector3>();
        private readonly List<Vector2> _glUvs = new List<Vector2>();
        private readonly List<Color32> _glColors = new List<Color32>();

        /// <summary>把纯数据网格拷进 Unity 网格（顶点 / 指定 UV 列表 / 顶点色 / 索引）。
        /// <paramref name="uvs"/> 可以是 <see cref="GlassMesh.Uvs"/>（G/中性）或
        /// <see cref="GlassMesh.RedUvs"/> / <see cref="GlassMesh.BlueUvs"/>（色散 R/B）。</summary>
        private void ApplyMesh(Mesh mesh, GlassMesh data, List<float> uvs)
        {
            int n = data.VertexCount;

            _glVerts.Clear();
            _glUvs.Clear();
            _glColors.Clear();

            for (int i = 0; i < n; i++)
            {
                _glVerts.Add(new Vector3(data.Positions[2 * i], data.Positions[2 * i + 1], 0f));
                _glUvs.Add(new Vector2(uvs[2 * i], uvs[2 * i + 1]));
                _glColors.Add(new Color32(255, 255, 255, data.Alphas[i]));
            }

            mesh.Clear();
            if (n == 0) return;

            mesh.SetVertices(_glVerts);
            mesh.SetUVs(0, _glUvs);
            mesh.SetColors(_glColors);
            mesh.SetTriangles(data.Indices, 0);
            mesh.RecalculateBounds();
        }

        // 色散网格的第二/三组 UV（R / B 通道采样坐标），只给液态档 MeshG 用。
        private readonly List<Vector2> _glUvsR = new List<Vector2>();
        private readonly List<Vector2> _glUvsB = new List<Vector2>();

        /// <summary>
        /// 把液态折射网格拷进 Unity 网格，并附上<b>三套采样 UV</b>：
        /// TEXCOORD0 = 中性（绿）、TEXCOORD1 = 红、TEXCOORD2 = 蓝。
        /// 色散 shader 在片段里按通道各采一次（R 用 uvR、G 用 uv0、B 用 uvB）→ 边缘彩边。
        /// </summary>
        private void ApplyLiquidMesh(Mesh mesh, GlassMesh data)
        {
            int n = data.VertexCount;

            _glVerts.Clear();
            _glUvs.Clear();
            _glUvsR.Clear();
            _glUvsB.Clear();
            _glColors.Clear();

            for (int i = 0; i < n; i++)
            {
                _glVerts.Add(new Vector3(data.Positions[2 * i], data.Positions[2 * i + 1], 0f));
                _glUvs.Add(new Vector2(data.Uvs[2 * i], data.Uvs[2 * i + 1]));
                _glUvsR.Add(new Vector2(data.RedUvs[2 * i], data.RedUvs[2 * i + 1]));
                _glUvsB.Add(new Vector2(data.BlueUvs[2 * i], data.BlueUvs[2 * i + 1]));
                _glColors.Add(new Color32(255, 255, 255, data.Alphas[i]));
            }

            mesh.Clear();
            if (n == 0) return;

            mesh.SetVertices(_glVerts);
            mesh.SetUVs(0, _glUvs);
            mesh.SetUVs(1, _glUvsR);
            mesh.SetUVs(2, _glUvsB);
            mesh.SetColors(_glColors);
            mesh.SetTriangles(data.Indices, 0);
            mesh.RecalculateBounds();
        }

        /// <summary>诊断：把抓屏源 / 模糊结果导出成 PNG（缩小到 480×270），用来判断抓到的到底是什么。</summary>
        public void DumpSource(string pathPrefix)
        {
            DumpRt(_screen, pathPrefix + "-screen.png");
            DumpRt(_glass, pathPrefix + "-glass.png");
        }

        private static void DumpRt(RenderTexture src, string path)
        {
            if (src == null) return;
            RenderTexture prev = RenderTexture.active;
            RenderTexture small = null;
            Texture2D tex = null;
            try
            {
                small = RenderTexture.GetTemporary(480, 270, 0, RenderTextureFormat.ARGB32);
                Graphics.Blit(src, small);
                RenderTexture.active = small;
                tex = new Texture2D(480, 270, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, 480, 270), 0, 0);
                tex.Apply();
                var png = tex.EncodeToPNG();
                if (png != null) System.IO.File.WriteAllBytes(path, png);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[CuRmlGUI] DumpRt failed: " + e.Message);
            }
            finally
            {
                RenderTexture.active = prev;
                if (small != null) RenderTexture.ReleaseTemporary(small);
                if (tex != null) UnityEngine.Object.Destroy(tex);
            }
        }

        private void ReleaseTargets()
        {
            var all = new List<RenderTexture> { _screen, _half, _quarter, _eighth, _glass, _h8, _v8 };
            if (_taps8 != null) all.AddRange(_taps8);
            if (_red4 != null) all.AddRange(_red4);
            if (_red2 != null) all.AddRange(_red2);

            foreach (var rt in all)
            {
                if (rt == null) continue;
                rt.Release();
                UnityEngine.Object.Destroy(rt);
            }

            _screen = _half = _quarter = _eighth = _glass = _h8 = _v8 = null;
            _taps8 = null;
            _red4 = null;
            _red2 = null;
        }
    }
}
