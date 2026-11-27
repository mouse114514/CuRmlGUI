using System;

namespace CuRmlGUI.Render
{
    /// <summary>
    /// 液态玻璃的<b>折射场 / 高光 / 阴影</b>：把一个圆角矩形当成一块厚玻璃，算出「这块玻璃上每一点
    /// 应该从背景的哪个位置取色」，以及它边缘该多亮、外圈该多暗。
    ///
    /// <para><b>为什么是折射而不是模糊。</b>真实的厚玻璃不会把背景糊掉 —— 它把背景
    /// <b>弯折、放大、挤压</b>。所以液态玻璃的关键量是「位移场」：对玻璃上任意一点，
    /// 求背景纹理里对应的采样点。位移在玻璃中心为 0（平玻璃，直接透过去），
    /// 在玻璃边缘最大（弧面最陡，像瓶底），中间连续过渡。</para>
    ///
    /// <para><b>数学来自哪儿。</b>逐行照抄 ReGlass（Minecraft 液态玻璃模组，MIT，
    /// <c>liquid_glass_gui.fsh</c>）：</para>
    /// <list type="number">
    /// <item>用<b>圆角矩形 SDF</b>（有符号距离场）拿到玻璃上每点的「离边缘有多深」
    ///   <c>d</c> 和<b>外法线</b> <c>n</c>；</item>
    /// <item>把深度归一化 <c>x = 1 - d/thickness</c>，再取 <c>θi = asin(x²)</c>
    ///   当作「玻璃表面在该点的入射倾角」—— 边缘处表面与视线垂直（掠射），中心处平行；</item>
    /// <item>用<b>斯涅尔定律</b> <c>θt = asin(sin θi / ior)</c> 求折射角，
    ///   位移量 <c>edge = -tan(θt - θi)</c>；</item>
    /// <item>方向沿 <c>-n</c>（朝玻璃内部），乘 <c>0.08 × 屏幕高</c> 的强度，
    ///   并且 <b>横向再乘 inSize.y/inSize.x</b>（宽屏下 X 方向被拉得更开）；</item>
    /// <item>最后 R/G/B 三通道各自按 <c>NR=0.985 / NG=1.000 / NB=1.015</c> 做一次色散，
    ///   这是边缘那圈彩色的来源。</item>
    /// </list>
    ///
    /// <para><b>坐标空间（关键）。</b>ReGlass 的 SDF 不是在像素里算的，而是在一个
    /// 「按屏幕高度做纵横校正」的空间里算：<c>(p − 0.5·inSize)/inSize.y</c>。
    /// 距离单位 = <b>屏幕高度</b>（1.0 = 一整块屏幕高）。所以面板宽高、圆角、采样点
    /// 都要先除以屏幕高再进 SDF；出来的距离再 <c>× 屏幕高</c> 就是像素。
    /// <see cref="GlassUnitSdf"/> 就是这个空间的实现，像素版 <see cref="RoundedRectSdf"/>
    /// 保留给磨砂档与旧的调用方。</para>
    ///
    /// <para>这个类<b>不依赖 Unity</b>（只用 float），所以能被离线回归测试逐点验证；
    /// <see cref="GpuGlassLayer"/> 只负责把它算出的场烘进网格顶点。</para>
    /// </summary>
    public static class GlassRefraction
    {
        /// <summary>
        /// 位移强度：位移 ≈ 系数 × 屏幕高度（像素）。
        /// <para>ReGlass 原版是 <c>0.08</c>；本库调到 <b>0.12</b> —— 用户反馈 0.08 的透镜
        /// 「不够有体积感」（整块玻璃像一层薄膜，弯折太浅），调强后边缘镜面与内部放大都更明显。</para>
        /// </summary>
        public const float DefaultStrength = 0.12f;

        /// <summary>
        /// 径向透镜强度 <c>k = 0</c> 的哨兵：走 ReGlass 边缘折射公式（透镜关闭）。
        /// <para><see cref="GpuGlassLayer.LensStrength"/> 默认是 <see cref="DefaultConvexK"/>（透镜开）；
        /// 要回到 ReGlass 边缘折射就设 0。用户实测 ReGlass 边缘折射是「边缘放大、中心正常」
        /// （放大镜反了），凸透镜才是放大镜的正确观感。</para>
        /// </summary>
        public const float DefaultLensK = 0f;

        /// <summary>凸透镜默认强度。中心放大 <c>1/(1−k)</c> 倍；0.30 ≈ 1.43 倍。
        /// <para>用户实测：0.25（1.33×）太小、0.45（1.82×）太大，0.30 是平衡点。</para></summary>
        public const float DefaultConvexK = 0.30f;

        /// <summary>凹透镜默认强度。中心缩小 <c>1/(1+k)</c> 倍；0.25 ≈ 0.8 倍。</summary>
        public const float DefaultConcaveK = 0.25f;

        /// <summary>
        /// <b>按形状拉伸</b>（<see cref="EllipticalLensDisplacement"/>）默认强度。
        /// 面板中心不动、离中心越远采样点被拉得越多，且<b>长轴比短轴拉得多</b>
        /// （长透镜的反射也长）。0.15 在 1000×500 的面板上 ≈ 中心区域 1.2× 拉伸。
        /// </summary>
        public const float DefaultStretchK = 0.15f;

