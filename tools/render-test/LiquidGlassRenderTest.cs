using System;
using System.Collections.Generic;
using System.IO;
using CuRmlGUI.Render;
using SkiaSharp;

namespace CuRmlGUI.RenderTest
{
    /// <summary>
    /// 库级回归：<b>液态玻璃到底有没有把背景折射出来</b> —— 一张画出来的图，逐像素断言。
    ///
    /// <para>之前的折射测试只验了公式（<see cref="GlassRefraction"/>），没有验「网格画出来长什么样」。
    /// 公式对、UV 烘错，画面依然是平的。所以这里把 <see cref="GlassMeshBuilder"/> 生成的
    /// <b>同一份网格</b>（游戏里也是它）做软件光栅化：逐三角形重心插值 UV → 双线性采样背景。</para>
    ///
    /// <para><b>怎么量。</b>背景图的 R 通道编码「源 x 坐标」、G 通道编码「源 y 坐标」
    /// （<c>R = x/(W-1)*255</c>）。于是任何一次采样都能把「它到底采了背景的哪个位置」读回来，
    /// 精度 ±0.4px。断言就变成：</para>
    /// <list type="bullet">
    /// <item>面板中心：读到的是<b>同一位置</b>（平玻璃，没折射）；</item>
    /// <item>左/上/右/下边缘：读到的是<b>朝面板内部偏移</b>的位置（方向正确，不会往外翻），
    ///   且偏移量与 <see cref="GlassRefraction.ReGlassDisplacement"/> 的解析值一致（±4px）；</item>
    /// <item><b>色散</b>：同一边缘点用 R / G / B 三套 UV 各栅格化一次，红通道偏移最大、
    ///   蓝最小（ReGlass 的 <c>NR=0.985 / NG=1.000 / NB=1.015</c>）—— 这是边缘彩边的来源；</item>
    /// <item>离边缘超过厚度：回到同一位置（中心必须是干净的）；</item>
    /// <item>高光边：<b>只在朝向光源的左上角</b>亮，背光边（底边）几乎不亮（环境底光 = 0），
    ///   上边缘比角上弱 —— 高光不能铺满一圈，否则是白描边不是玻璃；且光带<b>很窄</b>
    ///   （4px 内衰减完），是贴着边缘的反光细线而不是一层白描边；</item>
    /// <item><b>胶囊形</b>：圆角 = min(宽,高)/2，锐角拐角处没有顶点（拐角被磨圆了）；</item>
    /// <item><b>外阴影</b>：阴影网格确实延伸到面板轮廓<b>之外</b>，且那里 alpha 非零。</item>
    /// </list>
    /// <para>同时输出 PNG：<c>liquid-glass-refraction.png</c>（G/中性通道折射）与
    /// <c>liquid-glass-full.png</c>（折射 + 高光边）。</para>
    /// </summary>
    internal static class LiquidGlassRenderTest
    {
        private const int W = 640;
        private const int H = 360;

        // 被测面板：放在画面中间。液态档圆角 = 胶囊形 = min(宽,高)/2 = 70（ReGlass 的
        // cornerRadiusPx = 0.5*min(w,h)）；厚度用库默认的「自动」= 短边一半 = 69px
        // （ResolveThickness 的 requested=0 分支，夹到 min/2-1）—— 带盖到中心，整面成透镜；
        // 折射率 1.4（ReGlass defaultRefFactor）。
        private const float PLeft = 170f, PTop = 110f, PWidth = 300f, PHeight = 140f;
        private const float PRadius = 70f;
        private const float PIndex = 1.4f;

