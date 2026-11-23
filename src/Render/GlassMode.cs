namespace CuRmlGUI.Render
{
    /// <summary>
    /// GPU 玻璃层的观感档位。<b>磨砂</b>（模糊）与<b>液态</b>（折射）是两种不同的材质，
    /// 不是同一效果的强弱档 —— 不要指望把其中一个调到极限就能得到另一个。
    ///
    /// <list type="table">
    /// <item>
    /// <term><see cref="Frosted"/></term>
    /// <description>磨砂玻璃：抓屏后做多级降采样 + 8 tap 高斯近似模糊，玻璃本体是「雾」。
    /// 背景细节被抹掉，只留明暗与色块。视觉目标：iOS 控制中心 / macOS 侧栏。
    /// 缺点：模糊后的画面永远比背景「糊」，玻璃越厚越像毛玻璃板，不会有透明感。</description>
    /// </item>
    /// <item>
    /// <term><see cref="Liquid"/></term>
    /// <description>液态玻璃：<b>不做任何模糊</b>，抓屏原样使用，靠<b>逐像素折射</b>
    /// （圆角矩形 SDF + 斯涅尔定律 + 菲涅尔边缘）把背景「弯折」出透镜感。
    /// 背景细节完整保留、只是被放大/挤压，所以看上去是「透明的」而不是「糊的」。
    /// 视觉目标：Apple Liquid Glass / 现实中的厚玻璃块。</description>
    /// </item>
    /// </list>
    /// </summary>
    public enum GlassMode
    {
        /// <summary>磨砂玻璃：真实高斯模糊 + 半透明 tint（<see cref="FrostedGlassTheme"/>）。</summary>
        Frosted = 0,

        /// <summary>液态玻璃：零模糊 + 圆角透镜折射 + 菲涅尔边缘（<see cref="CuRmlGUI.LiquidGlassTheme"/>）。</summary>
        Liquid = 1,
    }
}