        /// <summary>
        /// 透镜<b>边缘压缩指数</b> <c>p</c>（<c>s = 1 ∓ k·dr^p</c>）。
        /// <para><c>p = 1</c> 是线性（边缘逐渐恢复到正常大小 = 小山包）；<c>p &lt; 1</c> 越小
        /// 边缘压缩越强、越集中在轮廓附近成<b>一条缝</b>（球体轮廓），中心放大 <c>1/(1−k)</c>
        /// 只由 <c>k</c> 决定、与 <c>p</c> 无关。0.22 的边缘压成一条<b>可见</b>的细缝
        /// （半峰压缩约 7px 宽，双线性滤波后仍清晰），对齐原版 ReGlass 观感。</para>
        /// <para><b>实测校正</b>：0.15 太尖（压缩集中在 &lt;1px 亚像素带，被双线性抹平，游戏里
        /// 看不见缝）；0.5（sqrt）太宽（半峰约 52px，像小山包不是球）；0.22 是平衡点。</para>
        /// </summary>
        public const float DefaultLensExponent = 0.22f;

        // ------------------------------------------------------------------ ReGlass 默认值
        // 全部来自 ReGlassConfig / ReGlassSettingsIO（默认配置，未覆盖），不是随手挑的数。
        // 注意：DefaultStrength / DefaultIndex / DefaultShadowFactor 是**本库**的出厂默认，
        // 已按用户观感调过（ReGlass 原值分别是 0.08 / 1.4 / 0.208），不是 ReGlass 原值。

        /// <summary>
        /// 折射率。ReGlass 默认 <c>defaultRefFactor = 1.4</c>；本库调到 <b>1.5</b>
        /// （边缘折得更深，镜面环更锐，体积感更强）。
        /// </summary>
        public const float DefaultIndex = 1.5f;

        /// <summary>
        /// ReGlass 默认折射带厚度 <c>defaultRefThickness = 13.15</c>（像素）。
        ///
        /// <para><b>库默认不再用它</b>：13.15px 是固定像素值，在 1080p 的大面板上只够弯折
        /// 紧贴边框的一两像素，看起来像「一条细缝」，几乎看不出折射。现在默认走
        /// <see cref="DefaultThicknessRatio"/>（按面板短边缩放）。这个常量保留作为
        /// 出处记录与显式指定固定厚度时的参考值。</para>
        /// </summary>
        public const float DefaultThickness = 13.15f;

        /// <summary>
        /// 折射带厚度占<b>面板短边</b>的比例（库默认 0.5 = 一半）。
        ///
        /// <para>为什么是 0.5：ReGlass 的位移场<b>只在离边缘 <c>refThickness</c> 以内非零</b>
        /// （shader 里 <c>nmerged &gt;= refThickness</c> 直接归零），所以「面板内部也有扭曲」
        /// 只有一个来源 —— 折射带足够宽，宽到覆盖整个面板。老版 ReGlass（1.1.0）
        /// <c>defaultRefThickness = 20</c>，而它的按钮只有几十像素高，于是整块按钮都在带内，
        /// 看起来像一整块玻璃砖（内圈是压缩镜面、中心才勉强平）。
        /// 库默认取短边的一半 = 带刚好盖到面板中心，面板整个面都是透镜。</para>
        /// </summary>
        public const float DefaultThicknessRatio = 0.5f;

        /// <summary>
        /// 比例换算出的厚度上限（像素）。大面板（暂停菜单 600×600 之类）不至于把带拉得过宽，
        /// 但 200px 已经足够让 1080p 下的常见面板整面成透镜。
        /// </summary>
        public const float DefaultThicknessMax = 200f;

        /// <summary>ReGlass 默认色散强度 <c>defaultRefDispersion = 7.0</c>。</summary>
        public const float DefaultDispersion = 7.0f;

        /// <summary>ReGlass 色散三通道折射率 R（<c>NR</c>）。</summary>
        public const float DispersionR = 0.985f;

        /// <summary>ReGlass 色散三通道折射率 G（<c>NG</c>）。</summary>
        public const float DispersionG = 1.000f;

        /// <summary>ReGlass 色散三通道折射率 B（<c>NB</c>）。</summary>
        public const float DispersionB = 1.015f;

        /// <summary>ReGlass 默认菲涅尔范围 <c>defaultRefFresnelRange = 39.71</c>（像素）。</summary>
        public const float DefaultFresnelRange = 39.71f;

        /// <summary>ReGlass 默认菲涅尔硬度 <c>defaultRefFresnelHardness / 100 = 0.20</c>。</summary>
        public const float DefaultFresnelHardness = 0.20f;

        /// <summary>ReGlass 默认菲涅尔强度 <c>defaultRefFresnelFactor / 100 = 0.20</c>。</summary>
        public const float DefaultFresnelFactor = 0.20f;

        /// <summary>
        /// 菲涅尔边缘的<b>环境底光</b>（0~1）：背光边保留的最弱反光比例。
        /// <b>本库默认 0 = 关</b>：高光只出现在朝向光源的那一小段（左上角），
        /// 其余位置不显示任何高光 —— 高光一旦铺满一圈就是「白描边」而不是玻璃。
        /// </summary>
        public const float DefaultRimAmbient = 0.0f;