        public static int Run(bool flip, string fontPath, string family)
        {
            int failures = 0;
            Console.WriteLine($"\n=== LiquidGlassRenderTest / 折射实画 (flip={flip}) ===");

            byte[] backdrop = MakeBackdrop(W, H);

            var mesh = new GlassMesh();
            float thickness = GlassMeshBuilder.ResolveThickness(PWidth, PHeight, 0f);
            float strength = GlassRefraction.DefaultStrength;      // 0.12，位移在 ReGlassDisplacement 里乘屏幕高
            GlassMeshBuilder.BuildLiquid(mesh, PLeft, PTop, PWidth, PHeight, PRadius,
                thickness, PIndex, W, H, strength: strength);

            // —— 1) 拓扑 ——
            int expectVerts = GlassMeshBuilder.RingSteps * GlassMeshBuilder.PointsPerRing + 1;
            failures += Check(mesh.VertexCount == expectVerts,
                $"拓扑：顶点数 = {expectVerts}（实际 {mesh.VertexCount}）");
            failures += Check(mesh.Indices.Count % 3 == 0 && mesh.Indices.Count > 0,
                $"拓扑：索引数是 3 的倍数（{mesh.Indices.Count}）");
            failures += Check(mesh.HasDispersion && mesh.RedUvs.Count == mesh.Uvs.Count
                              && mesh.BlueUvs.Count == mesh.Uvs.Count,
                "色散：R/B 三套 UV 与 G 一一对应");

            int maxIndex = 0;
            for (int i = 0; i < mesh.Indices.Count; i++) if (mesh.Indices[i] > maxIndex) maxIndex = mesh.Indices[i];
            failures += Check(maxIndex < mesh.VertexCount, "拓扑：索引不越界");

            // —— 2) 画出来（三通道各自用本通道 UV 栅格化）——
            byte[] glassG = (byte[])backdrop.Clone();
            Rasterize(mesh, mesh.Uvs, backdrop, W, H, glassG);
            byte[] glassR = (byte[])backdrop.Clone();
            Rasterize(mesh, mesh.RedUvs, backdrop, W, H, glassR);
            byte[] glassB = (byte[])backdrop.Clone();
            Rasterize(mesh, mesh.BlueUvs, backdrop, W, H, glassB);

            var rim = new GlassMesh();
            // 用与 GpuGlassLayer 运行时的同一组默认值（光带宽度 / 硬度），
            // 免得测试断言的是「宽亮带」而游戏里画的是「细反光」。
            GlassMeshBuilder.BuildRim(rim, PLeft, PTop, PWidth, PHeight, PRadius, 1f, W, H,
                GlassRefraction.DefaultRimRange, GlassRefraction.DefaultRimHardness);
            byte[] fullPixels = (byte[])glassG.Clone();
            Rasterize(rim, rim.Uvs, backdrop, W, H, fullPixels);

            var shadow = new GlassMesh();
            GlassMeshBuilder.BuildShadow(shadow, PLeft, PTop, PWidth, PHeight, PRadius,
                GlassRefraction.DefaultShadowExpand, GlassRefraction.DefaultShadowFactor,
                GlassRefraction.DefaultShadowOffsetY, W, H);

            SavePng(glassG, "liquid-glass-refraction.png");
            SavePng(fullPixels, "liquid-glass-full.png");

            // —— 3) 中心 = 平玻璃（恒等映射），且三通道一致 ——
            float cx = PLeft + PWidth * 0.5f, cy = PTop + PHeight * 0.5f;
            failures += Near(cx, cy, cx, cy, glassG, 1.5f, "中心：采样点 = 自身（没折射）");
            failures += Near(cx, cy, cx, cy, glassR, 1.5f, "中心：R 通道 = 自身");
            failures += Near(cx, cy, cx, cy, glassB, 1.5f, "中心：B 通道 = 自身");

            // 离边缘超过厚度（但不在正中）的位置也必须恒等：平玻璃区域要干净。
            // 自动厚度 = 短边一半 69px，而胶囊中心线上的深度恒为半高 70px ≥ 厚度，
            // 所以取直边段（x = PLeft+100）探测 —— 它的最近边界是上下边，深度 70 > 69。
            failures += Near(PLeft + 100f, cy, PLeft + 100f, cy,
                             glassG, 1.5f, "厚度之外：采样点 = 自身（无折射）");

            // —— 4) 四边：朝内偏移，且量与解析场一致（G/中性通道）——
            // 探测深度 3px：在强折射带内，又避开了掠射极限 0~2px 处顶点稀疏插值最粗的区域。
            const float depth = 3f;

            failures += Band(glassG, PLeft + depth, cy, -1f, 0f, thickness, strength, depth,
                "左边缘：朝内(右)折射");
            failures += Band(glassG, PLeft + PWidth - depth, cy, 1f, 0f, thickness, strength, depth,
                "右边缘：朝内(左)折射");
            failures += Band(glassG, cx, PTop + depth, 0f, -1f, thickness, strength, depth,
                "上边缘：朝内(下)折射");
            failures += Band(glassG, cx, PTop + PHeight - depth, 0f, 1f, thickness, strength, depth,
                "下边缘：朝内(上)折射");

            // —— 5) 色散：同一边缘点，R 偏移 > G 偏移 > B 偏移（ReGlass 的 NR/NG/NB）——
            // (a) 精确版：直接读网格上边缘顶点的三套 UV（源 y 坐标 = uv.v × 屏幕高）。
            //     这是色散被烘进网格的**确切**证据，不受 8-bit 读回量化影响。
            float topV = FindNearV(mesh, cx, PTop, out float topRv, out float topBv);
            failures += Check(topRv > topV + 1e-4f && topV > topBv + 1e-4f,
                $"色散(网格UV)：上边缘顶点 源y R({topRv * H:0.0}) > G({topV * H:0.0}) > B({topBv * H:0.0})");

            // (b) 渲染版：R 通道确实比 G 更往内偏（渲染出的图里能看见红往外推）。
            //     注意 8-bit 编码一步 ≈ 2.8px（719/255），而 R−G 在这里只有 1~2px，
            //     单点比较会被量化整个吃掉（曾出现 R、G 解到同一个字节）。所以沿垂直方向
            //     取一段（2..10px 深度）求均值：量化是斜坡上的均匀舍入，均值仍能还原真实差值。
            float syR = MeanSourceY(glassR, (int)cx, (int)PTop + 2, (int)PTop + 10);
            float syG = MeanSourceY(glassG, (int)cx, (int)PTop + 2, (int)PTop + 10);
            float syB = MeanSourceY(glassB, (int)cx, (int)PTop + 2, (int)PTop + 10);
            failures += Check(syR > syG + 0.3f, $"色散(渲染)：上边缘源 y 均值 R({syR:0.0}) > G({syG:0.0})");
            failures += Check(syG >= syB - 0.3f, $"色散(渲染)：B 不反超 G（G {syG:0.0} vs B {syB:0.0}）");

            // —— 5b) 色散只在边缘、中间（拉伸区）为零 ——
            //     回归守卫：之前把色散乘在**整个**位移上，中间的按形状拉伸也被乘了
            //     1.105/0.895 → 整块面板都出彩边（用户报「色散写得非常奇怪」）。
            //     真实玻璃的彩虹只在光弯得最狠的边缘出现，平坦的中间面没有。
            //     单独建一个「薄厚度(13.15) + 拉伸(0.15)」网格：取厚度带外、拉伸位移
            //     明显的点 (cx+75, cy)，它的 R/G/B 必须重合；边缘点必须分离。
            var midMesh = new GlassMesh();
            GlassMeshBuilder.BuildLiquid(midMesh, PLeft, PTop, PWidth, PHeight, PRadius,
                GlassRefraction.DefaultThickness, PIndex, W, H,
                strength: GlassRefraction.DefaultStrength, stretchK: GlassRefraction.DefaultStretchK);
            float midV = FindNearV(midMesh, cx + 75f, cy, out float midR, out float midB);
            float edgeV = FindNearV(midMesh, cx, PTop, out float edgeR, out float edgeB);
            float midDx = Math.Abs(midR - midV) * H, midDb = Math.Abs(midB - midV) * H;
            float edgeDx = Math.Abs(edgeR - edgeV) * H, edgeDb = Math.Abs(edgeB - edgeV) * H;
            failures += Check(midDx < 0.2f && midDb < 0.2f,
                $"色散(中间)：厚度带外拉伸区 R/B 与 G 重合（ΔR {midDx:0.00}px / ΔB {midDb:0.00}px）");
            failures += Check(edgeDx > 0.5f || edgeDb > 0.5f,
                $"色散(边缘)：边缘点三通道分离（ΔR {edgeDx:0.0}px / ΔB {edgeDb:0.0}px）");

            // —— 6) 高光边：只在朝向光源的<b>左上角</b>亮，其余位置几乎不亮（环境底光 = 0）。
            //    高光一旦铺满一圈就是「白描边」而不是玻璃，所以这里只要求角上有亮边、背光边不亮。
            float rimCorner = RimAlphaAt(rim, PLeft + PRadius * 0.293f, PTop + PRadius * 0.293f);
            float rimTop = RimAlphaAt(rim, cx, PTop + 1f);
            float rimBack = RimAlphaAt(rim, cx, PTop + PHeight - 1f);
            failures += Check(rimCorner > 100f,
                $"高光边：左上角最亮（{rimCorner:0}）");
            failures += Check(rimBack < 5f,
                $"高光边：背光（底边）几乎不亮（{rimBack:0}）");
            failures += Check(rimTop < rimCorner * 0.6f,
                $"高光边：上边缘比左上角弱（上 {rimTop:0} vs 角 {rimCorner:0}）");

            // 液态档默认厚度必须是「边缘带」（ReGlass 13.15px），不是盖到中心的透镜厚度。
            // 否则整面都在折射带内 → 中间也是最大位移 → 看起来是放大镜而不是液态玻璃。
            float autoThick = GlassMeshBuilder.ResolveThickness(PWidth, PHeight, 0f);
            float defThick = GlassMeshBuilder.ResolveThickness(PWidth, PHeight, GlassRefraction.DefaultThickness);
            failures += Check(defThick < autoThick * 0.5f,
                $"液态档默认厚度 {defThick:0.##}px 是边缘带（自动透镜值 {autoThick:0.##}px）");
            // 光带要窄——从边缘往里 4px，高光权重应已衰减到很低：贴着边缘的反光细线，
            // 不是一层白描边。直接断言 FresnelAlpha（避免 RimAlphaAt 的 3px 取样半径
            // 把内侧更亮的顶点带进来）。ReGlass 的宽亮带在同处仍有 ~0.196。
            float f4 = GlassRefraction.FresnelAlpha(
                -4f / H, H, GlassRefraction.DefaultRimRange, GlassRefraction.DefaultRimHardness, 1f, 1f);
            failures += Check(f4 < 0.10f,
                $"高光边：4px 处权重已衰减到 {f4:0.000}（细线而非一层白边）");

            // —— 7) 胶囊形：圆角 = min(宽,高)/2，锐角拐角被磨圆（该处没有顶点）——
            failures += Check(MinCornerVertexDistance(PLeft, PTop, PRadius, mesh) > 5f,
                "胶囊形：锐角拐角处无顶点（圆角 = min(宽,高)/2）");

            // —— 8) 外阴影：阴影网格延伸到面板轮廓之外，且那里 alpha 非零 ——
            float outsideLeft = PLeft - 6f;   // 面板左轮廓外 6px
            float sa = ShadowAlphaAt(shadow, outsideLeft, cy);
            failures += Check(sa > 0f, $"外阴影：左轮廓外 6px 有暗影（alpha={sa:0}）");
            float saDeep = ShadowAlphaAt(shadow, PLeft - 60f, cy);   // 60px 外应几乎消失
            failures += Check(saDeep < sa, $"外阴影：离轮廓越远越淡（6px={sa:0} > 60px={saDeep:0}）");

            // —— 9) 径向凸透镜（中心放大、边缘无缝）——
            // 用户实测 ReGlass 边缘折射是「边缘放大、中心正常」（放大镜反了）。
            // 凸透镜应该：中心附近采样点向面板中心收（放大背景），边缘无缝（恒等）。
            failures += RunLensChecks();

            Console.WriteLine(failures == 0 ? "  ALL LIQUID RENDER CHECKS PASSED" : $"  {failures} LIQUID RENDER CHECK(S) FAILED");
            return failures;
        }

