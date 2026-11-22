namespace CuRmlGUI.UiSkin
{
    /// <summary>
    /// 暂停菜单的纯文档（RML + CSS），与 Unity 无关。
    /// <para>
    /// 层级（从下到上）：<c>#bg</c>（整屏磨砂玻璃的元素 + 黑幕）→ <c>#spot</c>（跟随鼠标的光斑）
    /// → 面板/按钮（普通半透明玻璃，不磨砂）→ tooltip。
    /// </para>
    /// <para>
    /// 位置来自 Prefab（Canvas UI 单位）：按钮 120×120 @ (-240,-349)/(0,-421.2)/(240,-349)，
    /// 面板 600×600，文本 555.72×197.04。具体哪个槽位是哪个功能由调用方决定。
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
    <div id=""spot""></div>
    <div id=""panel"" class=""card""></div>
    <div id=""ptext"">PAUSED</div>
    <button id=""left"" class=""lg-button pb""></button>
    <button id=""middle"" class=""lg-button pb""></button>
    <button id=""right"" class=""lg-button pb""></button>
    <div id=""tip""><div id=""tipName"" class=""tipn""></div><div id=""tipDesc"" class=""tipd""></div></div>
  </div>
</body>
</rml>";

        internal const string Css = @"
body { width: 100%; height: 100%; font-family: __FAMILY__; color: #ffffff; }
#pr { position: absolute; left: 0; top: 0; width: 100%; height: 100%; }
/* 整屏磨砂玻璃的元素：GPU 磨砂网格挂在这上面（黑幕用背景色，入场时 alpha 0 -> 0.35） */
#bg { position: absolute; left: 0; top: 0; width: 100%; height: 100%; background-color: rgba(0,0,0,0.35); }
/* 跟随鼠标的光斑（白径向渐变贴图；位置由 C# 逐帧设置） */
#spot { position: absolute; left: 0; top: 0; width: 900px; height: 900px; opacity: 0;
  decorator: image(icon:spot contain); pointer-events: none; }
/* 面板：普通半透明玻璃（不磨砂），白色泛光在外 + 白色内照在内 */
#panel { position: absolute; left: 50%; top: 50%; width: 600px; height: 600px; margin-left: -300px; margin-top: -300px; border-radius: 300px;
  background-color: rgba(28,32,42,0.55);
  border-width: 0;
  box-shadow: inset 0 0 90px 34px rgba(255,255,255,0.14),
              inset 0 2px 6px 2px rgba(255,255,255,0.42),
              0 0 60px 18px rgba(255,255,255,0.22),
              0 0 150px 40px rgba(255,255,255,0.10),
              0 12px 40px rgba(0,0,0,0.55); }
#ptext { position: absolute; left: 50%; top: 50%; width: 555.72px; height: 197.04px; margin-left: -277.86px; margin-top: -98.52px;
  min-height: 40px; text-align: center; font-size: 22px; color: #ffffff; }
/* 按钮：普通玻璃 + 白光（外/内），不要描边 */
.pb { position: absolute; width: 120px; height: 120px; border-radius: 60px;
  background-color: rgba(40,46,60,0.55);
  border-width: 0;
  box-shadow: inset 0 0 30px 10px rgba(255,255,255,0.26),
              inset 0 2px 6px 2px rgba(255,255,255,0.48),
              0 0 22px 6px rgba(255,255,255,0.45),
              0 0 55px 16px rgba(255,255,255,0.18),
              0 6px 22px rgba(0,0,0,0.55); }
#left   { left: 50%; top: 50%; margin-left: -300px; margin-top: 289px; decorator: image(__ICON_LEFT__ contain); }
#middle { left: 50%; top: 50%; margin-left: -60px;  margin-top: 361px; decorator: image(__ICON_MIDDLE__ contain); }
#right  { left: 50%; top: 50%; margin-left: 180px;  margin-top: 289px; decorator: image(__ICON_RIGHT__ contain); }
/* tooltip：跟随鼠标，超出屏幕自动收进去 */
#tip { position: absolute; left: 0; top: 0; width: 250px; padding: 10px 12px; border-radius: 12px;
  background-color: rgba(10,12,18,0.94); opacity: 0; pointer-events: none;
  transition: opacity 0.12s;
  box-shadow: 0 6px 18px 4px rgba(0,0,0,0.55); }
.tipn { font-size: 16px; font-weight: bold; color: #ffffff; }
.tipd { margin-top: 4px; font-size: 14px; color: rgba(255,255,255,0.75); }
";
    }
}
