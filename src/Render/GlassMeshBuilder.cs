using System;
using System.Collections.Generic;

namespace CuRmlGUI.Render
{
    /// <summary>
    /// 一块玻璃网格的顶点数据（位置 / 三通道 UV / 顶点色 / alpha / 三角形索引）。
    ///
    /// <para>刻意<b>不引用 Unity</b>：这样同一份几何既能在游戏里被拷进 <c>UnityEngine.Mesh</c>
    /// 由 GPU 插值，也能在离线测试里被软件光栅化逐像素检查。
    /// 换句话说：测试画出来的就是游戏里画的那张网格。</para>
    ///
    /// <para><b>为什么有三组 UV。</b>ReGlass 对 R/G/B <b>各采一次样</b>（色散，
    /// <c>NR=0.985 / NG=1.000 / NB=1.015</c>），边缘那圈彩边就是这么来的。
    /// 零自定义 shader 的约束下只能用内置 <c>UI/Default</c> 分<b>三趟</b>画：
    /// 三趟共用同一份几何与索引，只有 UV 列表与材质色不同。</para>
    /// </summary>
    public sealed class GlassMesh
    {
        /// <summary>顶点位置，<c>x, y</c> 交错（屏幕像素，y 向下）。</summary>
        public readonly List<float> Positions = new List<float>();

        /// <summary>顶点 UV，<c>u, v</c> 交错 —— <b>绿/中性通道</b>（NG=1.000，位移倍率 1）。</summary>
        public readonly List<float> Uvs = new List<float>();

        /// <summary>红通道 UV（NR=0.985 → 位移 ×1.105）。</summary>
        public readonly List<float> RedUvs = new List<float>();

        /// <summary>蓝通道 UV（NB=1.015 → 位移 ×0.895）。</summary>
        public readonly List<float> BlueUvs = new List<float>();

        /// <summary>
        /// 顶点 RGB（0~255）。折射/高光/阴影网格按全白处理（通道选择交给材质色），
        /// 这里保留是为了将来按顶点调色。
        /// </summary>
        public readonly List<byte> VertexColors = new List<byte>();

        /// <summary>
        /// 顶点 alpha（0~255）。折射层全 255（强度交给材质色）；高光边与阴影用它做衰减。
        /// </summary>
        public readonly List<byte> Alphas = new List<byte>();

        /// <summary>三角形索引（每 3 个一个三角形）。</summary>
        public readonly List<int> Indices = new List<int>();

        public int VertexCount => Positions.Count / 2;

        /// <summary>本网格是否带色散三通道 UV。</summary>
        public bool HasDispersion;

        public void Clear()
        {
            Positions.Clear();
            Uvs.Clear();
            RedUvs.Clear();
            BlueUvs.Clear();
            VertexColors.Clear();
            Alphas.Clear();
            Indices.Clear();
            HasDispersion = false;
        }

        /// <param name="alpha">顶点 alpha（0~255）。</param>
        public void AddVertex(float x, float y, float u, float v,
                              float redU, float redV, float blueU, float blueV, byte alpha)
        {
            Positions.Add(x);
            Positions.Add(y);
            Uvs.Add(u);
            Uvs.Add(v);
            RedUvs.Add(redU);
            RedUvs.Add(redV);
            BlueUvs.Add(blueU);
            BlueUvs.Add(blueV);
            VertexColors.Add(255);
            VertexColors.Add(255);
            VertexColors.Add(255);
            Alphas.Add(alpha);
        }
    }

    /// <summary>
    /// 液态玻璃的<b>网格几何</b>：把 <see cref="GlassRefraction"/> 的折射位移场烘进顶点 UV，
    /// 并把菲涅尔 / 眩光 / 外阴影算进顶点 alpha。
    ///
    /// <para><b>为什么必须是环形带而不是均匀网格。</b>折射位移只存在于离边缘
    /// <c>thickness</c> 以内的区域，中心位移恒为 0（平玻璃）。均匀网格要在边缘做到
    /// 亚像素精度，1197×973 的面板需要几万个顶点；环形带只用 ~800 个，而且
    /// <b>顶点数与面板尺寸无关</b>。环间距按 <c>(i/(R-1))²</c> 往边缘加密 —— 掠射极限
    /// 附近（<c>tan(θt−θi)</c>）变化最剧烈，必须给足采样。</para>
    /// </summary>
    public static class GlassMeshBuilder
    {
        /// <summary>边缘 → 厚度处的环数。默认 16：折射带按面板短边一半取值后，位移场在带内变化
        /// 剧烈，环数太少（9）时内部会出现明显折线/棱角（高强度 + 大厚度下尤其可见）。</summary>
        public const int RingSteps = 16;