        /// <summary>
        /// 径向凸透镜专项：中心放大、边缘无缝、位移始终朝内。
        /// <para>凸透镜模型 <c>s(r)=1−k(1−r/R)</c>，采样点 <c>q=c+(p−c)·s</c>。</para>
        /// </summary>
        private static int RunLensChecks()
        {
            int failures = 0;
            const float k = 0.25f;   // 默认凸/凹强度（用户嫌 0.12 太小）
            float cx = PLeft + PWidth * 0.5f, cy = PTop + PHeight * 0.5f;
            float maxDepth = Math.Min(PWidth, PHeight) * 0.5f;

            // 用凸透镜网格栅格化一张图。
            var mesh = new GlassMesh();
            float thickness = GlassMeshBuilder.ResolveThickness(PWidth, PHeight, 0f);
            GlassMeshBuilder.BuildLiquid(mesh, PLeft, PTop, PWidth, PHeight, PRadius,
                thickness, PIndex, W, H, strength: GlassRefraction.DefaultStrength,
                lensK: k, lensMode: GlassRefraction.GlassLensMode.Convex);
            byte[] g = (byte[])backdropRef().Clone();
            Rasterize(mesh, mesh.Uvs, backdropRef(), W, H, g);

            // —— 凸透镜：中心放大 ——
            const float probe = 8f;
            float px = cx, py = cy + probe;
            float depth = maxDepth - probe;   // 中心正下方 probe 处的 SDF 深度
            GlassRefraction.RadialLensDisplacement(px, py, cx, cy, depth, maxDepth, k,
                GlassRefraction.GlassLensMode.Convex, out float ox, out float oy);
            // 中心下方：位移朝内（朝上，oy<0），采样点 q = p + (ox,oy) 在 p 上方（更靠中心）。
            failures += Check(oy < -0.5f, $"凸透镜：中心下方 {probe}px 位移朝内(上) oy={oy:0.0}（放大背景）");
            failures += Check(Math.Abs(ox) < 0.01f, $"凸透镜：中心正下方无水平位移 ox={ox:0.0}");
            // 采样点确实在面板内更靠中心的位置（比 p 更靠上）。
            float wantY = py + oy;
            failures += Check(wantY < py, $"凸透镜：采样点比原位置更靠中心 (wantY={wantY:0.0} < {py:0.0})");

            // —— 凹透镜：中心缩小 —— 同一位置位移朝外（朝下，oy>0）。
            GlassRefraction.RadialLensDisplacement(px, py, cx, cy, depth, maxDepth, k,
                GlassRefraction.GlassLensMode.Concave, out float cox, out float coy);
            failures += Check(coy > 0.5f, $"凹透镜：中心下方 {probe}px 位移朝外(下) oy={coy:0.0}（缩小背景）");
            float cwantY = py + coy;
            failures += Check(cwantY > py, $"凹透镜：采样点比原位置更靠外 (wantY={cwantY:0.0} > {py:0.0})");

            // —— 边缘：轮廓上严格无缝（s=1，无跳变）—— 球体模型 s=1−k·sqrt(dr)，dr=0 → s=1。
            //    但紧贴轮廓内侧放大率发散（sqrt 导数），边缘强烈压缩 —— 这正是球体 vs 小山包的区别。
            float ex = PLeft + 0.5f, ey = cy;
            GlassRefraction.RadialLensDisplacement(PLeft, ey, cx, cy, 0f, maxDepth, k,
                GlassRefraction.GlassLensMode.Convex, out float zox, out float zoy);
            float zeroDisp = (float)Math.Sqrt(zox * zox + zoy * zoy);
            failures += Check(zeroDisp < 1e-4f, $"凸透镜：轮廓上严格无缝（depth=0 位移 {zeroDisp:0.00}px ≈ 0）");
            GlassRefraction.RadialLensDisplacement(PLeft, ey, cx, cy, 0f, maxDepth, k,
                GlassRefraction.GlassLensMode.Concave, out float czox, out float czoy);
            float czeroDisp = (float)Math.Sqrt(czox * czox + czoy * czoy);
            failures += Check(czeroDisp < 1e-4f, $"凹透镜：轮廓上严格无缝（depth=0 位移 {czeroDisp:0.00}px ≈ 0）");

            // 边缘压缩：0.5px 深度处位移应显著 >0（球体边缘压扁），而不是「恢复到正常」的≈0。
            GlassRefraction.RadialLensDisplacement(ex, ey, cx, cy, 0.5f, maxDepth, k,
                GlassRefraction.GlassLensMode.Convex, out float eox, out float eoy);
            float edgeDisp = (float)Math.Sqrt(eox * eox + eoy * eoy);
            failures += Check(edgeDisp > 1f, $"凸透镜：边缘压扁（0.5px 处位移 {edgeDisp:0.0}px > 1px，球体边缘压缩）");
            GlassRefraction.RadialLensDisplacement(ex, ey, cx, cy, 0.5f, maxDepth, k,
                GlassRefraction.GlassLensMode.Concave, out float ceox, out float ceoy);
            float cEdgeDisp = (float)Math.Sqrt(ceox * ceox + ceoy * ceoy);
            failures += Check(cEdgeDisp > 1f, $"凹透镜：边缘压扁（0.5px 处位移 {cEdgeDisp:0.0}px > 1px，球体边缘压缩）");

            // —— 位移处处朝内：面板四个象限的多个点，q 与中心连线方向与 p 相同（未越过中心）——
            int allInward = 0, total = 0;
            foreach (float fx in new[] { PLeft + 40f, cx, PLeft + PWidth - 40f })
                foreach (float fy in new[] { PTop + 40f, cy, PTop + PHeight - 40f })
                {
                    float ddx = fx - cx, ddy = fy - cy;
                    if (Math.Abs(ddx) < 1f && Math.Abs(ddy) < 1f) continue;
                    float fglass = GlassRefraction.GlassUnitSdf(
                        fx, fy, PLeft, PTop, PWidth, PHeight, PRadius, H, out float fgnx, out float fgny);
                    float fdepth = -fglass * H;
                    GlassRefraction.RadialLensDisplacement(fx, fy, cx, cy, fdepth, maxDepth, k,
                        GlassRefraction.GlassLensMode.Convex, out float tx, out float ty);
                    // 采样点相对中心的向量应仍在 p 的方向（未越过中心、未翻到外侧）。
                    float qx = fx + tx - cx, qy = fy + ty - cy;
                    bool sameDir = qx * ddx + qy * ddy > 0f;
                    bool closer = (qx * qx + qy * qy) < (ddx * ddx + ddy * ddy);
                    if (sameDir && closer) allInward++;
                    total++;
                }
            failures += Check(allInward == total,
                $"凸透镜：全部 {total} 个采样点朝内且更靠中心（实际 {allInward}/{total}）");

            // —— 渲染验证：中心下方点实际读到的源 y 比自身更靠中心（放大）——
            //    用编码图读回。中心正下方 probe 处读到的源 y 应 < 自身 y。
            float gotY = ReadY(g, (int)px, (int)py);
            failures += Check(gotY < py - 0.5f,
                $"凸透镜(渲染)：中心下方 ({px:0},{py:0}) 读到源 y={gotY:0.0} < {py:0.0}（放大）");

            return failures;
        }

