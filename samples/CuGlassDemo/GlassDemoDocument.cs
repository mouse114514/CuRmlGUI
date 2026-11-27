namespace CuGlassDemo
{
    /// <summary>
    /// 演示面板的文档与「演示页专属」样式（纯字符串，**不引用 BepInEx / Unity**）。
    ///
    /// <para>单独放一个文件，是为了让离线渲染回归（<c>tools/render-test</c>）能直接编译
    /// <b>同一份</b>文档：测试画出来的排版就是游戏里显示的排版，不存在两份副本漂移。</para>
    ///
    /// <para>面板本体（tint / 亮边 / 阴影 / 圆角）不在这里定义 —— 由
    /// <c>FrostedGlassTheme.Css</c> 或 <c>LiquidGlassTheme.Css</c> 提供，这样切换材质看到
    /// 的就是两套主题真实的差别。</para>
    /// </summary>
    internal static class GlassDemoDocument
    {
        public const string Rml = @"
<rml>
<head></head>
<body>
  <div id=""card"" class=""card"">
    <div id=""hud"">
      <div id=""title"">GLASS MATERIAL DEMO</div>
      <div id=""sub"">Same panel, same backdrop. Look at the world through it: frosted blurs the pixels, liquid lens-bends them.</div>
    </div>

    <div id=""keys"">
      <div id=""k1"">F8&nbsp;&nbsp;show / hide</div>
      <div id=""k2"">TAB&nbsp;&nbsp;next parameter, in this order (one key for all of them):</div>
      <div id=""k3"">1 material: frosted / liquid</div>
      <div id=""k4"">2 refraction thickness · 3 refraction strength</div>
      <div id=""k5"">4 rim highlight · 5 shape stretch</div>
      <div id=""k6"">6 index of refraction (1.00 = none), then back to 1</div>
    </div>

    <div id=""state"">
      <div id=""s1"">material  : -</div>
      <div id=""s2"">thickness : -</div>
      <div id=""s3"">strength  : -</div>
      <div id=""s4"">IOR       : -</div>
      <div id=""s5"">rim       : -</div>
    </div>
  </div>
</body>
</rml>";

        /// <summary>演示页自己的排版与文字样式。必须拼在主题 CSS <b>之后</b>。</summary>
        public const string Css = @"

/* ---- demo-only layout (the panel look itself comes from the theme preset) ---- */
body {
  width: 100%; height: 100%;
  font-family: Liberation Sans;
  font-size: 15px;
  color: #ffffff;
  pointer-events: none;
}
#card { position: absolute; left: 12%; top: 14%; width: 76%; height: 62%; }

/* RmlUi 在没有默认样式表时 div 默认 inline；必须显式 block，否则段落全挤成一行。 */
#card div { display: block; }

#hud { position: absolute; left: 34px; top: 30px; width: 80%; }
#title { font-size: 22px; font-effect: shadow(0px 1px 5px rgba(0,0,0,0.85)); }
#sub { margin-top: 8px; font-size: 13px; color: rgba(255,255,255,0.82);
       font-effect: shadow(0px 1px 4px rgba(0,0,0,0.90)); }

#keys { position: absolute; left: 34px; top: 104px; width: 80%; }
#keys div { margin-top: 6px; font-size: 14px; line-height: 20px; font-effect: shadow(0px 1px 4px rgba(0,0,0,0.90)); }

#state { position: absolute; left: 34px; bottom: 30px; width: 80%; }
#state div { margin-top: 6px; font-size: 14px; line-height: 20px; color: rgba(255,255,255,0.95);
             font-effect: shadow(0px 1px 4px rgba(0,0,0,0.90)); }
";
    }
}
