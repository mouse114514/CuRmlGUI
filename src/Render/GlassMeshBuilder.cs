using System;
using System.Collections.Generic;

namespace CuRmlGUI.Render
{
    /// <summary>
    /// 一块玻璃网格的顶点数据（位置 / UV / alpha / 三角形索引）。
    ///
    /// <para>刻意<b>不引用 Unity</b>：这样同一份几何既能在游戏里被拷进 <c>UnityEngine.Mesh</c>
    /// 由 GPU 插值，也能在离线测试里被软件光栅化逐像素检查。
    /// 换句话说：测试画出来的就是游戏里画的那张网格。</para>
    /// </summary>
    public sealed class GlassMesh
    {
        /// <summary>顶点位置，<c>x, y</c> 交错（屏幕像素，y 向下）。</summary>
        public readonly List<float> Positions = new List<float>();

        /// <summary>顶点 UV，<c>u, v</c> 交错（0~1，屏幕采样坐标）。</summary>
        public readonly List<float> Uvs = new List<float>();

        /// <summary>顶点 alpha（0~255）。折射层全 255；高光边用它做衰减。</summary>
        public readonly List<byte> Alphas = new List<byte>();

        /// <summary>三角形索引（每 3 个一个三角形）。</summary>
        public readonly List<int> Indices = new List<int>();

        public int VertexCount => Positions.Count / 2;

        public void Clear()
        {
            Positions.Clear();
            Uvs.Clear();
            Alphas.Clear();
            Indices.Clear();
        }

        public void AddVertex(float x, float y, float u, float v, byte alpha)
        {
            Positions.Add(x);
            Positions.Add(y);
            Uvs.Add(u);
            Uvs.Add(v);
            Alphas.Add(alpha);
        }
    }

    /// <summary>
    /// 液态玻璃的<b>网格几何</b>：把 <see cref="GlassRefraction"/> 的折射位移场烘进顶点 UV。
    ///
    /// <para><b>为什么必须是环形带而不是均匀网格。</b>折射位移只存在于离边缘
    /// <c>thickness</c> 以内的区域，中心位移恒为 0（平玻璃）。均匀网格要在边缘做到
    /// 亚像素精度，1197×973 的面板需要几万个顶点；环形带只用 ~800 个，而且
    /// <b>顶点数与面板尺寸无关</b>。环间距按 <c>(i/(R-1))²</c> 往边缘加密 —— 掠射极限
    /// 附近（<c>tan(θt−θi)</c>）变化最剧烈，必须给足采样。</para>
    /// </summary>
    public static class GlassMeshBuilder
    {
        /// <summary>边缘 → 厚度处的环数。</summary>
        public const int RingSteps = 9;

        /// <summary>每条直边的分段数。</summary>
        public const int EdgeSegments = 10;

        /// <summary>每个圆角弧的分段数。</summary>
        public const int CornerSegments = 12;

        /// <summary>高光边沿法线分几段（= 环数 − 1）。</summary>
        public const int RimSteps = 2;

        /// <summary>每环点数（4 段弧 + 4 条边）。</summary>
        public const int PointsPerRing = 4 * (EdgeSegments + CornerSegments);

        /// <summary>
        /// 解析实际使用的玻璃厚度。<paramref name="requested"/> ≤ 0 表示自动：
        /// 面板短边的 35%（夹在 8~160px），并保证不超过短边的一半。
        /// </summary>
        public static float ResolveThickness(float width, float height, float requested)
        {
            float auto = Clamp(Min(width, height) * 0.35f, 8f, 160f);
            float max = Max(1f, Min(width, height) * 0.5f - 1f);
            return Clamp(requested > 0f ? requested : auto, 1f, max);
        }

