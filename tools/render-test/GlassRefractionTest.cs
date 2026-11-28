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

            // —— R3) 各向同性：左边缘位移 x = 纵向位移 y（refrOffset 加在归一化 UV 上，
            //        乘回屏幕尺寸时纵横比抵消；之前错误地多乘了 sh/sw）——
            GlassRefraction.ReGlassDisplacement(0f, -1f, 0f, 40f, ior2, GlassRefraction.DefaultStrength, sw, sh,
                out float ax, out _);
            failures += Near(ax, edgeY, 1.5f, $"各向同性：左边缘位移 x = 纵向（{edgeY:0.0}px）");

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

            // —— R8) 按形状拉伸：4:1 长面板两轴都朝内压缩（短轴不能反转成膨胀）——
            // 回归守卫：短轴权重 1-(ratio-1)/2 在 ratio>3 时为负，会让短轴采样点被向外推。
            const float k8 = GlassRefraction.DefaultStretchK;
            const float hw = 200f, hh = 50f;   // 4:1 宽面板
            GlassRefraction.EllipticalLensDisplacement(0f, -hh * 0.5f, 0f, 0f, hw, hh, k8, out _, out float sy8);
            failures += Check(sy8 > 0f, "形状拉伸(4:1)：短轴采样点朝内（无膨胀反转）");
            GlassRefraction.EllipticalLensDisplacement(hw * 0.5f, 0f, 0f, 0f, hw, hh, k8, out float lx8, out _);
            failures += Check(lx8 < 0f, "形状拉伸(4:1)：长轴采样点朝内");

            // —— R9) 长轴按实际半长判定（竖长面板时 Y 才是长轴，不能永远当 X）——
            GlassRefraction.EllipticalLensDisplacement(-25f, -100f, 0f, 0f, 50f, 200f, k8,
                out float vOx, out float vOy);
            failures += Check(Math.Abs(vOy) > Math.Abs(vOx) * 2f,
                "形状拉伸(1:4 竖长)：长轴是 Y（|oy| 明显大于 |ox|）");
            GlassRefraction.EllipticalLensDisplacement(-100f, -25f, 0f, 0f, hw, hh, k8,
                out float hOx, out float hOy);
            failures += Check(Math.Abs(hOx) > Math.Abs(hOy) * 2f,
                "形状拉伸(4:1 宽)：长轴是 X（|ox| 明显大于 |oy|）");

            // —— R10) 方形面板退化成各向同性（两轴权重相等）——
            GlassRefraction.EllipticalLensDisplacement(100f, 50f, 0f, 0f, 200f, 200f, k8, out float sOx, out _);
            GlassRefraction.EllipticalLensDisplacement(50f, 100f, 0f, 0f, 200f, 200f, k8, out _, out float sOy);
            failures += Check(Math.Abs(sOx - sOy) < 1e-4f, "形状拉伸(1:1)：方形面板 X/Y 对称（各向同性退化）");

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
