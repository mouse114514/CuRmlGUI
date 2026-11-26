using System;
using System.Collections.Generic;
using CuRmlGUI.Render;

namespace CuRmlGUI.RenderTest
{
    /// <summary>
    /// 针对「合成面板入口按钮（craft）玻璃铺满整屏」的**小矩形液态玻璃网格**排查：
    /// 官方测试只覆盖 300×140 的大面板，而 craft 是 72×72 的**小**矩形 —— 凸透镜
    /// （lensK=0.30）在小矩形下 depthPx/maxDepth 比值极端，可能产生 NaN/Infinity 顶点，
    /// 被 GPU 栅格化成铺满/一条/形变。这里用与 HudSkin 完全一致的参数逐位置扫描顶点，
    /// 找出任何非有限或远超出矩形的顶点。
    /// </summary>
    public static class SmallRectGlassProbe
    {
        public static int Run()
        {
            int failures = 0;
            Console.WriteLine("\n=== SmallRectGlassProbe / craft 72x72 液态网格顶点扫描 ===");

            const float W = 1920f, H = 1080f;
            const float width = 72f, height = 72f;
            const float radius = 14f;          // HudSkin: CapsuleRadius=false, CornerRadius=14
            const float index = 1.5f;
            const float strength = GlassRefraction.DefaultStrength;   // 0.12
            const float lensK = GlassRefraction.DefaultConvexK;       // 0.30
            const float lensExp = GlassRefraction.DefaultLensExponent; // 0.22

            // 模拟相机移动：元素盒位置在日志里 t 从 ~896 漂到 ~1280（CuGlassDemo 干扰），
            // 正常移动只漂 ~4px，但扫描宽一点确认没有边界情况。
            float[] tops = { 896f, 900f, 920f, 1000f, 1200f };
            int totalVerts = 0, badVerts = 0;
            var badSamples = new List<string>();

            foreach (float top in tops)
            {
                float thickness = GlassMeshBuilder.ResolveThickness(width, height, 0f);
                var mesh = new GlassMesh();
                GlassMeshBuilder.BuildLiquid(mesh, 0f, top, width, height, radius,
                    thickness, index, W, H,
                    dispersion: GlassRefraction.DefaultDispersion,
                    fresnelFactor: 0f,
                    strength: strength,
                    lensK: lensK, lensMode: GlassRefraction.GlassLensMode.Convex,
                    lensExponent: lensExp);

                for (int i = 0; i < mesh.VertexCount; i++)
                {
                    totalVerts++;
                    float px = mesh.Positions[2 * i];
                    float py = mesh.Positions[2 * i + 1];
                    if (float.IsNaN(px) || float.IsInfinity(px) ||
                        float.IsNaN(py) || float.IsInfinity(py))
                    {
                        badVerts++;
                        if (badSamples.Count < 8)
                            badSamples.Add($"top={top} v[{i}] pos=({px},{py}) 非有限");
                        continue;
                    }
                    // 允许阴影/折射带向外扩一点，但绝不允许顶点跑到距矩形中心 300px 外
                    // （那会被栅格化到屏幕别处/铺满）。
                    float cx = 0f + width * 0.5f, cy = top + height * 0.5f;
                    float dx = px - cx, dy = py - cy;
                    if (dx * dx + dy * dy > 300f * 300f)
                    {
                        badVerts++;
                        if (badSamples.Count < 8)
                            badSamples.Add($"top={top} v[{i}] pos=({px:0.0},{py:0.0}) 距中心 {Math.Sqrt(dx * dx + dy * dy):0.0}px");
                    }
                }
            }

            failures += Check(badVerts == 0,
                $"扫描 {tops.Length} 个位置 × {totalVerts} 顶点：非有限/超界顶点 = {badVerts}");
            foreach (string s in badSamples) Console.WriteLine("    " + s);

            // 顺带：把折射/阴影/高光三个网格都建一遍，确认没有任何构建抛异常。
            try
            {
                var mesh = new GlassMesh();
                float thickness = GlassMeshBuilder.ResolveThickness(width, height, 0f);
                GlassMeshBuilder.BuildLiquid(mesh, 0f, 898f, width, height, radius, thickness, index, W, H,
                    dispersion: GlassRefraction.DefaultDispersion, fresnelFactor: 0f, strength: strength,
                    lensK: lensK, lensMode: GlassRefraction.GlassLensMode.Convex, lensExponent: lensExp);
                var rim = new GlassMesh();
                GlassMeshBuilder.BuildRim(rim, 0f, 898f, width, height, radius, 0f, W, H);
                var shadow = new GlassMesh();
                GlassMeshBuilder.BuildShadow(shadow, 0f, 898f, width, height, radius,
                    GlassRefraction.DefaultShadowExpand, GlassRefraction.DefaultShadowFactor,
                    GlassRefraction.DefaultShadowOffsetY, W, H);
                failures += Check(true, "折射/高光/阴影三网格构建无异常");
            }
            catch (Exception e)
            {
                failures += Check(false, "构建抛异常: " + e.Message);
            }

            Console.WriteLine(failures == 0 ? "  SMALL-RECT GLASS OK" : $"  SMALL-RECT GLASS: {failures} FAIL");
            return failures;
        }

        private static int Check(bool ok, string name)
        {
            Console.WriteLine($"  [{(ok ? "PASS" : "FAIL")}] {name}");
            return ok ? 0 : 1;
        }
    }
}
