namespace CuRmlGUI.UiSkin
{
    /// <summary>
    /// 暂停菜单的纯文档（RML + CSS），与 Unity 无关。
    /// <para>
    /// 光影**只用库预设**：面板 <c>class="card"</c>、按钮 <c>class="lg-button"</c>（来自
    /// <see cref="LiquidGlassTheme.Css"/> 的 inset 边缘光 + 外泛光 + 对角 sheen），
    /// 这里只覆盖位置、尺寸和圆角，不再手写任何光影。
    /// </para>
    /// <para>
    /// 位置来自 Prefab（Canvas UI 单位）：面板 600×600，文本 555.72×197.04，
    /// 三个按钮 120×120 @ (-240,-349)/(0,-421.2)/(240,-349)。具体哪个槽位是哪个功能由调用方决定。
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
    <div id=""panelGlow""></div>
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
#bg { position: absolute; left: 0; top: 0; width: 100%; height: 100%; background-color: rgba(0,0,0,0.55); }
/* 外泛光用独立贴图（静态元素，渲染路径已验证正确），不用 box-shadow 的外阴影 */
#panelGlow { position: absolute; left: 50%; top: 50%; width: 900px; height: 900px;
  margin-left: -450px; margin-top: -450px; opacity: 0.12;
  decorator: image(icon:spot contain); pointer-events: none; }
/* 只覆盖位置/尺寸/圆角；光影（inset 边缘光、外泛光、sheen）全部来自 .card 预设 */
#panel { position: absolute; left: 50%; top: 50%; width: 600px; height: 600px;
  margin-left: -300px; margin-top: -300px; border-radius: 300px;
  /* 关键：只用 inset 阴影。外阴影会让 RmlUi 把「烘焙了面板背景的纹理」再画一次（泛光 quad），
     那块 quad 的位置一旦有偏差，就会看到一张错位的卡片。 */
  box-shadow: inset 0 1px 1px rgba(255,255,255,0.55),
              inset 0 -1px 1px rgba(255,255,255,0.28),
              inset 1px 0 1px rgba(255,255,255,0.18),
              inset -1px 0 1px rgba(255,255,255,0.18); }
#ptext { position: absolute; left: 50%; top: 50%; width: 555.72px; height: 197.04px;
  margin-left: -277.86px; margin-top: -98.52px;
  min-height: 40px; text-align: center; font-size: 22px; color: #ffffff; }
/* 按钮：同样是 .lg-button 预设光影，只把圆角改成圆形 */
.pb { position: absolute; width: 120px; height: 120px; border-radius: 60px;
  box-shadow: inset 0 1px 1px rgba(255,255,255,0.55),
              inset 0 -1px 1px rgba(255,255,255,0.22); }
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