        /// <summary>
        /// 本库默认的<b>光源方向 X</b>（屏幕像素空间，y 向下，<b>指向光源</b>）。
        /// 与 <see cref="DefaultRimLightY"/> 合起来是<b>左上 45°</b>（对角）—— 高光集中在
        /// 左上角，上/左边缘只剩一点，右/底边没有。
        /// </summary>
        public const float DefaultRimLightX = -0.75f;

        /// <summary>本库默认的<b>光源方向 Y</b>。与 <see cref="DefaultRimLightX"/> 合成左上 45°。</summary>
        public const float DefaultRimLightY = -0.75f;

        /// <summary>
        /// 本库默认的<b>菲涅尔聚光指数</b>。取 6（而非 ReGlass 的平缓值）：
        /// <c>pow(dot, 6)</c> 让高光死死压在正对光源的角上，其余边快速归零。
        /// </summary>
        public const float DefaultRimPower = 6f;

        /// <summary>
        /// 本库默认的<b>菲涅尔光带宽度</b>（像素）。越窄越像反光、越宽越像白描边：
        /// ReGlass 的 <see cref="DefaultFresnelRange"/> = 39.71 会铺出一圈 ~11px 的宽亮带
        /// （观感像一圈白边），本库压到 26 ≈ ~2.4px 的细线，才像玻璃边缘的高光反射。
        /// </summary>
        public const float DefaultRimRange = 26f;

        /// <summary>
        /// 本库默认的<b>菲涅尔硬度</b>。抬高 <c>pow</c> 的常数项会让边缘几像素内饱和成一块
        /// （白边的来源之一），本库压到 0.05 让高光保持「贴着边缘的细渐变」。
        /// </summary>
        public const float DefaultRimHardness = 0.05f;

        /// <summary>ReGlass 默认眩光范围 <c>defaultGlareRange = 30.0</c>（像素）。</summary>
        public const float DefaultGlareRange = 30.0f;

        /// <summary>ReGlass 默认眩光硬度 <c>defaultGlareHardness / 100 = 0.20</c>。</summary>
        public const float DefaultGlareHardness = 0.20f;

        /// <summary>ReGlass 默认阴影扩散 <c>defaultShadowExpand = 18.2</c>（像素）。</summary>
        public const float DefaultShadowExpand = 18.2f;

        /// <summary>
        /// 外阴影强度。ReGlass 默认 <c>defaultShadowFactor = 0.208</c>；本库调到 <b>0.35</b>
        /// （用户反馈阴影太淡，调强后玻璃板「浮」在背景上的体积感更强）。
        /// </summary>
        public const float DefaultShadowFactor = 0.35f;

        /// <summary>ReGlass 默认阴影 Y 偏移 <c>defaultShadowOffsetY = 2.0</c>（像素，向下）。</summary>
        public const float DefaultShadowOffsetY = 2.0f;

        /// <summary>ReGlass 默认色 tint 透明度 <c>defaultTintAlpha = 0.0</c>（液态玻璃不加霜）。</summary>
        public const float DefaultTintAlpha = 0.0f;

        /// <summary>
        /// 圆角矩形有符号距离（像素，<b>内部为负</b>），同时给出<b>朝外</b>的单位法线。
        ///
        /// <para>这是 Inigo Quilez 的经典 <c>sdRoundBox</c>：先把点折到第一象限，
        /// 减去「矩形半边长 − 圆角半径」得到拐角圆心系的坐标，再做圆角。法线在形状外
        /// 是 <c>q/|q|</c>，在形状内（直边区域）退化成轴向，所以必须显式给出，
        /// 不能靠距离梯度。</para>
        /// </summary>
        /// <param name="px">点 X（屏幕像素，y 向下）。</param>
        /// <param name="py">点 Y。</param>
        /// <param name="left">矩形左边界。</param>
        /// <param name="top">矩形上边界。</param>
        /// <param name="width">矩形宽（≤0 时返回一个很大的正距离）。</param>
        /// <param name="height">矩形高。</param>
        /// <param name="radius">圆角半径（会被夹到 min(宽,高)/2）。</param>
        /// <param name="nx">朝外法线 X。</param>
        /// <param name="ny">朝外法线 Y。</param>
        public static float RoundedRectSdf(
            float px, float py, float left, float top, float width, float height, float radius,
            out float nx, out float ny)
        {
            nx = 0f;
            ny = 0f;
            if (width <= 0f || height <= 0f) return 1e6f;

            float hw = width * 0.5f, hh = height * 0.5f;
            float r = Math.Max(0f, Math.Min(radius, Math.Min(hw, hh)));

            // 相对矩形中心的坐标，再折到第一象限（保留符号用于还原法线方向）。
            float dx = px - (left + hw);
            float dy = py - (top + hh);
            float sx = dx < 0f ? -1f : 1f;
            float sy = dy < 0f ? -1f : 1f;

            float ax = Math.Abs(dx);
            float ay = Math.Abs(dy);

            // 拐角圆心系：w = |p| - (b - r)
            float wx = ax - (hw - r);
            float wy = ay - (hh - r);

            float qx = wx > 0f ? wx : 0f;
            float qy = wy > 0f ? wy : 0f;

            float g = Math.Max(wx, wy);
            float dist;
            float mx, my;

            if (g > 0f)
            {
                float l = (float)Math.Sqrt(qx * qx + qy * qy);
                dist = l - r;
                if (l > 1e-6f) { mx = qx / l; my = qy / l; }
                else { mx = 0f; my = 0f; }
            }
            else
            {
                // 形状内部：法线退化为最近的边（哪条轴的余量更大就朝哪条轴）。
                dist = g - r;
                if (wx > wy) { mx = 1f; my = 0f; }
                else { mx = 0f; my = 1f; }
            }

            nx = mx * sx;
            ny = my * sy;
            return dist;
        }