        /// <summary>
        /// 在 <paramref name="px"/>/<paramref name="py"/> 处读回「实际采到的源坐标」，
        /// 与 <see cref="GlassRefraction"/> 的解析场比较，并检查偏移方向朝面板内部。
        /// </summary>
        private static int Band(byte[] rendered, float px, float py,
                                float nx, float ny, float thickness, float strength,
                                float depth, string name)
        {
            int failures = 0;

            // 解析场：与运行时完全同一个函数（玻璃单位 SDF + 各向异性位移）。
            float glass = GlassRefraction.GlassUnitSdf(
                px, py, PLeft, PTop, PWidth, PHeight, PRadius, H, out float gnx, out float gny);
            GlassRefraction.ReGlassDisplacement(
                glass, gnx, gny, thickness, PIndex, strength, W, H, out float ox, out float oy);
            float wantX = px + ox, wantY = py + oy;

            bool inward = (nx != 0f) ? Math.Sign(ox) == -Math.Sign(nx) : Math.Sign(oy) == -Math.Sign(ny);
            failures += Check(inward, $"{name}：偏移方向朝内（offset=({ox:0.0},{oy:0.0})）");
            failures += Check(Math.Abs(ox) + Math.Abs(oy) > 2f,
                $"{name}：位移够大（{Math.Abs(ox) + Math.Abs(oy):0.0}px）");
            failures += Near(wantX, wantY, px, py, rendered, 4f, name + "：实际采样点与解析场一致");

            return failures;
        }

