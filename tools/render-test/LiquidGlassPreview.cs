using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using CuRmlGUI.Render;
using SkiaSharp;

namespace CuRmlGUI.RenderTest
{
    /// <summary>
    /// <b>液态玻璃样式预览</b>：不是断言，是一张「背景有内容」的图，让人一眼看懂折射。
    ///
    /// <para>背景不是纯色/渐变 —— 有<b>透视道路线、网格、棋盘格、彩色球体</b>这些高频、
    /// 带直线的内容；液态玻璃把背景<b>弯折</b>时这些内容立刻看得出位移。
    /// 网格/道路线穿过面板边缘会被「kink」一下（折射带内最大 ~56px 位移），
    /// 棋盘格在边缘被挤压拉伸 —— 这就是 ReGlass 式厚玻璃透镜。</para>
    ///
    /// <para>合成顺序与 <c>GpuGlassLayer.Draw</c> 完全一致：外阴影 → 单趟中性通道折射
    /// （<c>UI/Default</c> 直通混合，全彩采样）→ 菲涅尔亮边。用的是
    /// <see cref="GlassMeshBuilder"/> 生成的<b>同一份网格</b>（游戏里也是它），
    /// 所以这张预览就是游戏里画出来的东西。</para>
    ///
    /// <para>输出：<c>liquid-glass-preview-scene.png</c>（纯背景参考）与
    /// <c>liquid-glass-preview.png</c>（背景 + 液态玻璃）。</para>
    /// </summary>
    internal static class LiquidGlassPreview
    {
        private const int W = 1280;
        private const int H = 720;

        // 面板：居中胶囊（radius = min(w,h)/2，ReGlass 的 cornerRadiusPx）。
        private const float PLeft = 360f, PTop = 200f, PWidth = 560f, PHeight = 320f;
        private const float PRadius = PHeight * 0.5f;   // min = 高 → 胶囊

        public static int Run(bool flip, string fontPath, string family)
        {
            Console.WriteLine("\n=== LiquidGlassPreview / 液态玻璃样式预览（折射背景） ===");

            byte[] scene = MakeScene(W, H);
            SavePng(scene, "liquid-glass-preview-scene.png");

            byte[] composite = (byte[])scene.Clone();

            // 与游戏一致：厚度 = 0 表示「按面板尺寸自动」（短边的一半，见 ResolveThickness）。
            // 面板 560×320 → 160px 折射带，盖到面板中心 —— 整个面都是透镜，像一整块玻璃砖
            // （参考老版 ReGlass：带内才有扭曲，带窄了内部就是一块平玻璃）。
            float thickness = 0f;
            float index = GlassRefraction.DefaultIndex;
            float strength = GlassRefraction.DefaultStrength;
            float disp = GlassRefraction.DefaultDispersion;
            // 用户要求：液态只留纯折射，去掉白色 tint 与菲涅尔反光边。库默认 RimIntensity 已是 0，
            // 预览与之一致（BuildRim 传 0 → 亮边 alpha 全 0，不画）。
            float rim = 0f;
            float shadow = GlassRefraction.DefaultShadowFactor;

            // 1) 外阴影（黑纹理叠暗，向外环形带）。
            var shadowMesh = new GlassMesh();
            GlassMeshBuilder.BuildShadow(shadowMesh, PLeft, PTop, PWidth, PHeight, PRadius,
                GlassRefraction.DefaultShadowExpand, shadow, GlassRefraction.DefaultShadowOffsetY, W, H);
            Rasterize(shadowMesh, shadowMesh.Uvs, scene, Pass.Darken, composite);

            // 2) 折射：单趟中性（绿）通道全彩采样 —— 与 GpuGlassLayer.Draw 的实际合成完全一致。
            //    色散（R/B 各采一次）需要自定义 shader 三次采样，内置 UI/Default 的 SrcAlpha
            //    混合做不到通道掩码，三趟会互相覆盖成纯蓝；所以这里也只画中性通道。
            var mesh = new GlassMesh();
            GlassMeshBuilder.BuildLiquid(mesh, PLeft, PTop, PWidth, PHeight, PRadius,
                thickness, index, W, H, dispersion: disp, fresnelFactor: rim, strength: strength);
            Rasterize(mesh, mesh.Uvs, scene, Pass.Full, composite);

            // 3) 菲涅尔亮边（白色叠光，方向无关）。
            var rimMesh = new GlassMesh();
            GlassMeshBuilder.BuildRim(rimMesh, PLeft, PTop, PWidth, PHeight, PRadius, rim, W, H);
            Rasterize(rimMesh, rimMesh.Uvs, scene, Pass.Brighten, composite);

            SavePng(composite, "liquid-glass-preview.png");

            Console.WriteLine("  liquid glass preview written (scene + composite)");
            return 0;
        }