        /// <summary>
        /// 边缘折射位移（像素，沿 <see cref="RoundedRectSdf"/> 给出的外法线方向取反）。
        ///
        /// <para>输出 <paramref name="ox"/>/<paramref name="oy"/> 是「采样点相对玻璃上该点的偏移」：
        /// 玻璃上一点 <c>(x,y)</c> 应该去背景的 <c>(x+ox, y+oy)</c> 取色。</para>
        /// </summary>
        /// <param name="distancePx">该点的 SDF 距离（内部为负）。</param>
        /// <param name="nx">朝外法线 X。</param>
        /// <param name="ny">朝外法线 Y。</param>
        /// <param name="thicknessPx">玻璃「厚度」= 折射影响带宽度（像素，&gt;0）。</param>
        /// <param name="refractionIndex">折射率（≥1；1 = 不折射）。</param>
        /// <param name="strengthPx">位移强度（像素）。ReGlass 取 0.08×屏幕高度。</param>
        /// <param name="ox">输出：采样点 X 偏移。</param>
        /// <param name="oy">输出：采样点 Y 偏移。</param>
        public static void EdgeDisplacement(
            float distancePx, float nx, float ny,
            float thicknessPx, float refractionIndex, float strengthPx,
            out float ox, out float oy)
        {
            ox = 0f;
            oy = 0f;

            // 玻璃外面 → 不折射。注意 depth == 0（正好在轮廓上）**要**算：
            // 那是掠射极限，位移最大，液态玻璃最外一圈的「压缩镜像」就是它。
            float depth = -distancePx;
            if (depth < 0f || thicknessPx <= 0f || strengthPx == 0f) return;

            float x = 1f - depth / thicknessPx;
            if (x <= 0f) return;
            if (x > 1f) x = 1f;

            // 掠射角：边缘处 x=1 → θi=π/2（视线与表面垂直）；
            // 向内 x→0 → θi→0（视线与表面平行，即「平玻璃」，无位移）。
            float sinI = x * x;
            float thetaI = (float)Math.Asin(sinI);

            float ior = refractionIndex;
            // 折射率 ≤ 1 = 没有折射（光从光疏到光密才会弯）。显式早退而不是夹到 1.0001 ——
            // 夹紧会留下 ~1e-4 的假位移，视觉上是「边缘有一圈看不见的糊」。
            if (ior <= 1.0001f) return;

            float sinT = sinI / ior;
            if (sinT > 1f) sinT = 1f;
            float thetaT = (float)Math.Asin(sinT);

            // tan(θt-θi) 为负（折射角小于入射角），取负号得到正的位移量。
            float edge = -(float)Math.Tan(thetaT - thetaI);
            if (edge <= 0f) return;

            // 沿 −n（朝玻璃内部）位移：边缘看到的其实是玻璃内侧折射出来的背景。
            ox = -nx * edge * strengthPx;
            oy = -ny * edge * strengthPx;
        }

        // ------------------------------------------------------------------ 径向凸透镜

        /// <summary>液态折射的<b>透镜模式</b>：凸透镜（中心放大）或凹透镜（中心缩小）。</summary>
        public enum GlassLensMode
        {
            /// <summary>凸透镜：中心放大、边缘无缝（放大镜，<c>s=1−k·dr^p</c>）。</summary>
            Convex,
            /// <summary>凹透镜：中心缩小、边缘放大（<c>s=1+k·dr^p</c>）。</summary>
            Concave,
        }

