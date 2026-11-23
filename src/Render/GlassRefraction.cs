using System;

namespace CuRmlGUI.Render
{
    /// <summary>
    /// 液态玻璃的<b>折射场</b>：把一个圆角矩形当成一块厚玻璃，算出「这块玻璃上每一点应该
    /// 从背景的哪个位置取色」。
    ///
    /// <para><b>为什么是折射而不是模糊。</b>真实的厚玻璃不会把背景糊掉 —— 它把背景
    /// <b>弯折、放大、挤压</b>。所以液态玻璃的关键量是「位移场」：对玻璃上任意一点，
    /// 求背景纹理里对应的采样点。位移在玻璃中心为 0（平玻璃，直接透过去），
    /// 在玻璃边缘最大（弧面最陡，像瓶底），中间连续过渡。</para>
    ///
    /// <para><b>数学来自哪儿。</b>这一套是 ReGlass（Minecraft 液态玻璃模组，MIT）的做法，
    /// 也是目前公开实现里最贴近 Apple Liquid Glass 的：</para>
    /// <list type="number">
    /// <item>用<b>圆角矩形 SDF</b>（有符号距离场）拿到玻璃上每点的「离边缘有多深」
    ///   <c>d</c>（像素，内部为正）和<b>外法线</b> <c>n</c>；</item>
    /// <item>把深度归一化 <c>x = 1 - d/thickness</c>，再取 <c>θi = asin(x²)</c>
    ///   当作「玻璃表面在该点的入射倾角」—— 边缘处表面与视线垂直（掠射），中心处平行；</item>
    /// <item>用<b>斯涅尔定律</b> <c>θt = asin(sin θi / ior)</c> 求折射角，
    ///   位移量 <c>= -tan(θt - θi)</c>；</item>
    /// <item>方向沿 <c>-n</c>（朝玻璃内部），乘一个随屏幕高度缩放的强度系数。</item>
    /// </list>
    ///
    /// <para>这个类<b>不依赖 Unity</b>（只用 float），所以能被离线回归测试逐点验证；
    /// <see cref="GpuGlassLayer"/> 只负责把它算出的场烘进网格顶点。</para>
    /// </summary>
    public static class GlassRefraction
    {
        /// <summary>ReGlass 的强度基准：位移 ≈ 0.08 × 屏幕高度（像素）。</summary>
        public const float DefaultStrength = 0.08f;

        /// <summary>常见玻璃的折射率（冕牌玻璃 ≈ 1.52，ReGlass 默认 1.5）。</summary>
        public const float DefaultIndex = 1.5f;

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

        /// <summary>
        /// 菲涅尔边缘亮度（0~1）：入射越掠射（<paramref name="nx"/>/<paramref name="ny"/> 越垂直于视线
        /// 的主方向），反射越强，玻璃边缘越亮 —— 这就是液态玻璃那圈「白色高光边」的物理来源。
        /// </summary>
        /// <param name="nx">朝外法线 X。</param>
        /// <param name="ny">朝外法线 Y。</param>
        /// <param name="lightX">主要光源方向 X（屏幕像素空间，y 向下；一般 (0.4, 1) 表示光从上方偏左来）。</param>
        /// <param name="lightY">主要光源方向 Y。</param>
        /// <param name="power">聚光指数（越大越窄）。</param>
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
