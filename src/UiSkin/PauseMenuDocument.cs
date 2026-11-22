namespace CuRmlGUI.UiSkin
{
    /// <summary>
    /// 暂停菜单的纯文档（RML + CSS），与 Unity 无关。
    /// <para>
    /// **位置来自 Prefab**（Canvas UI 单位）：三个按钮 120×120，分别在左(-240,-349)、中(0,-421.2)、右(240,-349)。
    /// 具体哪个槽位是哪个功能由调用方决定（读按钮自己的 onClick 方法名），这里只管画。
    /// </para>
    /// <para>
    /// 动效：入场时由 <c>SetElementProperty</c> 逐帧改宽度/圆角/字体大小来实现缩放与位移，
    /// 这样 GPU 磨砂网格（读元素盒）会跟着一起缩，不会出现「CSS 缩了、磨砂没缩」的错位。
    /// </para>
    /// </summary>
    internal static class PauseMenuDocument
    {
        internal static void Build(string iconLeft, string iconMiddle, string iconRight, string family,
            out string rml, out string css)
        {
            rml = Rml;
            css = LiquidGlassTheme.Css + Css.Replace("__FAMILY__", family ?? "")
                .Replace("__ICON_LEFT__", iconLeft)
                .Replace("__ICON_MIDDLE__", iconMiddle)
                .Replace("__ICON_RIGHT__", iconRight);
        }

        internal const string Rml = @"
<rml>
<head></head>
<body>
  <div id=""pr"">
    <div id=""bg""></div>
    <div id=""panel"" class=""card""></div>
    <div id=""ptext"">PAUSED</div>
    <button id=""left"" class=""lg-button pb""></button>
    <div id=""tipLeft"" class=""tip""><div id=""nLeft"" class=""tipn""></div><div id=""dLeft"" class=""tipd""></div></div>
    <button id=""middle"" class=""lg-button pb""></button>
    <div id=""tipMiddle"" class=""tip""><div id=""nMiddle"" class=""tipn""></div><div id=""dMiddle"" class=""tipd""></div></div>
    <button id=""right"" class=""lg-button pb""></button>
    <div id=""tipRight"" class=""tip""><div id=""nRight"" class=""tipn""></div><div id=""dRight"" class=""tipd""></div></div>
  </div>
</body>
</rml>";

        internal const string Css = @"
body { width: 100%; height: 100%; font-family: __FAMILY__; color: #ffffff; }
#pr { position: absolute; left: 0; top: 0; width: 100%; height: 100%; }
/* 背景黑幕（入场动画里逐帧改 alpha，对应原版 background.color） */
#bg { position: absolute; left: 0; top: 0; width: 100%; height: 100%; background-color: rgba(0,0,0,0.35); }
/* 面板：白色泛光在外 + 白色内照在内；外阴影必须带 spread，否则 RmlUi 会裁掉 */
#panel { position: absolute; left: 50%; top: 50%; width: 600px; height: 600px; margin-left: -300px; margin-top: -300px; border-radius: 300px;
  border-width: 0;
  box-shadow: inset 0 0 90px 34px rgba(255,255,255,0.16),
              inset 0 2px 6px 2px rgba(255,255,255,0.45),
              0 0 60px 18px rgba(255,255,255,0.26),
              0 0 150px 40px rgba(255,255,255,0.12),
              0 12px 40px rgba(0,0,0,0.55); }
#ptext { position: absolute; left: 50%; top: 50%; width: 555.72px; height: 197.04px; margin-left: -277.86px; margin-top: -98.52px;
  min-height: 40px; text-align: center; font-size: 22px; color: #ffffff; }
/* 按钮：白光向外 + 白光向内；不要描边（描边像原版白圈，用户明确不要） */
.pb { position: absolute; width: 120px; height: 120px; border-radius: 60px;
  border-width: 0;
  box-shadow: inset 0 0 30px 10px rgba(255,255,255,0.30),
              inset 0 2px 6px 2px rgba(255,255,255,0.50),
              0 0 22px 6px rgba(255,255,255,0.50),
              0 0 55px 16px rgba(255,255,255,0.20),
              0 6px 22px rgba(0,0,0,0.55); }
#left   { left: 50%; top: 50%; margin-left: -300px; margin-top: 289px; decorator: image(__ICON_LEFT__ contain); }
#middle { left: 50%; top: 50%; margin-left: -60px;  margin-top: 361px; decorator: image(__ICON_MIDDLE__ contain); }
#right  { left: 50%; top: 50%; margin-left: 180px;  margin-top: 289px; decorator: image(__ICON_RIGHT__ contain); }
/* 原版 tooltip：悬停显示在按钮上方（放下面会被屏幕底边裁掉） */
.tip { position: absolute; display: none; width: 250px; padding: 10px 12px; border-radius: 12px;
  background-color: rgba(10,12,18,0.94);
  box-shadow: 0 6px 18px 4px rgba(0,0,0,0.55); }
.tipn { font-size: 16px; font-weight: bold; color: #ffffff; }
.tipd { margin-top: 4px; font-size: 14px; color: rgba(255,255,255,0.75); }
#left:hover + #tipLeft     { display: block; left: 50%; top: 50%; margin-left: -360px; margin-top: 150px; }
#middle:hover + #tipMiddle { display: block; left: 50%; top: 50%; margin-left: -125px; margin-top: 222px; }
#right:hover + #tipRight   { display: block; left: 50%; top: 50%; margin-left: 110px;  margin-top: 150px; }
";
    }
}