        /// <summary>
        /// <b>径向透镜位移</b>（球面：中心放大/缩小、边缘压缩成一条缝、轮廓无缝）——
        /// 替代 ReGlass 的「边缘折射」。
        ///
        /// <para>ReGlass 的 <see cref="EdgeDisplacement"/> 是<b>玻璃板边缘折射</b>：位移沿法线、
        /// 大小在<b>边缘最大</b>、向中心衰减到 0 —— 平板玻璃只在边缘倒角处折射，中心是平玻璃。
        /// 实测观感是「<b>边缘放大、中心正常</b>」（放大镜反过来了），用户据此指出方向错误。</para>
        ///
        /// <para>透镜（球面）应该<b>中心成像、边缘压扁</b>：面板内一点 <c>p</c>（中心 <c>c</c>），
        /// 采样压缩系数 <c>s = 1 ∓ k·dr^p</c>（<c>dr</c> = <c>p</c> 到<b>最近轮廓</b>的 SDF 深度
        /// 除以面板中心深度，0 = 轮廓上，1 = 中心；凸取 −、凹取 +；<c>p</c> = <see cref="DefaultLensExponent"/>）：
        /// <list type="bullet">
        /// <item><b>凸透镜</b>（<see cref="GlassLensMode.Convex"/>）：中心 <c>s = 1−k</c>，
        /// 采样点 <c>q = c + (p−c)·s</c> 更靠中心 → 中心区域显示<b>放大</b>的背景
        /// （<c>1/(1−k)</c> 倍，k=0.30 ≈ 1.43 倍）。</item>
        /// <item><b>凹透镜</b>（<see cref="GlassLensMode.Concave"/>）：中心 <c>s = 1+k</c>，
        /// 中心区域显示<b>缩小</b>的背景（<c>1/(1+k)</c> 倍），边缘相对放大。</item>
        /// </list>
        /// <b>关键：<c>dr^p</c>（p&lt;1）的导数在边缘 <c>dr→0</c> 时 → ∞</b> —— 放大率
        /// <c>|dq/dp|</c> 在轮廓处发散，边缘被<b>压缩到极限</b>（成一条细缝，像球体轮廓），
        /// 而不是像 <c>s=1−k·dr</c>（线性，p=1）那样「边缘逐渐恢复到正常大小的小山包」。
        /// 轮廓 <c>dr=0 → s=1</c> 仍<b>无缝</b>过渡到面板外的背景（无跳变）。</para>
        /// </summary>
        /// <param name="px">点 X（屏幕像素，y 向下）。</param>
        /// <param name="py">点 Y。</param>
        /// <param name="cx">面板中心 X。</param>
        /// <param name="cy">面板中心 Y。</param>
        /// <param name="depthPx">该点到最近轮廓的深度（像素，0 = 轮廓上，中心最大）。</param>
        /// <param name="maxDepthPx">面板中心到最近轮廓的深度（像素，&gt;0）。</param>
        /// <param name="k">透镜强度（0~1；0.30 ≈ 凸透镜中心放大 1.43 倍 / 凹透镜中心缩小 0.77 倍）。</param>
        /// <param name="mode">凸透镜 / 凹透镜。</param>
        /// <param name="lensExponent">边缘压缩指数 <c>p</c>（&gt;0；越小边缘压缩越强成一条缝，
        /// 见 <see cref="DefaultLensExponent"/>）。</param>
        /// <param name="ox">输出：采样点 X 偏移。</param>
        /// <param name="oy">输出：采样点 Y 偏移。</param>
        public static void RadialLensDisplacement(
            float px, float py, float cx, float cy,
            float depthPx, float maxDepthPx, float k, GlassLensMode mode,
            out float ox, out float oy,
            float lensExponent = DefaultLensExponent)
        {
            ox = 0f;
            oy = 0f;
            if (maxDepthPx <= 1e-4f || k <= 0f) return;

            float dr = depthPx / maxDepthPx;
            if (dr < 0f) dr = 0f;
            if (dr > 1f) dr = 1f;

            // dr^p：中心 dr=1 → s=1−k（放大/缩小最多）；轮廓 dr=0 → s=1（无缝）。
            // p<1 时导数在边缘 → ∞：边缘压缩到极限成一条缝（球体轮廓），
            // 不是线性（p=1）恢复的小山包。中心放大只由 k 决定，与 p 无关。
            float t = (float)Math.Pow(dr, lensExponent);
            float s = mode == GlassLensMode.Convex ? (1f - k * t) : (1f + k * t);
            float m = s - 1f;
            float dx = px - cx, dy = py - cy;
            ox = dx * m;
            oy = dy * m;
        }

        /// <summary>
        /// <b>按面板形状的各向异性透镜拉伸</b>：真实玻璃里<b>较长的透镜反射出来的结果也较长</b>，
        /// 所以拉伸量必须跟着形状走 —— 长轴把背景拉得更多，短轴拉得少。
        ///
        /// <para>模型：面板中心是透镜轴心（位移 0），沿每条边距中心归一化的位置 <c>u,v ∈ [-1,1]</c>
        /// 放大 <c>1 − k·(1−u²)^p</c>（中心最大、轮廓归 1 → 与背景无缝）。方形面板退化成
        /// <see cref="RadialLensDisplacement"/> 的各向同性凸透镜。</para>
        /// </summary>
        /// <param name="px">点 X（屏幕像素）。</param>
        /// <param name="py">点 Y。</param>
        /// <param name="cx">面板中心 X。</param>
        /// <param name="cy">面板中心 Y。</param>
        /// <param name="halfW">半宽（像素）。</param>
        /// <param name="halfH">半高（像素）。</param>
        /// <param name="k">拉伸强度（0~0.6；0 = 关）。</param>
        /// <param name="lensExponent">边缘收敛指数 <c>p</c>（越小边缘拉得越狠）。</param>
        /// <param name="ox">输出：采样点 X 偏移（像素）。</param>
        /// <param name="oy">输出：采样点 Y 偏移（像素）。</param>
        public static void EllipticalLensDisplacement(
            float px, float py, float cx, float cy,
            float halfW, float halfH, float k,
            out float ox, out float oy,
            float lensExponent = DefaultLensExponent)
        {
            ox = 0f;
            oy = 0f;
            if (halfW <= 1e-4f || halfH <= 1e-4f || k <= 0f) return;

            // 归一化到 [-1,1]（每轴用各自的半长 → 各向异性）。
            float ux = (px - cx) / halfW, uy = (py - cy) / halfH;
            if (ux < -1f) ux = -1f; else if (ux > 1f) ux = 1f;
            if (uy < -1f) uy = -1f; else if (uy > 1f) uy = 1f;

            float tx = (float)Math.Pow(Math.Max(0f, 1f - ux * ux), lensExponent);
            float ty = (float)Math.Pow(Math.Max(0f, 1f - uy * uy), lensExponent);

            // 形状各向异性：长边多拉 (1+(ratio-1)/2)、短边少拉 (1-(ratio-1)/2)。
            // 方形（ratio=1）时两边相等 → 退化成各向同性凸透镜。
            float ratio = (float)Math.Max(halfW, halfH) / (float)Math.Min(halfW, halfH);
            float sx = 1f - k * tx * (1f + 0.5f * (ratio - 1f));
            float sy = 1f - k * ty * (1f - 0.5f * (ratio - 1f));

            float dx = px - cx, dy = py - cy;
            ox = dx * (sx - 1f);
            oy = dy * (sy - 1f);
        }