        /// <summary>每条直边的分段数。</summary>
        public const int EdgeSegments = 10;

        /// <summary>每个圆角弧的分段数。</summary>
        public const int CornerSegments = 12;

        /// <summary>高光边沿法线分几段（= 环数 − 1）。</summary>
        public const int RimSteps = 12;

        /// <summary>每环点数（4 段弧 + 4 条边）。</summary>
        public const int PointsPerRing = 4 * (EdgeSegments + CornerSegments);

        /// <summary>外阴影的环数（含轮廓那一圈）。</summary>
        public const int ShadowRings = 9;

        /// <summary>
        /// 解析实际使用的玻璃厚度（像素）。<paramref name="requested"/> ≤ 0 表示<b>按面板尺寸自动</b>：
        /// 短边的 <see cref="GlassRefraction.DefaultThicknessRatio"/>（0.5 = 一半，上限
        /// <see cref="GlassRefraction.DefaultThicknessMax"/>）—— 折射带刚好盖到面板中心，
        /// 整个面都是透镜（ReGlass 的位移只在带内非零，带窄了内部就是一块平玻璃）。
        /// 上限仍夹在短边的一半以内：再宽环形网格的内圈会互相穿插。
        /// </summary>
        public static float ResolveThickness(float width, float height, float requested)
        {
            float shortSide = Min(width, height);
            float max = Max(1f, shortSide * 0.5f - 1f);

            float value;
            if (requested > 0f)
            {
                value = requested;
            }
            else
            {
                value = Clamp(shortSide * GlassRefraction.DefaultThicknessRatio,
                    8f, GlassRefraction.DefaultThicknessMax);
            }

            return Clamp(value, 1f, max);
        }

