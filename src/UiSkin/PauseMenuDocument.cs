namespace CuRmlGUI.UiSkin
{
    /// <summary>
    /// 暂停菜单的纯文档（RML + CSS），与 Unity 无关。
    /// <para>
    /// **位置来自 Prefab**（Canvas UI 单位）：三个按钮 120×120，分别在左(-240,-349)、中(0,-421.2)、右(240,-349)。
    /// </para>
    /// <para>
    /// **但不假设「左=返回」**：Prefab 里子物体名字（Return/Suicide/Settings）与实际贴图/onClick 并不一致，
    /// 由调用方按运行时解析出的「每个槽位是哪个功能」传入三张图标。
    /// </para>
    /// </summary>
    internal static class PauseMenuDocument
    {
        internal static void Build(
            string iconLeft, string iconMiddle, string iconRight, string family,
            string middleTint, out string rml, out string css)
        {
            rml = Rml;
            css = LiquidGlassTheme.Css + Css.Replace("__FAMILY__", family ?? "")
                .Replace("__ICON_LEFT__", iconLeft)
                .Replace("__ICON_MIDDLE__", iconMiddle)
                .Replace("__ICON_RIGHT__", iconRight)
                .Replace("__TINT__", string.IsNullOrEmpty(middleTint) ? "transparent" : middleTint);
        }

        internal const string Rml = @"
<rml>
<head></head>
<body>
  <div id=""pr"">
    <div id=""panel"" class=""card""></div>
    <div id=""ptext"">PAUSED</div>
    <button id=""left"" class=""lg-button pb""></button>
    <div id=""tipLeft"" class=""tip""><div id=""nLeft"" class=""tipn""></div><div id=""dLeft"" class=""tipd""></div></div>
    <button id=""middle"" class=""lg-button pb""></button>
    <div id=""tipMiddle"" class=""tip""><div id=""nMiddle"" class=""tipn""></div><div id=""dMiddle"" class=""tipd""></div></div>
    <button id=""right"" class=""lg-button pb""></button>
    <div id=""tipRight"" class=""tip""><div id=""nRight"" class=""tipn""></div><div id=""dRight"" class=""tipd""></div></div>
    <div id=""tint""></div>
  </div>
</body>
</rml>";

        internal const string Css = @"
body { width: 100%; height: 100%; font-family: __FAMILY__; color: #ffffff; background-color: rgba(0,0,0,0.35); }
#pr { position: absolute; left: 0; top: 0; width: 100%; height: 100%; }
/* 面板：白色泛光在外 + 白色内照（inset）在内；外阴影必须带 spread，否则 RmlUi 会裁掉 */
#panel { position: absolute; left: 50%; top: 50%; width: 600px; height: 600px; margin-left: -300px; margin-top: -300px; border-radius: 300px;
  border-width: 0;
  box-shadow: inset 0 0 70px 24px rgba(255,255,255,0.10),
              inset 0 1px 1px rgba(255,255,255,0.35),
              0 0 60px 18px rgba(255,255,255,0.26),
              0 0 150px 40px rgba(255,255,255,0.12),
              0 12px 40px rgba(0,0,0,0.55); }
#ptext { position: absolute; left: 50%; top: 50%; width: 555.72px; height: 197.04px; margin-left: -277.86px; margin-top: -98.52px;
  min-height: 60px; text-align: center; font-size: 22px; color: #ffffff; }
/* 按钮：白光向外 + 白光向内；不要描边（描边像原版白圈，用户明确不要） */
.pb { position: absolute; width: 120px; height: 120px; border-radius: 60px;
  border-width: 0;
  box-shadow: inset 0 0 22px 6px rgba(255,255,255,0.20),
              inset 0 1px 2px rgba(255,255,255,0.40),
              0 0 22px 6px rgba(255,255,255,0.50),
              0 0 55px 16px rgba(255,255,255,0.20),
              0 6px 22px rgba(0,0,0,0.55); }
#left   { left: 50%; top: 50%; margin-left: -300px; margin-top: 289px; decorator: image(__ICON_LEFT__ contain); }
#middle { left: 50%; top: 50%; margin-left: -60px;  margin-top: 361px; decorator: image(__ICON_MIDDLE__ contain); }
#right  { left: 50%; top: 50%; margin-left: 180px;  margin-top: 289px; decorator: image(__ICON_RIGHT__ contain); }
/* 中间按钮的四段红色反馈（对应原版给 Image 换 color） */
#tint { position: absolute; left: 50%; top: 50%; width: 120px; height: 120px; margin-left: -60px; margin-top: 361px;
  border-radius: 60px; background-color: __TINT__; pointer-events: none; }
/* 原版 tooltip：悬停显示在按钮下方 */
.tip { position: absolute; display: none; width: 250px; padding: 10px 12px; border-radius: 12px;
  background-color: rgba(10,12,18,0.94);
  box-shadow: 0 6px 18px 4px rgba(0,0,0,0.55); }
.tipn { font-size: 16px; font-weight: bold; color: #ffffff; }
.tipd { margin-top: 4px; font-size: 14px; color: rgba(255,255,255,0.75); }
#left:hover + #tipLeft     { display: block; left: 50%; top: 50%; margin-left: -340px; margin-top: 420px; }
#middle:hover + #tipMiddle { display: block; left: 50%; top: 50%; margin-left: -125px; margin-top: 492px; }
#right:hover + #tipRight   { display: block; left: 50%; top: 50%; margin-left: 60px;   margin-top: 420px; }
";
    }
}