        // ------------------------------------------------------------------ ReGlass 对齐

        /// <summary>
        /// ReGlass 的<b>玻璃单位</b> SDF：先把像素坐标归一化到「以屏幕高为单位、以屏幕中心为原点」
        /// 的空间（<c>screenToUV</c>），宽高与圆角同样除以屏幕高，再算圆角矩形 SDF。
        ///
        /// <returns>有符号距离（<b>单位 = 屏幕高度</b>，内部为负）。</returns>
        /// <param name="px">点 X（像素）。</param>
        /// <param name="py">点 Y（像素）。</param>
        /// <param name="left">矩形左边界（像素）。</param>
        /// <param name="top">矩形上边界（像素）。</param>
        /// <param name="width">矩形宽（像素）。</param>
        /// <param name="height">矩形高（像素）。</param>
        /// <param name="radius">圆角半径（像素）。</param>
        /// <param name="screenH">屏幕高（像素，&gt;0）。</param>
        /// <param name="nx">朝外法线 X（玻璃单位空间）。</param>
        /// <param name="ny">朝外法线 Y。</param>
        public static float GlassUnitSdf(float px, float py, float left, float top,
                                        float width, float height, float radius, float screenH,
                                        out float nx, out float ny)
        {
            nx = 0f;
            ny = 0f;
            if (width <= 0f || height <= 0f || screenH <= 0f) return 1e6f;

            // screenToUV(coord, inSize) = (coord - 0.5*inSize) / inSize.y
            float inv = 1f / screenH;
            float gx = (px - screenH * 0.5f) * inv;
            float gy = (py - screenH * 0.5f) * inv;
            float cx = (left + width * 0.5f - screenH * 0.5f) * inv;
            float cy = (top + height * 0.5f - screenH * 0.5f) * inv;

            // 下面这段和 sdgBox 一样，只是全程在玻璃单位里。
            float bx = width * 0.5f * inv;
            float by = height * 0.5f * inv;
            float r = Math.Min(radius, Math.Min(width, height) * 0.5f) * inv;
            if (r < 0f) r = 0f;

            float ddx = gx - cx;
            float ddy = gy - cy;
            float sdx = ddx < 0f ? -1f : 1f;
            float sdy = ddy < 0f ? -1f : 1f;

            float wx = Math.Abs(ddx) - (bx - r);
            float wy = Math.Abs(ddy) - (by - r);

            float qx = wx > 0f ? wx : 0f;
            float qy = wy > 0f ? wy : 0f;
            float g = Math.Max(wx, wy);
            float dist;
            float mx, my;

            if (g > 0f)
            {
                float l = (float)Math.Sqrt(qx * qx + qy * qy);
                dist = l - r;
                if (l > 1e-6f) { mx = qx / l; my = qy / l; }
                else { mx = 0f; my = 0f; }
            }
            else
            {
                dist = g - r;
                if (wx > wy) { mx = 1f; my = 0f; }
                else { mx = 0f; my = 1f; }
            }

            nx = mx * sdx;
            ny = my * sdy;
            return dist;
        }