        /// <summary>
        /// 构建<b>折射</b>网格（整块面板都要画，中心是恒等映射）。
        ///
        /// <param name="mesh">输出（会被清空）。</param>
        /// <param name="dispersion">色散强度（ReGlass 默认 7.0；0 = 关，此时三通道同坐标）。</param>
        /// <param name="fresnelRange">菲涅尔范围（像素）。</param>
        /// <param name="fresnelHardness">菲涅尔硬度。</param>
        /// <param name="fresnelFactor">菲涅尔强度（ReGlass 默认 0.20）—— 边缘那圈白线的亮度。</param>
        /// <param name="glareRange">眩光范围（像素）。</param>
        /// <param name="glareHardness">眩光硬度。</param>
        /// <param name="strength">ReGlass 的 0.08 常数（位移 ≈ 0.08 × 屏幕高）。</param>
        /// </summary>
        public static void BuildLiquid(GlassMesh mesh, float left, float top, float width, float height,
                                       float radius, float thickness, float refFactor,
                                       float screenWidth, float screenHeight,
                                       float dispersion = GlassRefraction.DefaultDispersion,
                                       float fresnelRange = GlassRefraction.DefaultFresnelRange,
                                       float fresnelHardness = GlassRefraction.DefaultFresnelHardness,
                                       float fresnelFactor = GlassRefraction.DefaultFresnelFactor,
                                       float glareRange = GlassRefraction.DefaultGlareRange,
                                       float glareHardness = GlassRefraction.DefaultGlareHardness,
                                       float strength = GlassRefraction.DefaultStrength,
                                       float lensK = 0f,
                                       GlassRefraction.GlassLensMode lensMode = GlassRefraction.GlassLensMode.Convex,
                                       float lensExponent = GlassRefraction.DefaultLensExponent,
                                       float stretchK = 0f)
        {
            mesh.Clear();
            mesh.HasDispersion = true;
            if (width <= 0f || height <= 0f || screenWidth <= 0f || screenHeight <= 0f) return;

            float r = Min(radius, Min(width, height) * 0.5f);
            thickness = ResolveThickness(width, height, thickness);
            float maxOffset = (float)Math.Sqrt(width * width + height * height);

            // 径向凸透镜（中心放大、边缘无缝）需要的面板几何。
            float cx = left + width * 0.5f, cy = top + height * 0.5f;
            float maxDepth = Min(width, height) * 0.5f;   // 中心到最近轮廓的深度

            // 环铺满整块面板（中心深度 maxDepth-1）：只铺到 thickness 的话，边缘带以外没有顶点，
            // 中间只能从边缘线性插到 0 —— 而「按形状拉伸」需要每个位置都有顶点。
            // 近边缘仍用 t² 加密，所以厚度带内的边缘折射不受影响。
            float depthSpan = Max(1f, maxDepth - 1f);

            for (int i = 0; i < RingSteps; i++)
            {
                float t = (float)i / (RingSteps - 1);
                float d = depthSpan * (t * t);
                float rad = Max(0f, r - d);

                for (int k = 0; k < PointsPerRing; k++)
                {
                    OutlinePoint(left + d, top + d, Max(0f, width - 2f * d), Max(0f, height - 2f * d),
                        rad, k, out float px, out float py);

                    float ox, oy;
                    if (lensK > 0f)
                    {
                        // 凸透镜：中心放大、边缘无缝。深度用 SDF（轮廓=0 无缝，中心最大放大）。
                        float glass = GlassRefraction.GlassUnitSdf(
                            px, py, left, top, width, height, r, screenHeight, out float lnx, out float lny);
                        float depthPx = -glass * screenHeight;
                        GlassRefraction.RadialLensDisplacement(
                            px, py, cx, cy, depthPx, maxDepth, lensK, lensMode, out ox, out oy,
                            lensExponent);
                    }
                    else
                    {
                        // 用**外轮廓**求 SDF：inset 轮廓上的点到外轮廓的距离恰好等于 d。
                        // 全程在玻璃单位里算（ReGlass 的 SDF 空间）。
                        float glass = GlassRefraction.GlassUnitSdf(
                            px, py, left, top, width, height, r, screenHeight, out float nx, out float ny);
                        GlassRefraction.ReGlassDisplacement(
                            glass, nx, ny, thickness, refFactor, strength, screenWidth, screenHeight,
                            out ox, out oy);
                    }

                    // 边缘折射位移单独记一份：色散**只作用于这一部分**。
                    // 中间的按形状拉伸是整体光路变形，不产生彩边 —— 真实玻璃的彩虹只在
                    // 光弯得最狠的边缘出现，平坦的中间面不该有。之前把色散乘在整个位移上，
                    // 中间被拉伸也出彩边，看上去就是「整块都花」。
                    float edgeX = ox, edgeY = oy;

                    // 按面板形状的各向异性拉伸（长透镜 → 长反射）：叠在边缘折射之上。
                    // 中心是轴心（不动），离中心越远拉得越多，长轴比短轴拉得多。
                    float stretchX = 0f, stretchY = 0f;
                    if (stretchK > 0f)
                    {
                        float sox, soy;
                        GlassRefraction.EllipticalLensDisplacement(
                            px, py, cx, cy, width * 0.5f, height * 0.5f, stretchK,
                            out sox, out soy, lensExponent);
                        stretchX = sox;
                        stretchY = soy;
                        ox += sox;
                        oy += soy;
                    }

                    // 位移夹到对角线以内：极端参数下采样点不能跑到屏幕外太远
                    // （RT 是 Clamp 采样，跑太远会整片糊成一个颜色）。边缘/拉伸等比夹，
                    // 保证 sr=1 时三通道回到同一个中性采样点（无色散处无跳变）。
                    float len = (float)Math.Sqrt(ox * ox + oy * oy);
                    if (len > maxOffset && len > 1e-4f)
                    {
                        float scale = maxOffset / len;
                        ox *= scale;
                        oy *= scale;
                        edgeX *= scale;
                        edgeY *= scale;
                        stretchX *= scale;
                        stretchY *= scale;
                    }

                    // 三通道各自的 UV：色散只乘在**边缘折射**上（R 偏 1.105、B 收 0.895），
                    // 拉伸两通道共用中性偏移 —— 中间面不出现彩边，色散只在边缘一圈。
                    float sr = GlassRefraction.DispersionScale(GlassRefraction.DispersionR, dispersion);
                    float sb = GlassRefraction.DispersionScale(GlassRefraction.DispersionB, dispersion);
                    float u = (px + ox) / screenWidth, v = (py + oy) / screenHeight;
                    float ru = (px + edgeX * sr + stretchX) / screenWidth,
                          rv = (py + edgeY * sr + stretchY) / screenHeight;
                    float bu = (px + edgeX * sb + stretchX) / screenWidth,
                          bv = (py + edgeY * sb + stretchY) / screenHeight;

                    // 折射层本身是全不透明的：材质色控制整体强度（目前只画中性通道，_Color=(1,1,1,pa)）。
                    // 三套 UV（Uvs / RedUvs / BlueUvs）都算出来：R/B 是 ReGlass 的色散数学，
                    // 供离线回归验证；但 GPU 侧因 SrcAlpha 混合做不了通道掩码，只画 Uvs（中性）。
                    mesh.AddVertex(px, py, u, v, ru, rv, bu, bv, 255);
                }
            }

            // 中心：位移恒为 0 → 恒等映射（这就是「平玻璃」）。
            int center = mesh.VertexCount;
            float cu = cx / screenWidth, cv = cy / screenHeight;
            mesh.AddVertex(cx, cy, cu, cv, cu, cv, cu, cv, 255);

            for (int i = 0; i < RingSteps - 1; i++)
            {
                int a0 = i * PointsPerRing;
                int b0 = (i + 1) * PointsPerRing;
                for (int k = 0; k < PointsPerRing; k++)
                {
                    int k2 = (k + 1) % PointsPerRing;
                    mesh.Indices.Add(a0 + k); mesh.Indices.Add(b0 + k); mesh.Indices.Add(b0 + k2);
                    mesh.Indices.Add(a0 + k); mesh.Indices.Add(b0 + k2); mesh.Indices.Add(a0 + k2);
                }
            }

            int last = (RingSteps - 1) * PointsPerRing;
            for (int k = 0; k < PointsPerRing; k++)
            {
                int k2 = (k + 1) % PointsPerRing;
                mesh.Indices.Add(center); mesh.Indices.Add(last + k); mesh.Indices.Add(last + k2);
            }
        }

