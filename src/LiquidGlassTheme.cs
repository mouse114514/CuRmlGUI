namespace CuRmlGUI
{
    /// <summary>
    /// <b>液态玻璃</b>（liquid glass）主题预设：几乎全透明 + 真实折射 + 一圈高光边缘。
    ///
    /// <para><b>它和 <see cref="FrostedGlassTheme"/> 是两种材质，不是强弱两档。</b>
    /// 磨砂玻璃靠高斯模糊把背景「抹掉」；液态玻璃<b>完全不模糊</b>，靠
    /// <see cref="Render.GlassMode.Liquid"/> 把背景按圆角透镜<b>折射</b>（SDF + 斯涅尔定律），
    /// 所以背景的细节、颜色、动态全都保留，只是被弯折、放大、挤压 —— 看起来是「一块透明的厚玻璃」，
    /// 而不是「一块半透明的毛玻璃板」。</para>
    ///
    /// <para><b>配套的两件事（缺一不可）：</b></para>
    /// <list type="number">
    /// <item><c>EnableGpuGlass(ids, GlassMode.Liquid)</c> —— 折射由 GPU 玻璃层负责，
    ///   纯 CSS 做不出来（CSS 没有 SDF 折射）；</item>
    /// <item>加载本主题的 CSS —— 提供「近乎无色」的 tint、1px 亮边、菲涅尔高光与字形投影。</item>
    /// </list>
    ///
    /// <para>用法：</para>
    /// <code>
    /// var glass = view.EnableGpuGlass(new[] { "panel" }, GlassMode.Liquid);
    /// glass.RefractionStrength = 0.08f;   // 位移 ≈ 0.08 × 屏幕高度，按需调
    /// view.LoadDocument(rml, LiquidGlassTheme.Css + myCss);
    /// </code>
    ///
    /// <para>RML 里用 <c>class="card"</c> / <c>class="lg-button"</c>，与磨砂主题是同一套类名 ——
    /// 换主题只要换这一行 CSS 和 <c>GlassMode</c>，不用改文档结构。</para>
    ///
    /// <para>设计取舍（照 Apple Liquid Glass 的公开描述）：</para>
    /// <list type="bullet">
    /// <item><b>不做背景模糊</b>：tint 的不透明度压到 0.05~0.10，只做「一点点霜」，不能压暗背景；</item>
    /// <item><b>边缘才是主角</b>：亮边 + 折射畸变都在边缘 ~20% 的宽度内，中间必须干净透明；</item>
    /// <item><b>没有厚内阴影</b>：磨砂主题那套 inset 塑形在这里会变成「金属环」，全部去掉；</item>
    /// <item><b>外阴影很淡</b>：只负责把板子从背景里「抬」起来，不能糊成黑边。</item>
    /// </list>
    /// </summary>
    public static partial class LiquidGlassTheme
    {
        /// <summary>主题 CSS。与磨砂主题同样是 <c>.card</c> / <c>.lg-button</c> 契约，二选一使用。</summary>
        public const string Css = @"
/* ==== CuRmlGUI 液态玻璃主题预设（Liquid Glass，几乎全透明 + 折射边缘） ==== */

/* 面板：极淡 tint（只为压一点点杂色，不能当磨砂用）+ 1px 亮边 + 顶部斜向高光。
   radius 用 999px = 胶囊形（与 GpuGlassLayer.CapsuleRadius 的 min(宽,高)/2 一致，
   RmlUi 会把超过短边一半的半径夹到短边一半）。
   注意没有 inset 厚阴影 —— 液态玻璃的立体感来自折射，不来自阴影；
   外阴影交给 GpuGlassLayer 的阴影层（ReGlass 默认 0.208），CSS 不再重复画。 */
.card {
  background-color: rgba(255,255,255,0.06);
  border-width: 1px;
  border-color: rgba(255,255,255,0.38);
  border-radius: 999px;
  decorator: linear-gradient(160deg,
      rgba(255,255,255,0.16) 0%,
      rgba(255,255,255,0.04) 26%,
      rgba(255,255,255,0.00) 52%);
  box-shadow:
      inset 0 1px 0 rgba(255,255,255,0.55),
      inset 0 -1px 0 rgba(255,255,255,0.18);
}

/* 按钮：胶囊形，几乎全透明。文字加投影，保证压在任意背景上都读得清
   （液态玻璃不能靠 tint 压暗背景来救可读性）。 */
.lg-button {
  background-color: rgba(255,255,255,0.05);
  color: #ffffff;
  font-effect: shadow(0px 1px 3px rgba(0,0,0,0.75));
  border-width: 1px;
  border-color: rgba(255,255,255,0.42);
  border-radius: 999px;
  box-shadow:
      inset 0 1px 0 rgba(255,255,255,0.60),
      inset 0 -1px 0 rgba(255,255,255,0.20),
      0 4px 14px rgba(0,0,0,0.18);
}
.lg-button:hover {
  background-color: rgba(255,255,255,0.10);
  border-color: rgba(255,255,255,0.55);
}
/* 按下：折射层会跟着 GpuGlassLayer 一起变，这里只做一点点收缩感。 */
.lg-button:active {
  background-color: rgba(255,255,255,0.02);
  box-shadow:
      inset 0 1px 0 rgba(255,255,255,0.35),
      inset 0 2px 6px rgba(0,0,0,0.18),
      0 2px 8px rgba(0,0,0,0.14);
}

/* 复选框：透明凹槽 + 亮边；勾选才有颜色，未选中不靠变暗表达。 */
input[type=checkbox] {
  width: 20px;
  height: 20px;
  border-width: 1px;
  border-color: rgba(255,255,255,0.45);
  border-radius: 7px;
  background-color: rgba(255,255,255,0.05);
  box-shadow:
      inset 0 1px 0 rgba(255,255,255,0.50),
      0 2px 6px rgba(0,0,0,0.18);
  vertical-align: -4px;
}
input[type=checkbox]:hover {
  border-color: rgba(255,255,255,0.62);
  background-color: rgba(255,255,255,0.10);
}
input[type=checkbox]:checked {
  background-color: rgba(255,255,255,0.20);
  border-color: rgba(255,255,255,0.75);
}
input[type=checkbox]:active,
input[type=checkbox]:checked:active {
  background-color: rgba(255,255,255,0.02);
  box-shadow:
      inset 0 2px 6px rgba(0,0,0,0.22),
      inset 0 -1px 0 rgba(255,255,255,0.16);
}

/* 滑块：透明轨道（只有一条 1px 亮线）+ 玻璃圆钮。 */
input[type=range] {
  height: 18px;
  vertical-align: -4px;
}
input[type=range] slidertrack {
  height: 4px;
  margin-top: 7px;
  border-width: 0;
  background-color: rgba(255,255,255,0.06);
  border-radius: 2px;
  box-shadow: inset 0 0 0 1px rgba(255,255,255,0.22);
}
input[type=range] sliderprogress {
  height: 4px;
  margin-top: 0px;
  background-color: rgba(255,255,255,0.22);
  border-radius: 2px;
}
input[type=range] sliderbar {
  width: 18px;
  height: 18px;
  margin-top: 0px;
  margin-left: -9px;
  margin-right: -9px;
  border-width: 1px;
  border-color: rgba(255,255,255,0.55);
  border-radius: 9px;
  background-color: rgba(255,255,255,0.08);
  box-shadow:
      inset 0 1px 0 rgba(255,255,255,0.55),
      0 2px 6px rgba(0,0,0,0.20);
}
input[type=range] sliderbar:hover {
  border-color: rgba(255,255,255,0.70);
  background-color: rgba(255,255,255,0.14);
}
input[type=range] sliderbar:active {
  background-color: rgba(255,255,255,0.02);
  box-shadow:
      inset 0 2px 5px rgba(0,0,0,0.20),
      inset 0 -1px 0 rgba(255,255,255,0.16);
}
input[type=range] sliderarrowdec,
input[type=range] sliderarrowinc {
  display: none;
}
";
    }
}
