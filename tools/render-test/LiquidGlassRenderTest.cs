using System;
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
    /// <b>同一份网格</b>（游戏里也是它）做软件光栅化：逐三角形重心插值 UV → 双线性采样背景。
    ///
    /// <para><b>怎么量。</b>背景图的 R 通道编码「源 x 坐标」、G 通道编码「源 y 坐标」
    /// （<c>R = x/(W-1)*255</c>）。于是任何一次采样都能把「它到底采了背景的哪个位置」读回来，
    /// 精度 ±0.4px。断言就变成：</para>
    /// <list type="bullet">
    /// <item>面板中心：读到的是<b>同一位置</b>（平玻璃，没折射）；</item>
    /// <item>左/上/右/下边缘：读到的是<b>朝面板内部偏移</b>的位置（方向正确，不会往外翻）；</item>
    /// <item>偏移量与 <see cref="GlassRefraction"/> 的解析值一致（±3px），证明是<b>同一套场</b>；</item>
    /// <item>离边缘超过厚度：回到同一位置（中心必须是干净的）；</item>
    /// <item>高光边：上边缘亮于下边缘（光从上方来）。</item>
    /// </list>
    /// <para>同时输出 PNG：<c>liquid-glass-refraction.png</c>（折射）与
    /// <c>liquid-glass-full.png</c>（折射 + 高光边）。</para>
    /// </summary>
    internal static class LiquidGlassRenderTest
    {
        private const int W = 640;
        private const int H = 360;

        // 被测面板：放在画面中间，圆角 28，厚度自动（140 * 0.35 = 49）。
        private const float PLeft = 170f, PTop = 110f, PWidth = 300f, PHeight = 140f;
        private const float PRadius = 28f;
        private const float PIndex = 1.5f;

        public static int Run(bool flip, string fontPath, string family)
        {
            int failures = 0;
            Console.WriteLine($"\n=== LiquidGlassRenderTest / 折射实画 (flip={flip}) ===");

            byte[] backdrop = MakeBackdrop(W, H);

            var mesh = new GlassMesh();
            float thickness = GlassMeshBuilder.ResolveThickness(PWidth, PHeight, 0f);
            float strength = GlassRefraction.DefaultStrength * H;
            GlassMeshBuilder.BuildLiquid(mesh, PLeft, PTop, PWidth, PHeight, PRadius,
                thickness, PIndex, strength, W, H);

            // —— 1) 拓扑 ——
            int expectVerts = GlassMeshBuilder.RingSteps * GlassMeshBuilder.PointsPerRing + 1;
            failures += Check(mesh.VertexCount == expectVerts,
                $"拓扑：顶点数 = {expectVerts}（实际 {mesh.VertexCount}）");
            failures += Check(mesh.Indices.Count % 3 == 0 && mesh.Indices.Count > 0,
                $"拓扑：索引数是 3 的倍数（{mesh.Indices.Count}）");

            int maxIndex = 0;
            for (int i = 0; i < mesh.Indices.Count; i++) if (mesh.Indices[i] > maxIndex) maxIndex = mesh.Indices[i];
            failures += Check(maxIndex < mesh.VertexCount, "拓扑：索引不越界");

            // —— 2) 画出来 ——
            byte[] glassPixels = (byte[])backdrop.Clone();
            Rasterize(mesh, backdrop, W, H, glassPixels);

            var rim = new GlassMesh();
            GlassMeshBuilder.BuildRim(rim, PLeft, PTop, PWidth, PHeight, PRadius, 1f, W, H);
            byte[] fullPixels = (byte[])glassPixels.Clone();
            Rasterize(rim, backdrop, W, H, fullPixels);

            SavePng(glassPixels, "liquid-glass-refraction.png");
            SavePng(fullPixels, "liquid-glass-full.png");

            // —— 3) 中心 = 平玻璃（恒等映射）——
            float cx = PLeft + PWidth * 0.5f, cy = PTop + PHeight * 0.5f;
            failures += Near(cx, cy, cx, cy, glassPixels, backdrop, 1.5f, "中心：采样点 = 自身（没折射）");

            // 离边缘超过厚度（但不在正中）的位置也必须恒等：平玻璃区域要干净。
            // 选在「内环矩形」里面（短边 140 − 2×49 = 42px 的中间带），才是真正的平玻璃区。
            failures += Near(PLeft + 60f, cy, PLeft + 60f, cy,
                             glassPixels, backdrop, 1.5f, "厚度之外：采样点 = 自身（无折射）");

            // —— 4) 四边：朝内偏移，且量与解析场一致 ——
            // 探测深度选 5px：既在强折射带内，又避开了掠射极限（0~2px 处 tan 变化太快，
            // 顶点稀疏插值本来就该和解析值有零点几像素的差）。
            const float depth = 5f;

            failures += Band(glassPixels, backdrop, PLeft + depth, cy, -1f, 0f,
                thickness, strength, depth, "左边缘：朝内(右)折射");
            failures += Band(glassPixels, backdrop, PLeft + PWidth - depth, cy, 1f, 0f,
                thickness, strength, depth, "右边缘：朝内(左)折射");
            failures += Band(glassPixels, backdrop, cx, PTop + depth, 0f, -1f,
                thickness, strength, depth, "上边缘：朝内(下)折射");
            failures += Band(glassPixels, backdrop, cx, PTop + PHeight - depth, 0f, 1f,
                thickness, strength, depth, "下边缘：朝内(上)折射");

            // —— 5) 高光边：光从上方来 → 上边缘比下边缘亮 ——
            float rimTop = RimAlphaAt(rim, cx, PTop + 1f);
            float rimBottom = RimAlphaAt(rim, cx, PTop + PHeight - 1f);
            failures += Check(rimTop > rimBottom + 10f,
                $"高光边：上边缘({rimTop:0}) 亮于下边缘({rimBottom:0})");

            Console.WriteLine(failures == 0 ? "  ALL LIQUID RENDER CHECKS PASSED" : $"  {failures} LIQUID RENDER CHECK(S) FAILED");
            return failures;
        }

        /// <summary>
        /// 在 <paramref name="px"/>/<paramref name="py"/> 处读回「实际采到的源坐标」，
        /// 与解析场 <c>p + offset</c> 比较，并检查偏移方向朝面板内部。
        /// </summary>
        private static int Band(byte[] rendered, byte[] backdrop, float px, float py,
                                float nx, float ny, float thickness, float strength,
                                float depth, string name)
        {
            int failures = 0;

            // 解析场：与运行时完全同一个函数。
            GlassRefraction.EdgeDisplacement(-depth, nx, ny, thickness, PIndex, strength, out float ox, out float oy);
            float wantX = px + ox, wantY = py + oy;

            bool inward = (nx != 0f) ? Math.Sign(ox) == -Math.Sign(nx) : Math.Sign(oy) == -Math.Sign(ny);
            failures += Check(inward, $"{name}：偏移方向朝内（offset=({ox:0.0},{oy:0.0})）");
            failures += Check(Math.Abs(ox) + Math.Abs(oy) > 4f, $"{name}：位移够大（{Math.Abs(ox) + Math.Abs(oy):0.0}px）");
            failures += Near(wantX, wantY, px, py, rendered, backdrop, 3f, name + "：实际采样点与解析场一致");

            return failures;
        }

        private static int Near(float wantSrcX, float wantSrcY, float atX, float atY,
                                byte[] rendered, byte[] backdrop, float tolerance, string name)
        {
            int ix = (int)atX, iy = (int)atY;
            if (ix < 0 || iy < 0 || ix >= W || iy >= H) return 1;

            Decode(rendered, ix, iy, out float gotX, out float gotY);
            Decode(backdrop, (int)wantSrcX, (int)wantSrcY, out float expX, out float expY);

            float dx = Math.Abs(gotX - expX), dy = Math.Abs(gotY - expY);
            bool ok = dx <= tolerance && dy <= tolerance;
            Console.WriteLine($"  [{(ok ? "PASS" : "FAIL")}] {name}: 采到 ({gotX:0.0},{gotY:0.0})，期望 ({expX:0.0},{expY:0.0})");
            return ok ? 0 : 1;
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
        /// </summary>
        private static void Rasterize(GlassMesh mesh, byte[] src, int w, int h, byte[] dst)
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

                double u0 = mesh.Uvs[2 * i0], v0 = mesh.Uvs[2 * i0 + 1];
                double u1 = mesh.Uvs[2 * i1], v1 = mesh.Uvs[2 * i1 + 1];
                double u2 = mesh.Uvs[2 * i2], v2 = mesh.Uvs[2 * i2 + 1];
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

        /// <summary>读网格在某个屏幕位置附近的插值 alpha（用于「上边缘更亮」这类方向性断言）。</summary>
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