        private static int Near(float wantSrcX, float wantSrcY, float atX, float atY,
                                byte[] rendered, float tolerance, string name)
        {
            int ix = (int)atX, iy = (int)atY;
            if (ix < 0 || iy < 0 || ix >= W || iy >= H) return 1;

            Decode(rendered, ix, iy, out float gotX, out float gotY);
            Decode(backdropRef(), (int)wantSrcX, (int)wantSrcY, out float expX, out float expY);

            float dx = Math.Abs(gotX - expX), dy = Math.Abs(gotY - expY);
            bool ok = dx <= tolerance && dy <= tolerance;
            Console.WriteLine($"  [{(ok ? "PASS" : "FAIL")}] {name}: 采到 ({gotX:0.0},{gotY:0.0})，期望 ({expX:0.0},{expY:0.0})");
            return ok ? 0 : 1;
        }

        private static byte[] _backdropCache;
        private static byte[] backdropRef()
        {
            if (_backdropCache == null) _backdropCache = MakeBackdrop(W, H);
            return _backdropCache;
        }

        private static float ReadY(byte[] px, int x, int y)
        {
            Decode(px, x, y, out _, out float sy);
            return sy;
        }

        /// <summary>
        /// 在 <paramref name="x"/> 上取 <paramref name="y0"/>..<paramref name="y1"/>（含）的
        /// 「采到的源 y」均值。用于跨过 8-bit 编码的量化台阶（一步 ≈ 2.8px）。
        /// </summary>
        private static float MeanSourceY(byte[] px, int x, int y0, int y1)
        {
            float sum = 0f;
            int n = 0;
            for (int y = y0; y <= y1; y++) { sum += ReadY(px, x, y); n++; }
            return n > 0 ? sum / n : 0f;
        }