        /// <summary>
        /// <b>菲涅尔高光边</b>：ReGlass 的 <c>fresnelFactor * refFresFac * 0.7 * nlen</c>，
        /// 画成一层<b>纯白叠光</b>（白纹理 + 顶点 alpha）。
        ///
        /// <para>方向<b>无关</b>（只依赖离边缘深度，不依赖法线方向）—— ReGlass 的「光从上方来」
        /// 的定向高光来自 <c>RIM_LIGHT_VEC</c> specular，那只在 <b>hover/focus</b> 时启用
        /// （<c>hoverK / focusK</c>），静态面板没有。所以这里只做均匀的边缘发光。</para>
        ///
        /// <para><b>不含眩光。</b>ReGlass 的眩光是 <c>mix(outColor, blurred, 0.25*glareGeo*nlen)</c>
        /// —— 它是把输出<b>拉回</b>未折射采样（减小白色与色散），不是加白。把它当白色叠光会
        /// 亮过头，所以这里只画菲涅尔那层加法白（0.14 @ 边缘），眩光作为减法由折射层的
        /// 中性通道近似。</para>
        ///
        /// <para>环带按 <c>t²</c> 往边缘加密 —— 菲涅尔在 ~4px 内从 0.14 衰减到 0，
        /// 必须给足采样才不会糊成一条 20px 的软边。</para>
        /// </summary>
        /// <param name="mesh">输出（会被清空）。</param>
        /// <param name="rim">菲涅尔强度（ReGlass 的 refFresnelFactor，默认 0.20）。</param>
        public static void BuildRim(GlassMesh mesh, float left, float top, float width, float height,
                                    float radius, float rim, float screenWidth, float screenHeight,
                                    float fresnelRange = GlassRefraction.DefaultFresnelRange,
                                    float fresnelHardness = GlassRefraction.DefaultFresnelHardness,
                                    float lightX = GlassRefraction.DefaultRimLightX,
                                    float lightY = GlassRefraction.DefaultRimLightY,
                                    float rimPower = GlassRefraction.DefaultRimPower)
        {
            mesh.Clear();
            if (rim <= 0.0001f || width <= 0f || height <= 0f || screenWidth <= 0f || screenHeight <= 0f) return;

            float r = Min(radius, Min(width, height) * 0.5f);

            // 菲涅尔因子衰减到 0 的深度（base=0 的解析解）：
            //   base = 1 + hardness − d/1500·(500/range)²  = 0  →  d = (1+hardness)·1500·(range/500)²
            float band = (1f + fresnelHardness) * 1500f * (fresnelRange / 500f) * (fresnelRange / 500f);
            if (band < 1f) band = 1f;
            band = Min(band, Min(width, height) * 0.5f);
            int rings = RimSteps + 1;

            for (int i = 0; i < rings; i++)
            {
                float t = (float)i / (rings - 1);
                float d = band * (t * t);
                float rad = Max(0f, r - d);

                for (int k = 0; k < PointsPerRing; k++)
                {
                    OutlinePoint(left + d, top + d, Max(0f, width - 2f * d), Max(0f, height - 2f * d),
                        rad, k, out float px, out float py);

                    float glass = GlassRefraction.GlassUnitSdf(
                        px, py, left, top, width, height, r, screenHeight, out float nx, out float ny);
                    float nlen = (float)Math.Sqrt(nx * nx + ny * ny);

                    // 方向性菲涅尔：朝光源（默认上方偏左，y 向下）的边更亮更锐，背光边只剩环境底光。
                    // 真实玻璃边缘反光是方向性的——一圈对称的均匀白带才是「假」的来源。
                    float dir = GlassRefraction.RimFresnel(nx, ny, lightX, lightY, rimPower);
                    float dirMix = GlassRefraction.DefaultRimAmbient
                                 + (1f - GlassRefraction.DefaultRimAmbient) * dir;

                    // 只有菲涅尔（白色加法）。ReGlass 的 glare 是减法，这里不加。
                    float a = GlassRefraction.FresnelAlpha(
                        glass, screenHeight, fresnelRange, fresnelHardness, rim, nlen) * dirMix;

                    float u = px / screenWidth, v = py / screenHeight;
                    mesh.AddVertex(px, py, u, v, u, v, u, v, (byte)Math.Round(Clamp01(a) * 255f));
                }
            }

            for (int i = 0; i < rings - 1; i++)
            {
                int a0 = i * PointsPerRing;
                int b0 = (i + 1) * PointsPerRing;
                for (int k = 0; k < PointsPerRing; k++)
                {
                    int k2 = (k + 1) % PointsPerRing;
                    mesh.Indices.Add(a0 + k); mesh.Indices.Add(b0 + k); mesh.Indices.Add(b0 + k2);
                    mesh.Indices.Add(a0 + k); mesh.Indices.Add(b0 + k2); mesh.Indices.Add(a0 + k2);
                }
            }
        }

