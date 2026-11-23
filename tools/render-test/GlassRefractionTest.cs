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
