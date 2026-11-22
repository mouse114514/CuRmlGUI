namespace CuRmlGUI.UiSkin
{
    /// <summary>
    /// 暂停菜单的纯文档（RML + CSS），与 Unity 无关。
    /// <para>
    /// 光影**只用库预设**：面板 <c>class="card"</c>、按钮 <c>class="lg-button"</c>（LiquidGlassTheme），
    /// 这里只覆盖位置/尺寸/圆角，以及把底色透明度调到 iOS 液态玻璃的区间（约 0.14~0.22）。
    /// 不再叠加任何自带贴图的「描边/光晕」—— 那些会把玻璃做成金属环。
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
    <div id=""panel"" class=""card""></div>
    <div id=""spec""></div>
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
#bg { position: absolute; left: 0; top: 0; width: 100%; height: 100%; background-color: rgba(0,0,0,0.45); }
/* 面板：预设 .card 的光影（inset 边缘光 + 对角 sheen + 外投影），只改位置/尺寸/圆角与透明度 */
#panel { position: absolute; left: 50%; top: 50%; width: 600px; height: 600px;
  margin-left: -300px; margin-top: -300px; border-radius: 300px;
  background-color: rgba(255,255,255,0.06);
  border-width: 1px; border-color: rgba(255,255,255,0.28);
  decorator: linear-gradient(135deg, rgba(255,255,255,0.20) 0%, rgba(255,255,255,0.07) 100%);
  box-shadow: 0 24px 48px rgba(0,0,0,0.35),
              inset 2px 2px 1px -1px rgba(255,255,255,0.70),
              inset -1px -1px 1px -1px rgba(255,255,255,0.35),
              inset 0 0 24px 4px rgba(255,255,255,0.06); }
#ptext { position: absolute; left: 50%; top: 50%; width: 555.72px; height: 197.04px;
  margin-left: -277.86px; margin-top: -98.52px;
  min-height: 40px; text-align: center; font-size: 22px; color: #ffffff; }
/* 跟随鼠标的镜面高光（参考实现里的 radial-gradient at cursor，用径向贴图近似） */
#spec { position: absolute; left: 0; top: 0; width: 620px; height: 620px; opacity: 0.10;
  decorator: image(icon:spot contain); pointer-events: none; }
/* 按钮：预设 .lg-button（白 0.20 玻璃 + 1px 边 + 顶部内高光），只把圆角改圆 */
.pb { position: absolute; width: 120px; height: 120px; border-radius: 60px;
  background-color: rgba(255,255,255,0.08);
  border-width: 1px; border-color: rgba(255,255,255,0.24);
  decorator: linear-gradient(180deg, rgba(255,255,255,0.22) 0%, rgba(255,255,255,0.05) 55%, rgba(255,255,255,0.00) 100%);
  box-shadow: inset 1px 1px 1px -1px rgba(255,255,255,0.80),
              inset -1px -1px 1px -1px rgba(255,255,255,0.30),
              0 6px 16px rgba(0,0,0,0.25); }
#left   { left: 50%; top: 50%; margin-left: -300px; margin-top: 289px; decorator: image(__ICON_LEFT__ contain); }
#middle { left: 50%; top: 50%; margin-left: -60px;  margin-top: 361px; decorator: image(__ICON_MIDDLE__ contain); }
#right  { left: 50%; top: 50%; margin-left: 180px;  margin-top: 289px; decorator: image(__ICON_RIGHT__ contain); }
/* tooltip：跟随鼠标，超出屏幕自动收进去 */
#tip { position: absolute; left: 0; top: 0; width: 250px; padding: 10px 12px; border-radius: 12px;
  background-color: rgba(10,12,18,0.90); opacity: 0; pointer-events: none;
  transition: opacity 0.12s;
  border-width: 1px; border-color: rgba(255,255,255,0.12); }
.tipn { font-size: 16px; font-weight: bold; color: #ffffff; }
.tipd { margin-top: 4px; font-size: 14px; color: rgba(255,255,255,0.75); }
";
    }
}