        /// <summary>
        /// <b>外阴影</b>：ReGlass 的 <c>exp(-|d|*inSize.y/expand) * 0.6 * factor</c>，
        /// 画成一层<b>黑色叠暗</b>（黑纹理 + 顶点 alpha）。轮廓外 ~6 倍 expand 衰减到看不见。
        /// </summary>
        /// <param name="mesh">输出（会被清空）。</param>
        /// <param name="expand">扩散（像素，ReGlass 默认 18.2）。</param>
        /// <param name="factor">强度（ReGlass 默认 0.208）。</param>
        /// <param name="offsetY">阴影 Y 偏移（像素，向下为正；ReGlass 默认 2.0）。</param>
        public static void BuildShadow(GlassMesh mesh, float left, float top, float width, float height,
                                       float radius, float expand, float factor, float offsetY,
                                       float screenWidth, float screenHeight)
        {
            mesh.Clear();
            if (factor <= 0.0001f || width <= 0f || height <= 0f || screenWidth <= 0f || screenHeight <= 0f) return;

            float r = Min(radius, Min(width, height) * 0.5f);
            float span = expand * 6f;
            if (span <= 0f) span = 1f;

            // 环形带**向外**扩展：最内环在轮廓上（d=0，阴影最强），往外每一环越远越淡。
            // 用平方曲线把环往轮廓集中 —— exp() 衰减在近边缘处变化最快。
            // 注意折射层是**不透明**的（覆盖面板），所以阴影必须画在轮廓**外**才不会被盖掉。
            for (int i = 0; i < ShadowRings; i++)
            {
                float t = (float)i / (ShadowRings - 1);
                float d = span * (t * t);

                for (int k = 0; k < PointsPerRing; k++)
                {
                    OutlinePoint(left - d, top - d, width + 2f * d, height + 2f * d,
                        r + d, k, out float px, out float py);

                    // 阴影按 ReGlass 的做法整体下移 offsetY（阴影偏移）。
                    float glass = GlassRefraction.GlassUnitSdf(
                        px, py - offsetY, left, top, width, height, r, screenHeight,
                        out _, out _);

                    float a = GlassRefraction.ShadowAlpha(glass, screenHeight, expand, factor);
                    float u = px / screenWidth, v = py / screenHeight;
                    mesh.AddVertex(px, py, u, v, u, v, u, v, (byte)Math.Round(Clamp01(a) * 255f));
                }
            }

            for (int i = 0; i < ShadowRings - 1; i++)
            {
                int a0 = i * PointsPerRing;
                int b0 = (i + 1) * PointsPerRing;
                for (int k = 0; k < PointsPerRing; k++)
                {
                    int k2 = (k + 1) % PointsPerRing;
                    mesh.Indices.Add(a0 + k); mesh.Indices.Add(b0 + k); mesh.Indices.Add(b0 + k2);
                    mesh.Indices.Add(a0 + k); mesh.Indices.Add(b0 + k2); mesh.Indices.Add(a0 + k2);
                }
            }
        }