        /// <summary>
        /// <b>体积/阴影参数扫描</b>：同一背景、同一面板（480×420，探针卡片大小）。
        ///
        /// <para>Part A（体积）：厚度固定为自动（短边一半 209px），只变「位移强度 × 折射率」，
        /// 输出 <c>lg-vol-s{强度×100}-i{折射率×10}.png</c> —— 找「更有体积感、又不糊」的组合。</para>
        /// <para>Part B（阴影）：折射用库默认，只变「阴影强度 × 扩散」，输出
        /// <c>lg-sh-f{强度×1000}-e{扩散}.png</c>。</para>
        /// </summary>
        public static int RunTune()
        {
            Console.WriteLine("\n=== LiquidGlassPreview / 体积 + 阴影参数扫描 ===");

            const float left = 400f, top = 150f, width = 480f, height = 420f, radius = 18f;

            float disp = GlassRefraction.DefaultDispersion;
            float rim = 0f;   // 与库默认一致：无菲涅尔反光边

            byte[] scene = MakeScene(W, H);
            SavePng(scene, "lg-tune-scene.png");

            // —— Part A：体积（厚度自动 = 209px，变 strength × index）——
            float thickness = GlassMeshBuilder.ResolveThickness(width, height, 0f);
            float[] strengths = { 0.08f, 0.12f, 0.16f, 0.20f };
            float[] indices = { 1.4f, 1.6f, 1.8f };

            foreach (float strength in strengths)
            {
                foreach (float index in indices)
                {
                    byte[] composite = (byte[])scene.Clone();

                    var shadowMesh = new GlassMesh();
                    GlassMeshBuilder.BuildShadow(shadowMesh, left, top, width, height, radius,
                        GlassRefraction.DefaultShadowExpand, GlassRefraction.DefaultShadowFactor,
                        GlassRefraction.DefaultShadowOffsetY, W, H);
                    Rasterize(shadowMesh, shadowMesh.Uvs, scene, Pass.Darken, composite);

                    var mesh = new GlassMesh();
                    GlassMeshBuilder.BuildLiquid(mesh, left, top, width, height, radius,
                        thickness, index, W, H, dispersion: disp,
                        fresnelFactor: rim, strength: strength);
                    Rasterize(mesh, mesh.Uvs, scene, Pass.Full, composite);

                    SavePng(composite, "lg-vol-s" + (int)Math.Round(strength * 100f)
                        + "-i" + (int)Math.Round(index * 10f) + ".png");
                }
            }

            // —— Part B：阴影（折射用库默认，变 factor × expand）——
            float sIdx = GlassRefraction.DefaultIndex;
            float sStr = GlassRefraction.DefaultStrength;
            float[] factors = { 0.208f, 0.35f, 0.5f };
            float[] expands = { 18.2f, 26f };

            foreach (float factor in factors)
            {
                foreach (float expand in expands)
                {
                    byte[] composite = (byte[])scene.Clone();

                    var shadowMesh = new GlassMesh();
                    GlassMeshBuilder.BuildShadow(shadowMesh, left, top, width, height, radius,
                        expand, factor, GlassRefraction.DefaultShadowOffsetY, W, H);
                    Rasterize(shadowMesh, shadowMesh.Uvs, scene, Pass.Darken, composite);

                    var mesh = new GlassMesh();
                    GlassMeshBuilder.BuildLiquid(mesh, left, top, width, height, radius,
                        thickness, sIdx, W, H, dispersion: disp,
                        fresnelFactor: rim, strength: sStr);
                    Rasterize(mesh, mesh.Uvs, scene, Pass.Full, composite);

                    SavePng(composite, "lg-sh-f" + (int)Math.Round(factor * 1000f)
                        + "-e" + (int)Math.Round(expand) + ".png");
                }
            }

            Console.WriteLine("  volume matrix: strength {8,12,16,20} x index {1.4,1.6,1.8}; "
                + "shadow matrix: factor {0.208,0.35,0.5} x expand {18.2,26}");
            return 0;
        }