        /// <summary>
        /// 构建折射网格。
        /// </summary>
        /// <param name="mesh">输出（会被清空）。</param>
        /// <param name="left">面板左边界（屏幕像素）。</param>
        /// <param name="top">面板上边界。</param>
        /// <param name="width">面板宽。</param>
        /// <param name="height">面板高。</param>
        /// <param name="radius">圆角半径。</param>
        /// <param name="thickness">折射带宽度（已 <see cref="ResolveThickness"/>）。</param>
        /// <param name="refractionIndex">折射率。</param>
        /// <param name="strengthPx">位移强度（像素）。</param>
        /// <param name="screenWidth">屏幕宽（UV 归一化用）。</param>
        /// <param name="screenHeight">屏幕高。</param>
        public static void BuildLiquid(GlassMesh mesh, float left, float top, float width, float height,
                                       float radius, float thickness, float refractionIndex, float strengthPx,
                                       float screenWidth, float screenHeight)
        {
            mesh.Clear();
            if (width <= 0f || height <= 0f || screenWidth <= 0f || screenHeight <= 0f) return;

            float r = Min(radius, Min(width, height) * 0.5f);
            thickness = ResolveThickness(width, height, thickness);
            float maxOffset = (float)Math.Sqrt(width * width + height * height);

            for (int i = 0; i < RingSteps; i++)
            {
                float t = (float)i / (RingSteps - 1);
                float d = thickness * (t * t);
                float rad = Max(0f, r - d);

                for (int k = 0; k < PointsPerRing; k++)
                {
                    OutlinePoint(left + d, top + d, Max(0f, width - 2f * d), Max(0f, height - 2f * d),
                        rad, k, out float px, out float py);

                    // 用**外轮廓**求 SDF：inset 轮廓上的点到外轮廓的距离恰好等于 d。
                    float dist = GlassRefraction.RoundedRectSdf(
                        px, py, left, top, width, height, r, out float nx, out float ny);

                    GlassRefraction.EdgeDisplacement(
                        dist, nx, ny, thickness, refractionIndex, strengthPx, out float ox, out float oy);

                    // 位移夹到对角线以内：极端参数下采样点不能跑到屏幕外太远
                    // （RT 是 Clamp 采样，跑太远会整片糊成一个颜色）。
                    float len = (float)Math.Sqrt(ox * ox + oy * oy);
                    if (len > maxOffset && len > 1e-4f)
                    {
                        float scale = maxOffset / len;
                        ox *= scale;
                        oy *= scale;
                    }

                    mesh.AddVertex(px, py, (px + ox) / screenWidth, (py + oy) / screenHeight, 255);
                }
            }

            // 中心：位移恒为 0 → 恒等映射（这就是「平玻璃」）。
            int center = mesh.VertexCount;
            float cx = left + width * 0.5f, cy = top + height * 0.5f;
            mesh.AddVertex(cx, cy, cx / screenWidth, cy / screenHeight, 255);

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
        /// 菲涅尔高光边：贴着外轮廓的一圈 1~3px 亮带，越靠外越亮、越朝光越亮。
        /// 光从<b>上方偏左</b>来（y 向下，所以光向量的 y 是负的）。
        /// </summary>
        public static void BuildRim(GlassMesh mesh, float left, float top, float width, float height,
                                    float radius, float rim, float screenWidth, float screenHeight)
        {
            mesh.Clear();
            if (rim <= 0.001f || width <= 0f || height <= 0f || screenWidth <= 0f || screenHeight <= 0f) return;

            float r = Min(radius, Min(width, height) * 0.5f);
            float band = Clamp(Min(width, height) * 0.02f, 1f, 3f);
            int rings = RimSteps + 1;

            for (int i = 0; i < rings; i++)
            {
                float t = (float)i / (rings - 1);
                float d = band * t;
                float rad = Max(0f, r - d);

                for (int k = 0; k < PointsPerRing; k++)
                {
                    OutlinePoint(left + d, top + d, Max(0f, width - 2f * d), Max(0f, height - 2f * d),
                        rad, k, out float px, out float py);

                    GlassRefraction.RoundedRectSdf(
                        px, py, left, top, width, height, r, out float nx, out float ny);

                    float fresnel = GlassRefraction.RimFresnel(nx, ny, 0.25f, -1f, 2.5f);
                    float a = rim * (0.30f + 0.70f * fresnel) * (1f - t);   // 越靠外越亮
                    mesh.AddVertex(px, py, px / screenWidth, py / screenHeight,
                        (byte)Math.Round(Clamp01(a) * 255f));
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