        /// <summary>
        /// 圆角矩形轮廓上的第 <paramref name="k"/> 个点（顺时针，从左上角的 180° 开始）。
        ///
        /// <para>每块「弧 + 直边」固定 <see cref="CornerSegments"/> + <see cref="EdgeSegments"/> 个点，
        /// 所以不同 inset 的轮廓上同号点<b>一一对应</b>，可以直接用四边形连接 ——
        /// 这是环形带能保持拓扑稳定的前提。</para>
        /// </summary>
        private static void OutlinePoint(float x, float y, float w, float h, float rad,
                                        int k, out float px, out float py)
        {
            const int blockLen = CornerSegments + EdgeSegments;
            int corner = k / blockLen;
            int j = k - corner * blockLen;

            if (j < CornerSegments)
            {
                float start = corner == 0 ? 180f : corner == 1 ? 270f : corner == 2 ? 0f : 90f;
                float a = (start + 90f * j / CornerSegments) * (float)Math.PI / 180f;
                float ccx = corner == 0 || corner == 3 ? x + rad : x + w - rad;
                float ccy = corner == 0 || corner == 1 ? y + rad : y + h - rad;
                px = ccx + (float)Math.Cos(a) * rad;
                py = ccy + (float)Math.Sin(a) * rad;
                return;
            }

            float u = (float)(j - CornerSegments) / EdgeSegments;
            float x0, y0, x1, y1;
            switch (corner)
            {
                case 0: x0 = x + rad; y0 = y; x1 = x + w - rad; y1 = y; break;            // 上边
                case 1: x0 = x + w; y0 = y + rad; x1 = x + w; y1 = y + h - rad; break;    // 右边
                case 2: x0 = x + w - rad; y0 = y + h; x1 = x + rad; y1 = y + h; break;    // 下边
                default: x0 = x; y0 = y + h - rad; x1 = x; y1 = y + rad; break;           // 左边
            }

            px = x0 + (x1 - x0) * u;
            py = y0 + (y1 - y0) * u;
        }

        private static float Min(float a, float b) => a < b ? a : b;
        private static float Max(float a, float b) => a > b ? a : b;
        private static float Clamp(float v, float lo, float hi) => v < lo ? lo : (v > hi ? hi : v);
        private static float Clamp01(float v) => v < 0f ? 0f : (v > 1f ? 1f : v);
    }
}