        /// <summary>
        /// <b>折射方向实验</b>：同一背景上把「当前实现（向内/放大）」与「翻转符号（向外/压缩）」
        /// 各渲染一遍，胶囊形与矩形各一张，对照老版 ReGlass 参考截图判断方向对不对。
        ///
        /// <para>网格本身由 <see cref="GlassMeshBuilder.BuildLiquid"/> 生成（烘的是「向内」位移），
        /// 翻转版本在 UV 上做 <c>uv' = (2·pos − uv·screen)/screen</c>，即把采样点对面板位置镜像
        /// —— 采样方向从「朝中心」变成「朝边缘」，其余数学不变。</para>
        /// </summary>
        public static int RunProfile()
        {
            Console.WriteLine("\n=== LiquidGlassPreview / 折射方向实验 ===");
            byte[] scene = MakeScene(W, H);
            SavePng(scene, "lg-prof-scene.png");

            float thickness = 0f;   // 自动（短边一半）
            float index = GlassRefraction.DefaultIndex;
            float strength = GlassRefraction.DefaultStrength;
            float disp = GlassRefraction.DefaultDispersion;

            RenderProfile("capsule", 360f, 200f, 560f, 320f, 160f, scene, thickness, index, strength, disp);
            RenderProfile("rect", 400f, 150f, 480f, 420f, 18f, scene, thickness, index, strength, disp);
            // 探针卡片实际形态：480×420、胶囊圆角 210（短边一半）—— 这就是要上屏的那块。
            RenderProfile("card", 400f, 150f, 480f, 420f, 210f, scene, thickness, index, strength, disp);
            return 0;
        }

        private static void RenderProfile(string name, float left, float top, float width, float height,
            float radius, byte[] scene, float thickness, float index, float strength, float disp)
        {
            var mesh = new GlassMesh();
            GlassMeshBuilder.BuildLiquid(mesh, left, top, width, height, radius,
                thickness, index, W, H, dispersion: disp, fresnelFactor: 0f, strength: strength);

            byte[] inward = (byte[])scene.Clone();
            Rasterize(mesh, mesh.Uvs, scene, Pass.Full, inward);
            SavePng(inward, "lg-prof-" + name + "-inward.png");

            // 翻转：采样点对面板位置镜像（采样方向反向）。
            var flipped = new List<float>(mesh.Uvs.Count);
            for (int i = 0; i < mesh.Uvs.Count; i += 2)
            {
                float px = mesh.Positions[i], py = mesh.Positions[i + 1];
                float u = mesh.Uvs[i], v = mesh.Uvs[i + 1];
                flipped.Add((2f * px - u * W) / W);
                flipped.Add((2f * py - v * H) / H);
            }
            byte[] outward = (byte[])scene.Clone();
            Rasterize(mesh, flipped, scene, Pass.Full, outward);
            SavePng(outward, "lg-prof-" + name + "-outward.png");
        }