        /// <summary>
        /// ReGlass 的<b>折射位移</b>（逐行对应 <c>liquid_glass_gui.fsh</c> 的 5 行核心 + 各向异性 + 色散）：
        /// <code>
        /// nmerged  = -merged * inSize.y;                       // 玻璃单位 → 像素
        /// xR       = 1 - nmerged / max(refThickness, 1e-6);
        /// thetaI   = asin(pow(clamp(xR,0,1), 2));
        /// thetaT   = asin((1/max(refFactor,1e-6)) * sin(thetaI));
        /// edge     = -tan(thetaT - thetaI);
        /// if (nmerged &gt;= refThickness) edge = 0;
        /// refrOffset = -normal * edge * 0.08 * vec2(inSize.y/inSize.x, 1.0);
        /// disp.r = sample(uv + refrOffset * (1 - (NR-1)*refDisp)) ...
        /// </code>
        ///
        /// <para>返回的是<b>不含色散</b>的公共位移（对应 NG=1.0 那一路），R/B 的位移要再乘
        /// <see cref="DispersionScale"/>。输出单位是<b>像素</b>（uv 方向），
        /// 横向已乘 <c>screenH/screenW</c> —— 宽屏下 X 方向的位移会更大，这是 ReGlass 的观感来源之一。</para>
        /// </summary>
        /// <param name="distanceGlass">该点的 SDF 距离（<b>玻璃单位</b>，内部为负）。</param>
        /// <param name="nx">朝外法线 X。</param>
        /// <param name="ny">朝外法线 Y。</param>
        /// <param name="thicknessPx">折射带厚度（像素，&gt;0）。</param>
        /// <param name="refFactor">折射率（ReGlass 叫 refFactor，默认 1.4）。</param>
        /// <param name="strength">ReGlass 的 <c>0.08</c> 常数（位移 ≈ 0.08 × 屏幕高）。</param>
        /// <param name="screenW">屏幕宽（像素）。</param>
        /// <param name="screenH">屏幕高（像素）。</param>
        /// <param name="ox">X 偏移（像素）。</param>
        /// <param name="oy">Y 偏移（像素）。</param>
        public static void ReGlassDisplacement(float distanceGlass, float nx, float ny,
                                              float thicknessPx, float refFactor, float strength,
                                              float screenW, float screenH,
                                              out float ox, out float oy)
        {
            ox = 0f;
            oy = 0f;
            if (screenH <= 0f || screenW <= 0f || strength == 0f) return;

            // nmerged = -merged * inSize.y：玻璃单位 → 像素。
            float nmerged = -distanceGlass * screenH;

            float t = thicknessPx;
            if (t < 1e-6f) t = 1e-6f;

            // 完全在厚度以内 = 平玻璃（不折射）。边缘（nmerged == 0）必须算。
            if (nmerged < 0f || nmerged >= t) return;

            float xR = 1f - nmerged / t;
            if (xR < 0f) xR = 0f;
            if (xR > 1f) xR = 1f;

            float thetaI = (float)Math.Asin(xR * xR);

            float ior = refFactor;
            if (ior <= 1.0001f) return;

            float sinT = (float)(Math.Sin(thetaI) / ior);
            if (sinT > 1f) sinT = 1f;
            float thetaT = (float)Math.Asin(sinT);

            float edge = -(float)Math.Tan(thetaT - thetaI);
            if (edge <= 0f || float.IsNaN(edge)) return;

            // 各向异性：X 方向按 inSize.y/inSize.x 放大。
            // refrOffset 是**玻璃单位**（1.0 = 屏幕高），要转成像素必须再乘屏幕高：
            //   refrOffset.x = -normal.x * edge * strength * (inSize.y/inSize.x)   [玻璃单位]
            //   ox = refrOffset.x * inSize.y = -nx * edge * strength * aspect * screenH
            //   oy = refrOffset.y * inSize.y = -ny * edge * strength * screenH
            float aspect = screenH / screenW;
            ox = -nx * edge * strength * aspect * screenH;
            oy = -ny * edge * strength * screenH;
        }

        /// <summary>
        /// 色散的<b>UV 倍率</b>：ReGlass 对每个通道做
        /// <c>refrOffset * (1.0 - (N - 1.0) * refDisp)</c>，其中
        /// <c>NR=0.985 / NG=1.000 / NB=1.015</c>。默认 <c>refDisp=7</c> 时
        /// R 的倍率是 1.105、B 的是 0.895 —— 红比绿往外推一点、蓝比绿往里收一点，
        /// 于是边缘出现一圈彩边。
        /// </summary>
        public static float DispersionScale(float refIndex, float dispersion)
        {
            float d = refIndex - 1.0f;
            return 1.0f - d * dispersion;
        }

        /// <summary>
        /// ReGlass 的<b>菲涅尔高光</b>（边缘那圈亮线）：
        /// <code>
        /// fresnelFactor = clamp(pow(1 + merged*inSize.y/1500 * pow(500/max(range,1e-6), 2) + hardness, 5), 0, 1)
        /// outColor = mix(outColor, vec4(fresTint,1), fresnelFactor * refFresFac * 0.7 * nlen)
        /// </code>
        /// 返回的是最终 mix 权重（0~1），可直接当顶点 alpha 用。
        /// </summary>
        /// <param name="distanceGlass">SDF 距离（玻璃单位，内部为负）。</param>
        /// <param name="screenH">屏幕高（像素）。</param>
        /// <param name="rangePx">菲涅尔范围（像素，默认 39.71）—— 决定亮带多宽。</param>
        /// <param name="hardness">硬度（默认 0.20）—— 抬高的常数项，&gt;0 时边缘必有一圈白。</param>
        /// <param name="factor">强度（默认 0.20）—— 乘在最终权重上。</param>
        /// <param name="normalLength">法线长度（ReGlass 用未归一化法线的模，内部直边处 &lt; 1）。</param>
        public static float FresnelAlpha(float distanceGlass, float screenH,
                                          float rangePx, float hardness, float factor, float normalLength)
        {
            if (screenH <= 0f || factor <= 0f || normalLength <= 1e-6f) return 0f;

            float range = rangePx < 1e-6f ? 1e-6f : rangePx;
            float merged = distanceGlass * screenH / 1500.0f;
            float fresBase = 1.0f + merged * (500.0f / range) * (500.0f / range) + hardness;
            if (fresBase < 0f) return 0f;

            float f = (float)Math.Pow(fresBase, 5.0);
            if (f > 1.0f) f = 1.0f;
            if (f < 0f) f = 0f;

            float a = f * factor * 0.7f * normalLength;
            return a < 0f ? 0f : (a > 1f ? 1f : a);
        }