        /// <summary>
        /// 找网格里最接近 <paramref name="px"/>/<paramref name="py"/> 的顶点，
        /// 返回它的 G 通道源 y（uv.v × 屏幕高），并带出 R / B 通道的源 y —— 用于验证色散。
        /// </summary>
        private static float FindNearV(GlassMesh mesh, float px, float py,
                                          out float redV, out float blueV)
        {
            int best = -1;
            float bestD = float.MaxValue;
            for (int i = 0; i < mesh.VertexCount; i++)
            {
                float dx = mesh.Positions[2 * i] - px;
                float dy = mesh.Positions[2 * i + 1] - py;
                float d = dx * dx + dy * dy;
                if (d < bestD) { bestD = d; best = i; }
            }
            redV = mesh.RedUvs[2 * best + 1];
            blueV = mesh.BlueUvs[2 * best + 1];
            return mesh.Uvs[2 * best + 1];
        }

        /// <summary>把背景图的 R/G 通道解码成「源坐标」。</summary>
        private static void Decode(byte[] px, int x, int y, out float sx, out float sy)
        {
            int i = (y * W + x) * 4;
            sx = px[i] / 255f * (W - 1);
            sy = px[i + 1] / 255f * (H - 1);
        }

        /// <summary>
        /// 背景图：R 编码 x、G 编码 y（可反解坐标），B 用 12px 棋盘格做高频纹理
        /// （让折射在视觉上一眼可见，同时不干扰 R/G 的断言）。
        /// </summary>
        private static byte[] MakeBackdrop(int w, int h)
        {
            var px = new byte[w * h * 4];
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    int i = (y * w + x) * 4;
                    px[i] = (byte)Math.Round(x / (float)(w - 1) * 255f);
                    px[i + 1] = (byte)Math.Round(y / (float)(h - 1) * 255f);
                    px[i + 2] = ((x / 12 + y / 12) % 2 == 0) ? (byte)235 : (byte)30;
                    px[i + 3] = 255;
                }
            }
            return px;
        }

        /// <summary>
        /// 软件光栅化：逐三角形重心插值 UV（与 GPU 的线性插值一致），双线性采样背景，按顶点 alpha 混合。
        /// <paramref name="uvs"/> 是本趟用的 UV 列表（G 用 <see cref="GlassMesh.Uvs"/>，R/B 用各自通道）。
        /// </summary>
        private static void Rasterize(GlassMesh mesh, List<float> uvs, byte[] src, int w, int h, byte[] dst)
        {
            for (int t = 0; t < mesh.Indices.Count; t += 3)
            {
                int i0 = mesh.Indices[t], i1 = mesh.Indices[t + 1], i2 = mesh.Indices[t + 2];

                double x0 = mesh.Positions[2 * i0], y0 = mesh.Positions[2 * i0 + 1];
                double x1 = mesh.Positions[2 * i1], y1 = mesh.Positions[2 * i1 + 1];
                double x2 = mesh.Positions[2 * i2], y2 = mesh.Positions[2 * i2 + 1];

                double area = (x1 - x0) * (y2 - y0) - (x2 - x0) * (y1 - y0);
                if (Math.Abs(area) < 1e-9) continue;

                int minX = (int)Math.Floor(Math.Min(x0, Math.Min(x1, x2)));
                int maxX = (int)Math.Ceiling(Math.Max(x0, Math.Max(x1, x2)));
                int minY = (int)Math.Floor(Math.Min(y0, Math.Min(y1, y2)));
                int maxY = (int)Math.Ceiling(Math.Max(y0, Math.Max(y1, y2)));
                if (minX < 0) minX = 0;
                if (minY < 0) minY = 0;
                if (maxX > w - 1) maxX = w - 1;
                if (maxY > h - 1) maxY = h - 1;

                double u0 = uvs[2 * i0], v0 = uvs[2 * i0 + 1];
                double u1 = uvs[2 * i1], v1 = uvs[2 * i1 + 1];
                double u2 = uvs[2 * i2], v2 = uvs[2 * i2 + 1];
                double a0 = mesh.Alphas[i0] / 255.0, a1 = mesh.Alphas[i1] / 255.0, a2 = mesh.Alphas[i2] / 255.0;

                for (int y = minY; y <= maxY; y++)
                {
                    for (int x = minX; x <= maxX; x++)
                    {
                        double px = x + 0.5, py = y + 0.5;

                        double w1 = ((px - x0) * (y2 - y0) - (py - y0) * (x2 - x0)) / area;
                        double w2 = ((x1 - x0) * (py - y0) - (y1 - y0) * (px - x0)) / area;
                        double w0 = 1.0 - w1 - w2;

                        const double eps = 1e-6;
                        if (w0 < -eps || w1 < -eps || w2 < -eps) continue;

                        double u = w0 * u0 + w1 * u1 + w2 * u2;
                        double v = w0 * v0 + w1 * v1 + w2 * v2;
                        double a = w0 * a0 + w1 * a1 + w2 * a2;
                        if (a <= 0.002) continue;

                        Bilinear(src, w, h, (float)(u * w), (float)(v * h),
                                 out byte sr, out byte sg, out byte sb);

                        int di = (y * w + x) * 4;
                        dst[di] = Blend(dst[di], sr, a);
                        dst[di + 1] = Blend(dst[di + 1], sg, a);
                        dst[di + 2] = Blend(dst[di + 2], sb, a);
                    }
                }
            }
        }

        private static byte Blend(byte under, byte over, double alpha)
        {
            double v = over * alpha + under * (1.0 - alpha);
            return (byte)Math.Round(Math.Max(0, Math.Min(255, v)));
        }

        /// <summary>双线性采样（像素中心在 +0.5，边界钳制）。</summary>
        private static void Bilinear(byte[] px, int w, int h, float sx, float sy,
                                     out byte r, out byte g, out byte b)
        {
            float fx = sx - 0.5f, fy = sy - 0.5f;
            int x0 = (int)Math.Floor(fx), y0 = (int)Math.Floor(fy);
            float tx = fx - x0, ty = fy - y0;

            int x1 = x0 + 1, y1 = y0 + 1;
            x0 = Clamp(x0, 0, w - 1); x1 = Clamp(x1, 0, w - 1);
            y0 = Clamp(y0, 0, h - 1); y1 = Clamp(y1, 0, h - 1);

            r = Lerp2(px, w, x0, y0, x1, y1, tx, ty, 0);
            g = Lerp2(px, w, x0, y0, x1, y1, tx, ty, 1);
            b = Lerp2(px, w, x0, y0, x1, y1, tx, ty, 2);
        }

        private static byte Lerp2(byte[] px, int w, int x0, int y0, int x1, int y1, float tx, float ty, int c)
        {
            float top = px[(y0 * w + x0) * 4 + c] * (1 - tx) + px[(y0 * w + x1) * 4 + c] * tx;
            float bot = px[(y1 * w + x0) * 4 + c] * (1 - tx) + px[(y1 * w + x1) * 4 + c] * tx;
            return (byte)Math.Round(top * (1 - ty) + bot * ty);
        }

        /// <summary>读网格在某个屏幕位置附近的插值 alpha（用于「亮边存在」这类方向性断言）。</summary>
        private static float RimAlphaAt(GlassMesh mesh, float px, float py)
        {
            float best = 0f;
            for (int i = 0; i < mesh.VertexCount; i++)
            {
                float dx = mesh.Positions[2 * i] - px;
                float dy = mesh.Positions[2 * i + 1] - py;
                if (dx * dx + dy * dy < 9f)   // 3px 内
                {
                    float a = mesh.Alphas[i];
                    if (a > best) best = a;
                }
            }
            return best;
        }

        private static float ShadowAlphaAt(GlassMesh mesh, float px, float py)
        {
            float best = 0f;
            for (int i = 0; i < mesh.VertexCount; i++)
            {
                float dx = mesh.Positions[2 * i] - px;
                float dy = mesh.Positions[2 * i + 1] - py;
                if (dx * dx + dy * dy < 9f)
                {
                    float a = mesh.Alphas[i];
                    if (a > best) best = a;
                }
            }
            return best;
        }

        /// <summary>到「锐角拐角」(cx,cy) 的最近顶点距离 —— 胶囊形下应大于圆角半径的相当比例。</summary>
        private static float MinCornerVertexDistance(float cx, float cy, float r, GlassMesh mesh)
        {
            float best = float.MaxValue;
            for (int i = 0; i < mesh.VertexCount; i++)
            {
                float dx = mesh.Positions[2 * i] - cx;
                float dy = mesh.Positions[2 * i + 1] - cy;
                float d = (float)Math.Sqrt(dx * dx + dy * dy);
                if (d < best) best = d;
            }
            return best;
        }

        private static int Clamp(int v, int lo, int hi) => v < lo ? lo : (v > hi ? hi : v);

        private static void SavePng(byte[] rgba, string fileName)
        {
            try
            {
                string outDir = Path.Combine(Path.GetTempPath(), "opencode");
                Directory.CreateDirectory(outDir);
                string path = Path.Combine(outDir, fileName);

                var info = new SKImageInfo(W, H, SKColorType.Rgba8888, SKAlphaType.Opaque);
                using (var bmp = new SKBitmap(info))
                {
                    var span = bmp.GetPixels();
                    System.Runtime.InteropServices.Marshal.Copy(rgba, 0, span, rgba.Length);
                    using (var img = SKImage.FromBitmap(bmp))
                    using (var data = img.Encode(SKEncodedImageFormat.Png, 100))
                        File.WriteAllBytes(path, data.ToArray());
                }
                Console.WriteLine($"  PNG saved: {path}");
            }
            catch (Exception e) { Console.WriteLine("  PNG save skipped: " + e.Message); }
        }

        private static int Check(bool ok, string name)
        {
            Console.WriteLine($"  [{(ok ? "PASS" : "FAIL")}] {name}");
            return ok ? 0 : 1;
        }
    }
}