        /// <summary>
        /// <b>径向透镜实验</b>：把位移从「ReGlass 边缘折射（沿法线、大小∝到边缘距离）」
        /// 换成「径向透镜（方向沿面板中心径向、中心成像、边缘压成一条缝）」，凸 / 凹各渲染一档。
        ///
        /// <para>模型：面板内一点 <c>p</c>（中心 <c>c</c>，SDF 深度 <c>depth</c>），采样压缩系数
        /// <c>s = 1 ∓ k·(depth/maxDepth)^p</c>（凸 − / 凹 +），采样点 <c>q = c + (p−c)·s</c>。
        /// 凸：中心 <c>s=1−k</c>（放大 <c>1/(1−k)</c>）；凹：中心 <c>s=1+k</c>（缩小）；
        /// 轮廓 <c>s=1</c>（无缝）；<c>p&lt;1</c> 时边缘压缩极限成一条缝（球体轮廓）。</para>
        ///
        /// <para>输出 <c>lg-sph-k{k}-p{p}.png</c>（凸透镜 k×p 候选矩阵），对照
        /// <c>rect-inward</c>（当前边缘折射 = 梯形/边缘放大）。</para>
        /// </summary>
        public static int RunLens()
        {
            Console.WriteLine("\n=== LiquidGlassPreview / 径向透镜实验（凸 k×p 候选矩阵） ===");
            byte[] scene = MakeScene(W, H);
            SavePng(scene, "lg-lens-scene.png");

            const float left = 400f, top = 150f, width = 480f, height = 420f, radius = 210f;

            // 凸透镜候选：k 控制中心放大（1/(1−k)），p 控制边缘压缩宽度。
            // 用户反馈：k=0.45（1.82×）中心太大；p=0.15 缝太细看不见。取中间值扫描。
            float[] ks = { 0.30f, 0.35f };
            float[] ps = { 0.22f, 0.28f };

            foreach (float k in ks)
                foreach (float p in ps)
                {
                    byte[] composite = (byte[])scene.Clone();
                    RenderShadow(scene, left, top, width, height, radius, composite);

                    var mesh = new GlassMesh();
                    GlassMeshBuilder.BuildLiquid(mesh, left, top, width, height, radius,
                        0f, GlassRefraction.DefaultIndex, W, H,
                        dispersion: GlassRefraction.DefaultDispersion,
                        fresnelFactor: 0f, strength: GlassRefraction.DefaultStrength,
                        lensK: k, lensMode: GlassRefraction.GlassLensMode.Convex, lensExponent: p);

                    var lensUvs = SphereUvs(mesh, left, top, width, height, k,
                        GlassRefraction.GlassLensMode.Convex, p);
                    Rasterize(mesh, lensUvs, scene, Pass.Full, composite);

                    SavePng(composite, "lg-sph-k" + (int)Math.Round(k * 100f) + "-p"
                        + (int)Math.Round(p * 100f) + ".png");
                }

            // 凹透镜参考（k=DefaultConcaveK，p=0.25）。
            {
                byte[] composite = (byte[])scene.Clone();
                RenderShadow(scene, left, top, width, height, radius, composite);
                var mesh = new GlassMesh();
                GlassMeshBuilder.BuildLiquid(mesh, left, top, width, height, radius,
                    0f, GlassRefraction.DefaultIndex, W, H,
                    dispersion: GlassRefraction.DefaultDispersion,
                    fresnelFactor: 0f, strength: GlassRefraction.DefaultStrength,
                    lensK: GlassRefraction.DefaultConcaveK,
                    lensMode: GlassRefraction.GlassLensMode.Concave, lensExponent: 0.25f);
                var lensUvs = SphereUvs(mesh, left, top, width, height,
                    GlassRefraction.DefaultConcaveK, GlassRefraction.GlassLensMode.Concave, 0.25f);
                Rasterize(mesh, lensUvs, scene, Pass.Full, composite);
                SavePng(composite, "lg-sph-final-concave.png");
            }

            Console.WriteLine("  sphere candidates: convex k{30,35} x p{22,28}, concave ref");
            return 0;
        }