        /// <summary>
        /// ReGlass 的<b>眩光</b>（比菲涅尔更宽的一圈柔光）：
        /// <code>
        /// glareGeo = clamp(pow(1 + merged*inSize.y/1500 * pow(500/max(range,1e-6),2) + glareHard, 5), 0, 1)
        /// outColor = mix(outColor, mix(blurred, tint, tint.a*0.5), 0.25 * glareGeo * nlen)
        /// </code>
        /// 默认 range=30 / hardness=0.20 时这圈柔光比菲涅尔带更宽、更弱。
        /// </summary>
        /// <param name="distanceGlass">SDF 距离（玻璃单位）。</param>
        /// <param name="screenH">屏幕高（像素）。</param>
        /// <param name="rangePx">眩光范围（像素，默认 30）。</param>
        /// <param name="hardness">硬度（默认 0.20）。</param>
        /// <param name="normalLength">法线长度。</param>
        public static float GlareAlpha(float distanceGlass, float screenH,
                                       float rangePx, float hardness, float normalLength)
        {
            if (screenH <= 0f || normalLength <= 1e-6f) return 0f;

            float range = rangePx < 1e-6f ? 1e-6f : rangePx;
            float merged = distanceGlass * screenH / 1500.0f;
            float glareBase = 1.0f + merged * (500.0f / range) * (500.0f / range) + hardness;
            if (glareBase < 0f) return 0f;

            float g = (float)Math.Pow(glareBase, 5.0);
            if (g > 1.0f) g = 1.0f;
            if (g < 0f) g = 0f;

            float a = 0.25f * g * normalLength;
            return a < 0f ? 0f : (a > 1f ? 1f : a);
        }

        /// <summary>
        /// ReGlass 的<b>每 widget 外阴影</b>：
        /// <code>
        /// sh   = exp(-abs(g.x) * inSize.y / expand) * 0.6 * factor
        /// sa   = clamp(shadowAlpha * sh, 0, 1)
        /// col  = mix(currentColor, shadowColor, sa)
        /// </code>
        /// 返回的是 mix 权重（0~1），配合黑色顶点色画一圈柔和外阴影。
        /// </summary>
        /// <param name="distanceGlass">SDF 距离（玻璃单位，内部为负、外部为正）。</param>
        /// <param name="screenH">屏幕高（像素）。</param>
        /// <param name="expandPx">扩散（像素，默认 18.2）—— 决定阴影多快衰减。</param>
        /// <param name="factor">强度（默认 0.208）。</param>
        public static float ShadowAlpha(float distanceGlass, float screenH, float expandPx, float factor)
        {
            if (screenH <= 0f || factor <= 0f) return 0f;
            float expand = expandPx < 1e-4f ? 1e-4f : expandPx;

            float sh = (float)Math.Exp(-Math.Abs(distanceGlass * screenH) / expand) * 0.6f * factor;
            if (sh < 0f) sh = 0f;
            return sh > 1f ? 1f : sh;
        }

        /// <summary>
        /// 菲涅尔边缘亮度（0~1）：入射越掠射（<paramref name="nx"/>/<paramref name="ny"/> 越垂直于视线
        /// 的主方向），反射越强，玻璃边缘越亮 —— 这是液态玻璃那圈「白色高光边」的物理来源。
        ///
        /// <para><b>方向语义</b>：<paramref name="nx"/>/<paramref name="ny"/> 是朝外法线（来自
        /// <see cref="GlassUnitSdf"/>，<b>y 向下</b>，所以顶边 <c>ny&lt;0</c>）；<paramref name="lightX"/>/
        /// <paramref name="lightY"/> 是<b>指向光源</b>的单位方向（同样 y 向下），默认
        /// <c>(-0.5, -1)</c> 表示光从<b>上方偏左</b>来 → 顶边和左上角最亮、右/底边只剩底光。</para>
        /// </summary>
        /// <param name="nx">朝外法线 X。</param>
        /// <param name="ny">朝外法线 Y。</param>
        /// <param name="lightX">指向光源的方向 X（屏幕像素空间，y 向下）。</param>
        /// <param name="lightY">指向光源的方向 Y（屏幕像素空间，y 向下）。</param>
        /// <param name="power">聚光指数（越大越窄，默认约 2.5）。</param>
        public static float RimFresnel(float nx, float ny, float lightX, float lightY, float power)
        {
            float lx = lightX, ly = lightY;
            float len = (float)Math.Sqrt(lx * lx + ly * ly);
            if (len > 1e-6f) { lx /= len; ly /= len; }

            float d = nx * lx + ny * ly;
            if (d <= 0f) return 0f;
            if (power <= 0f) return 1f;
            return (float)Math.Pow(d, power);
        }
    }
}