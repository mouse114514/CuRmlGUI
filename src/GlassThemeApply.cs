namespace CuRmlGUI
{
    /// <summary>
    /// 两套玻璃主题的<b>一步接入</b>（<see cref="LiquidGlassTheme.Apply"/> /
    /// <see cref="FrostedGlassTheme.Apply"/>）。
    ///
    /// <para>放在独立 partial 文件里，是因为 <c>Apply</c> 引用 <see cref="WebGuiView"/> 与
    /// <see cref="Render.GpuGlassLayer"/>（依赖 UnityEngine），只能进主库编译；主题的
    /// <c>Css</c> 部分仍可被离线 render-test 链接验证契约。</para>
    /// </summary>
    public static partial class LiquidGlassTheme
    {
        /// <summary>
        /// <b>一步接入液态玻璃</b>：载入主题 CSS 并启用 GPU <b>液态</b>玻璃层。
        /// 等价于 <c>view.LoadDocument(rml, Css + myCss)</c> 加
        /// <c>view.EnableGpuGlass(glassIds, GlassMode.Liquid)</c> —— 把「换风格」压成一个调用，
        /// 调用方不用再记「先启用再载入」的顺序。
        ///
        /// <para>返回的层已按本库默认参数配置（28px 圆角矩形面板、非胶囊 / 折射带厚度 13.15px /
        /// 折射率 1.5 / 色散 7.0 / 菲涅尔 0（关）/ 外阴影 0.35 / <b>无透镜</b>（<c>LensStrength=0</c>，
        /// 走 ReGlass 边缘折射 + 按形状拉伸 0.15））；要调再改
        /// <c>glass.Refraction*</c> / <c>glass.StretchStrength</c> / <c>glass.LensStrength</c> 等。
        /// 运行期切回磨砂：
        /// <c>glass.Mode = GlassMode.Frosted;</c> 并重载 <see cref="FrostedGlassTheme"/>。</para>
        /// </summary>
        /// <param name="view">目标视图。</param>
        /// <param name="rml">文档 RML（用 <c>class="card"</c> 声明玻璃面板）。</param>
        /// <param name="myCss">自定义 CSS，追加在主题之后（可覆盖主题，可为 null）。</param>
        /// <param name="glassIds">要折射的元素 id（通常就是 <c>.card</c> 的 id）。</param>
        /// <returns>GPU 玻璃层（液态档）。</returns>
        public static Render.GpuGlassLayer Apply(WebGuiView view, string rml, string myCss,
            params string[] glassIds)
        {
            if (view == null) throw new System.ArgumentNullException(nameof(view));
            view.LoadDocument(rml, Css + (myCss ?? ""));
            return view.EnableGpuGlass(glassIds ?? new string[0], Render.GlassMode.Liquid);
        }
    }

    /// <summary>
    /// 磨砂主题的一步接入（见 <see cref="LiquidGlassTheme.Apply"/> 的说明）。
    /// </summary>
    public static partial class FrostedGlassTheme
    {
        /// <summary>
        /// <b>一步接入磨砂玻璃</b>：载入主题 CSS 并启用 GPU <b>磨砂</b>玻璃层。
        /// 等价于 <c>view.LoadDocument(rml, Css + myCss)</c> 加
        /// <c>view.EnableGpuGlass(glassIds, GlassMode.Frosted)</c> —— 把「换风格」压成一个调用。
        ///
        /// <para>运行期切液态：<c>glass.Mode = GlassMode.Liquid;</c> 并重载
        /// <see cref="LiquidGlassTheme"/>。</para>
        /// </summary>
        /// <param name="view">目标视图。</param>
        /// <param name="rml">文档 RML（用 <c>class="card"</c> 声明玻璃面板）。</param>
        /// <param name="myCss">自定义 CSS，追加在主题之后（可覆盖主题，可为 null）。</param>
        /// <param name="glassIds">要玻璃化的元素 id（通常就是 <c>.card</c> 的 id）。</param>
        /// <returns>GPU 玻璃层（磨砂档）。</returns>
        public static Render.GpuGlassLayer Apply(WebGuiView view, string rml, string myCss,
            params string[] glassIds)
        {
            if (view == null) throw new System.ArgumentNullException(nameof(view));
            view.LoadDocument(rml, Css + (myCss ?? ""));
            return view.EnableGpuGlass(glassIds ?? new string[0], Render.GlassMode.Frosted);
        }
    }
}
