using System;
using CuRmlGUI.Render;

namespace CuRmlGUI.RenderTest
{
    /// <summary>
    /// 库级回归：<b>液态玻璃的折射场</b>（<see cref="GlassRefraction"/>）必须符合物理与几何直觉。
    ///
    /// <para>这是「液态玻璃」和「磨砂玻璃」的分界线 —— 磨砂靠模糊，液态靠折射。
    /// 折射场算错会得到两种典型失败：「整块玻璃像镜子（位移巨大且无梯度）」或
    /// 「完全没有折射（边缘看起来还是平的）」。所以这里逐条钉死：</para>
    /// <list type="bullet">
    /// <item>SDF：中心距离 = 短半轴、边界外 10px = 10、圆角处 = 对角距离 − 半径；法线朝外；</item>
    /// <item>位移方向恒为<b>朝玻璃内部</b>（−法线）；</item>
    /// <item>位移随深度<b>单调递减</b>，到厚度处<b>精确为 0</b>（中心必须是平玻璃）；</item>
    /// <item>折射率 1 / 强度 0 → 完全无位移（不能有隐性偏移）；</item>
    /// <item>边界极限值 = <c>√(ior²−1) × 强度</c>（斯涅尔定律的解析解，用来防住公式变形）；</item>
    /// <item>整块面板扫描<b>无 NaN</b>。</item>
    /// </list>
    /// </summary>
    internal static class GlassRefractionTest
    {
        public static int Run(bool flip, string fontPath, string family)
        {
            int failures = 0;
            Console.WriteLine($"\n=== GlassRefractionTest / 液态玻璃折射场 (flip={flip}) ===");

            const float left = 100f, top = 50f, w = 200f, h = 100f, r = 20f;

            // —— 1) SDF ——
            float dCenter = GlassRefraction.RoundedRectSdf(left + w / 2f, top + h / 2f, left, top, w, h, r, out float nxC, out float nyC);
            failures += Near(dCenter, -h / 2f, 0.01f, "SDF：中心距离 = −短半轴（−50）");

            float dOut = GlassRefraction.RoundedRectSdf(left - 10f, top + h / 2f, left, top, w, h, r, out float nxL, out float nyL);
            failures += Near(dOut, 10f, 0.01f, "SDF：左边界外 10px 距离 = 10");
            failures += Near(nxL, -1f, 0.001f, "SDF：左边界外法线 = (−1, 0)");
            failures += Near(nyL, 0f, 0.001f, "SDF：左边界外法线的 y = 0");

            GlassRefraction.RoundedRectSdf(left + w / 2f, top - 5f, left, top, w, h, r, out float nxT, out float nyT);
            failures += Check(nxT == 0f && nyT == -1f, "SDF：上边界外法线 = (0, −1)（y 向下）");

            // 左上角顶点：圆心 (left+r, top+r)，距离 = r√2 − r
            float dCorner = GlassRefraction.RoundedRectSdf(left, top, left, top, w, h, r, out float nxK, out float nyK);
            failures += Near(dCorner, (float)(r * Math.Sqrt(2) - r), 0.02f, "SDF：圆角顶点距离 = r√2 − r");
            failures += Near(nxK, -0.7071f, 0.01f, "SDF：圆角顶点法线 X ≈ −0.707");
            failures += Near(nyK, -0.7071f, 0.01f, "SDF：圆角顶点法线 Y ≈ −0.707");

            // —— 2) 位移方向：恒朝内部（−法线）——
            GlassRefraction.EdgeDisplacement(0f, -1f, 0f, 60f, 1.5f, 86f, out float ox, out float oy);
            failures += Check(ox > 0f && Math.Abs(oy) < 1e-4f, "位移：左边缘 → 采样点朝右（玻璃内部）");

            GlassRefraction.EdgeDisplacement(0f, 0f, -1f, 60f, 1.5f, 86f, out float oxT, out float oyT);
            failures += Check(oyT > 0f && Math.Abs(oxT) < 1e-4f, "位移：上边缘 → 采样点朝下（玻璃内部）");

            // —— 3) 边界极限值 = √(ior²−1) × 强度 ——
            float expected = (float)Math.Sqrt(1.5 * 1.5 - 1.0) * 86f;
            GlassRefraction.EdgeDisplacement(0f, -1f, 0f, 60f, 1.5f, 86f, out float oxEdge, out _);
            failures += Near(oxEdge, expected, 1.5f, $"边界位移 = √(ior²−1)×强度（{expected:0.0}px）");

            // —— 4) 单调递减 + 厚度处为 0 ——
            float prev = float.MaxValue;
            bool monotonic = true, positive = true;
            for (int i = 0; i <= 20; i++)
            {
                float depth = 60f * i / 20f;
                GlassRefraction.EdgeDisplacement(-depth, -1f, 0f, 60f, 1.5f, 86f, out float oxI, out _);
                if (oxI > prev + 0.001f) monotonic = false;
                if (oxI < -0.001f) positive = false;
                prev = oxI;
            }
            failures += Check(monotonic, "位移随深度单调递减（不会出现来回摆动）");
            failures += Check(positive, "位移方向不反转（始终朝内部）");

            GlassRefraction.EdgeDisplacement(-60f, -1f, 0f, 60f, 1.5f, 86f, out float oxIn, out _);
            failures += Check(Math.Abs(oxIn) < 1e-4f, "厚度处位移 = 0（玻璃中心是平玻璃）");

            GlassRefraction.EdgeDisplacement(-200f, -1f, 0f, 60f, 1.5f, 86f, out float oxDeep, out _);
            failures += Check(oxDeep == 0f, "超过厚度也不折射（不能倒叠出鬼影）");

            // —— 5) 退化参数 ——
            GlassRefraction.EdgeDisplacement(0f, -1f, 0f, 60f, 1.0f, 86f, out float oxIor1, out _);
            failures += Check(oxIor1 == 0f, "折射率 1 → 无位移（真空/直通）");

            GlassRefraction.EdgeDisplacement(0f, -1f, 0f, 0f, 1.5f, 86f, out float oxT0, out _);
            failures += Check(oxT0 == 0f, "厚度 0 → 无位移");

            GlassRefraction.EdgeDisplacement(0f, -1f, 0f, 60f, 1.5f, 0f, out float oxS0, out _);
            failures += Check(oxS0 == 0f, "强度 0 → 无位移");

            float dNegative = GlassRefraction.RoundedRectSdf(0f, 0f, 0f, 0f, 0f, 0f, 0f, out _, out _);
            failures += Check(dNegative > 1e5f, "退化矩形（0×0）返回大正距离而不是 NaN");

            // —— 6) 整块面板扫描：无 NaN / 无无穷 ——
            bool finite = true;
            for (int iy = -10; iy <= 110; iy += 5)
            {
                for (int ix = -10; ix <= 210; ix += 5)
                {
                    float d = GlassRefraction.RoundedRectSdf(ix, iy, 0f, 0f, 200f, 100f, 24f, out float nnx, out float nny);
                    GlassRefraction.EdgeDisplacement(d, nnx, nny, 40f, 1.5f, 86f, out float fx, out float fy);
                    if (float.IsNaN(fx) || float.IsNaN(fy) || float.IsInfinity(fx) || float.IsInfinity(fy)) finite = false;
                }
            }
            failures += Check(finite, "200×100 面板全域扫描无 NaN/Inf");

            // ============================================================ ReGlass 对齐（新函数）
            // 逐项对应 liquid_glass_gui.fsh 的解析值，不是随便挑的数。

            // —— R1) 玻璃单位 SDF：中心 = −短半轴/屏幕高；边界外 10px = 10/屏幕高 ——
            const float sh = 360f, sw = 640f;
            float dg = GlassRefraction.GlassUnitSdf(left + w / 2f, top + h / 2f, left, top, w, h, r, sh,
                out float gnxC, out float gnyC);
            failures += Near(dg, -(h / 2f) / sh, 1e-4f, "玻璃单位 SDF：中心 = −(h/2)/屏幕高");

            float dgOut = GlassRefraction.GlassUnitSdf(left - 10f, top + h / 2f, left, top, w, h, r, sh,
                out float gnxL, out float gnyL);
            failures += Near(dgOut, 10f / sh, 1e-4f, "玻璃单位 SDF：左边界外 10px = 10/屏幕高");
            failures += Near(gnxL, -1f, 1e-3f, "玻璃单位 SDF：左外法线 = (−1,0)");

            // —— R2) 边界位移极限 = √(ior²−1) × strength × 屏幕高（斯涅尔解析解）——
            // 玻璃单位里 strength=0.08 是常数；ReGlassDisplacement 内部乘屏幕高转像素。
            const float ior2 = 1.4f;
            float edgeY = (float)(Math.Sqrt(ior2 * ior2 - 1.0) * GlassRefraction.DefaultStrength * sh);
            GlassRefraction.ReGlassDisplacement(0f, 0f, -1f, 40f, ior2, GlassRefraction.DefaultStrength, sw, sh,
                out float rx, out float ry);
            failures += Near(ry, edgeY, 1.5f, $"上边缘位移 = √(ior²−1)×0.08×sh（{edgeY:0.0}px）");
            failures += Check(Math.Abs(rx) < 1e-4f, "上边缘位移 x = 0");

            // —— R3) 各向异性：横向位移 = 纵向 × (sh/sw) ——
            GlassRefraction.ReGlassDisplacement(0f, -1f, 0f, 40f, ior2, GlassRefraction.DefaultStrength, sw, sh,
                out float ax, out _);
            failures += Near(ax, edgeY * (sh / sw), 1.5f, $"各向异性：左边缘位移 x = 纵向×(sh/sw)（{edgeY * (sh / sw):0.0}px）");

            // —— R4) 位移随深度单调递减，到厚度处精确为 0 ——
            bool mono2 = true, pos2 = true;
            float prev2 = float.MaxValue;
            for (int i = 0; i <= 20; i++)
            {
                float depth = 40f * i / 20f;
                float glass = -depth / sh;
                GlassRefraction.ReGlassDisplacement(glass, 0f, -1f, 40f, ior2, GlassRefraction.DefaultStrength,
                    sw, sh, out float oyI, out _);
                if (oyI > prev2 + 0.001f) mono2 = false;
                if (oyI < -0.001f) pos2 = false;
                prev2 = oyI;
            }
            failures += Check(mono2, "ReGlass：位移随深度单调递减");
            failures += Check(pos2, "ReGlass：位移方向不反转");

            GlassRefraction.ReGlassDisplacement(-40f / sh, 0f, -1f, 40f, ior2, GlassRefraction.DefaultStrength,
                sw, sh, out float oyIn2, out _);
            failures += Check(Math.Abs(oyIn2) < 1e-4f, "ReGlass：厚度处位移 = 0（中心平玻璃）");

            // —— R5) 色散倍率：NR=0.985→1.105、NG=1.000→1、NB=1.015→0.895 ——
            failures += Near(GlassRefraction.DispersionScale(GlassRefraction.DispersionR, 7.0f), 1.105f, 1e-3f,
                "色散：R 倍率 = 1−(−0.015)×7 = 1.105");
            failures += Near(GlassRefraction.DispersionScale(GlassRefraction.DispersionG, 7.0f), 1.0f, 1e-3f,
                "色散：G 倍率 = 1.0");
            failures += Near(GlassRefraction.DispersionScale(GlassRefraction.DispersionB, 7.0f), 0.895f, 1e-3f,
                "色散：B 倍率 = 1−0.015×7 = 0.895");

            // —— R6) 菲涅尔/眩光在边缘 = 解析值（方向无关，只依赖离边缘深度）——
            float fresEdge = GlassRefraction.FresnelAlpha(0f, sh, GlassRefraction.DefaultFresnelRange,
                GlassRefraction.DefaultFresnelHardness, GlassRefraction.DefaultFresnelFactor, 1f);
            failures += Near(fresEdge, 0.2f * 0.7f, 0.01f, "菲涅尔：边缘权重 = refFresFac×0.7×nlen = 0.14");
            float glareEdge = GlassRefraction.GlareAlpha(0f, sh, GlassRefraction.DefaultGlareRange,
                GlassRefraction.DefaultGlareHardness, 1f);
            failures += Near(glareEdge, 0.25f, 0.01f, "眩光：边缘权重 = 0.25×nlen = 0.25");

            // —— R7) 外阴影：轮廓上最强 = 0.6×factor，向外指数衰减 ——
            float shadowEdge = GlassRefraction.ShadowAlpha(0f, sh, GlassRefraction.DefaultShadowExpand,
                GlassRefraction.DefaultShadowFactor);
            failures += Near(shadowEdge, 0.6f * GlassRefraction.DefaultShadowFactor, 0.01f,
                "阴影：轮廓上 alpha = 0.6×factor");
            float shadowDeep = GlassRefraction.ShadowAlpha(100f / sh, sh, GlassRefraction.DefaultShadowExpand,
                GlassRefraction.DefaultShadowFactor);
            failures += Check(shadowDeep < shadowEdge * 0.01f, "阴影：100px 外几乎消失（指数衰减）");

            Console.WriteLine(failures == 0 ? "  ALL REFRACTION CHECKS PASSED" : $"  {failures} REFRACTION CHECK(S) FAILED");
            return failures;
        }

        private static int Near(float actual, float expected, float tolerance, string name)
        {
            bool ok = Math.Abs(actual - expected) <= tolerance;
            Console.WriteLine($"  [{(ok ? "PASS" : "FAIL")}] {name}: got {actual:0.####}, want {expected:0.####}");
            return ok ? 0 : 1;
        }

        private static int Check(bool ok, string name)
        {
            Console.WriteLine($"  [{(ok ? "PASS" : "FAIL")}] {name}");
            return ok ? 0 : 1;
        }
    }
}