        /// <summary>画外阴影（库默认）。</summary>
        private static void RenderShadow(byte[] scene, float left, float top, float width, float height,
            float radius, byte[] composite)
        {
            var shadowMesh = new GlassMesh();
            GlassMeshBuilder.BuildShadow(shadowMesh, left, top, width, height, radius,
                GlassRefraction.DefaultShadowExpand, GlassRefraction.DefaultShadowFactor,
                GlassRefraction.DefaultShadowOffsetY, W, H);
            Rasterize(shadowMesh, shadowMesh.Uvs, scene, Pass.Darken, composite);
        }

        /// <summary>球体 UV：s = 1 ∓ k·dr^p（走库 <see cref="GlassRefraction.RadialLensDisplacement"/>，
        /// <c>p</c> 控制边缘压缩锐度，越小越压成一条缝）。</summary>
        private static List<float> SphereUvs(GlassMesh mesh,
            float left, float top, float width, float height, float k,
            GlassRefraction.GlassLensMode mode, float p)
        {
            float cx = left + width * 0.5f, cy = top + height * 0.5f;
            float maxDepth = Math.Min(width, height) * 0.5f;
            float r = Math.Min(width, height) * 0.5f;

            var uvs = new List<float>(mesh.Uvs.Count);
            for (int i = 0; i < mesh.Uvs.Count; i += 2)
            {
                float px = mesh.Positions[i], py = mesh.Positions[i + 1];
                float glass = GlassRefraction.GlassUnitSdf(
                    px, py, left, top, width, height, r, H, out float lnx, out float lny);
                float depthPx = -glass * H;
                GlassRefraction.RadialLensDisplacement(
                    px, py, cx, cy, depthPx, maxDepth, k, mode, out float ox, out float oy, p);
                uvs.Add((px + ox) / W);
                uvs.Add((py + oy) / H);
            }
            return uvs;
        }

        // ---------------------------------------------------------------- 背景场景        /// <summary>
        /// 内容丰富的背景：天→地渐变 + 透视道路线 + 全屏网格 + 棋盘格带 + 彩色球体。
        /// 直线与高频细节是「折射一眼可见」的关键 —— 它们穿过面板边缘会被弯折。
        /// </summary>
        private static byte[] MakeScene(int w, int h)
        {
            var px = new byte[w * h * 4];

            const int horizon = 420;

            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    int i = (y * w + x) * 4;
                    float r, g, b;

                    if (y < horizon)
                    {
                        // 天：上深蓝 → 地平线浅青
                        float t = y / (float)horizon;
                        r = Lerp(0x3a, 0x9f, t); g = Lerp(0x6e, 0xc7, t); b = Lerp(0xa5, 0xe8, t);
                    }
                    else
                    {
                        // 地：地平线绿 → 底部深绿
                        float t = (y - horizon) / (float)(h - horizon);
                        r = Lerp(0x5a, 0x2f, t); g = Lerp(0x8a, 0x54, t); b = Lerp(0x46, 0x26, t);
                    }

                    // 棋盘格带（y 300~340，12px 格）：高频细节，边缘折射时被挤压/拉伸。
                    if (y >= 300 && y < 340 && ((x / 12 + y / 12) % 2 == 0))
                    { r = 0xd8; g = 0xd8; b = 0xd8; }
                    else if (y >= 300 && y < 340)
                    { r = 0x28; g = 0x28; b = 0x28; }

                    px[i] = (byte)r; px[i + 1] = (byte)g; px[i + 2] = (byte)b; px[i + 3] = 255;
                }
            }

            // 全屏网格（80px，直线，折射时被 kink）。
            DrawGrid(px, w, h, 80, 255, 255, 255, 0.16f);

            // 地平线：一条深色横线。
            FillRect(px, w, 0, horizon - 2, w, 4, 0x1a, 0x2a, 0x14);

            // 透视道路线：从消失点 (w/2, horizon) 向下呈扇形 + 几条横向距离线。
            DrawPerspective(px, w, h, horizon);

            // 彩色球体（含面板下方的，会被折射弯掉）。
            FillCircle(px, w, h, 210, 250, 46, 0xe0, 0x55, 0x55);
            FillCircle(px, w, h, 980, 300, 56, 0x55, 0xc0, 0xe0);
            FillCircle(px, w, h, 640, 560, 52, 0xc0, 0x60, 0xe0);
            FillCircle(px, w, h, 1090, 600, 40, 0xe0, 0xc0, 0x50);
            FillCircle(px, w, h, 420, 180, 30, 0x70, 0xe0, 0x90);

            return px;
        }

        private static void DrawGrid(byte[] px, int w, int h, int step,
                                     int r, int g, int b, float alpha)
        {
            for (int x = 0; x < w; x += step) FillRect(px, w, x, 0, 1, h, r, g, b, alpha);
            for (int y = 0; y < h; y += step) FillRect(px, w, 0, y, w, 1, r, g, b, alpha);
        }

        private static void DrawPerspective(byte[] px, int w, int h, int horizon)
        {
            // 从消失点 (w/2, horizon) 出发向下的 6 条斜线（道路边缘）。
            float vx = w * 0.5f, vy = horizon;
            for (int k = -3; k <= 3; k++)
            {
                if (k == 0) continue;
                float ex = vx + k * 200f;
                DrawLine(px, w, h, vx, vy, ex, h, 0x2a, 0x44, 0x1e, 0.7f);
            }
            // 横向距离线：越靠下越密（透视）。
            float[] ys = { 452f, 500f, 560f, 632f, 706f };
            foreach (float y in ys) FillRect(px, w, 0, (int)y, w, 2, 0x2a, 0x44, 0x1e, 0.6f);
        }

        private static void DrawLine(byte[] px, int w, int h,
                                     float x0, float y0, float x1, float y1,
                                     int r, int g, int b, float alpha)
        {
            int steps = (int)Math.Max(Math.Abs(x1 - x0), Math.Abs(y1 - y0));
            if (steps <= 0) return;
            for (int s = 0; s <= steps; s++)
            {
                float t = s / (float)steps;
                float x = x0 + (x1 - x0) * t;
                float y = y0 + (y1 - y0) * t;
                BlendPx(px, w, h, (int)x, (int)y, r, g, b, alpha);
            }
        }

        private static void FillCircle(byte[] px, int w, int h,
                                       int cx, int cy, int rad, int r, int g, int b)
        {
            for (int y = Math.Max(0, cy - rad); y <= Math.Min(h - 1, cy + rad); y++)
                for (int x = Math.Max(0, cx - rad); x <= Math.Min(w - 1, cx + rad); x++)
                {
                    int dx = x - cx, dy = y - cy;
                    if (dx * dx + dy * dy <= rad * rad)
                    {
                        int i = (y * w + x) * 4;
                        px[i] = (byte)r; px[i + 1] = (byte)g; px[i + 2] = (byte)b; px[i + 3] = 255;
                    }
                }
        }

        private static void FillRect(byte[] px, int w, int x, int y, int rw, int rh,
                                     int r, int g, int b, float alpha = 1f)
        {
            for (int yy = Math.Max(0, y); yy < Math.Min(px.Length / 4 / w, y + rh); yy++)
                for (int xx = Math.Max(0, x); xx < Math.Min(w, x + rw); xx++)
                    BlendPx(px, w, px.Length / 4 / w, xx, yy, r, g, b, alpha);
        }

        private static void BlendPx(byte[] px, int w, int h, int x, int y, int r, int g, int b, float alpha)
        {
            if (x < 0 || y < 0 || x >= w || y >= h) return;
            int i = (y * w + x) * 4;
            px[i] = (byte)Math.Round(px[i] * (1 - alpha) + r * alpha);
            px[i + 1] = (byte)Math.Round(px[i + 1] * (1 - alpha) + g * alpha);
            px[i + 2] = (byte)Math.Round(px[i + 2] * (1 - alpha) + b * alpha);
        }

        private static float Lerp(float a, float b, float t) => a + (b - a) * t;

        // ---------------------------------------------------------------- 软件光栅化

        private enum Pass { R, G, B, Full, Darken, Brighten }

        /// <summary>
        /// 逐三角形重心插值 UV（与 GPU 线性插值一致）→ 采样 <paramref name="src"/> 并写入 dst。
        /// <paramref name="pass"/> 决定合成：Full 为中性通道全彩 SrcAlpha 混合（与 GPU 单趟一致），
        /// R/G/B 为旧色散三趟（每趟挑一个通道），Darken 为外阴影（叠暗），Brighten 为菲涅尔亮边（叠光）。
        /// </summary>
        private static void Rasterize(GlassMesh mesh, List<float> uvs, byte[] src, Pass pass, byte[] dst)
        {
            int w = W, h = H;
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
                if (minX < 0) minX = 0; if (minY < 0) minY = 0;
                if (maxX > w - 1) maxX = w - 1; if (maxY > h - 1) maxY = h - 1;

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

                        int di = (y * w + x) * 4;
                        switch (pass)
                        {
                            case Pass.R:
                                Bilinear(src, w, h, (float)(u * w), (float)(v * h), out byte rr, out _, out _);
                                dst[di] = (byte)Math.Round(dst[di] * (1 - a) + rr * a);
                                dst[di + 1] = (byte)Math.Round(dst[di + 1] * (1 - a));
                                dst[di + 2] = (byte)Math.Round(dst[di + 2] * (1 - a));
                                break;
                            case Pass.G:
                                Bilinear(src, w, h, (float)(u * w), (float)(v * h), out _, out byte gg, out _);
                                dst[di + 1] = (byte)Math.Round(dst[di + 1] * (1 - a) + gg * a);
                                dst[di + 2] = (byte)Math.Round(dst[di + 2] * (1 - a));
                                break;
                            case Pass.B:
                                Bilinear(src, w, h, (float)(u * w), (float)(v * h), out _, out _, out byte bb);
                                dst[di + 2] = (byte)Math.Round(dst[di + 2] * (1 - a) + bb * a);
                                break;
                            case Pass.Full:     // 中性通道全彩 SrcAlpha 混合（与 GPU 单趟一致）
                                Bilinear(src, w, h, (float)(u * w), (float)(v * h), out byte fr, out byte fg, out byte fb);
                                dst[di] = (byte)Math.Round(dst[di] * (1 - a) + fr * a);
                                dst[di + 1] = (byte)Math.Round(dst[di + 1] * (1 - a) + fg * a);
                                dst[di + 2] = (byte)Math.Round(dst[di + 2] * (1 - a) + fb * a);
                                break;
                            case Pass.Darken:   // 黑纹理叠暗：dst *= (1-a)
                                dst[di] = (byte)Math.Round(dst[di] * (1 - a));
                                dst[di + 1] = (byte)Math.Round(dst[di + 1] * (1 - a));
                                dst[di + 2] = (byte)Math.Round(dst[di + 2] * (1 - a));
                                break;
                            case Pass.Brighten: // 白纹理叠光：dst = dst*(1-a) + 255*a
                                dst[di] = (byte)Math.Round(dst[di] * (1 - a) + 255 * a);
                                dst[di + 1] = (byte)Math.Round(dst[di + 1] * (1 - a) + 255 * a);
                                dst[di + 2] = (byte)Math.Round(dst[di + 2] * (1 - a) + 255 * a);
                                break;
                        }
                    }
                }
            }
        }

        /// <summary>双线性采样（像素中心 +0.5，边界钳制）。</summary>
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
                    Marshal.Copy(rgba, 0, span, rgba.Length);
                    using (var img = SKImage.FromBitmap(bmp))
                    using (var data = img.Encode(SKEncodedImageFormat.Png, 100))
                        File.WriteAllBytes(path, data.ToArray());
                }
                Console.WriteLine("  PNG saved: " + path);
            }
            catch (Exception e) { Console.WriteLine("  PNG save skipped: " + e.Message); }
        }
    }
}
