namespace CuRmlGUI.UiSkin
{
    /// <summary>
    /// 暂停菜单的纯文档（RML + CSS），与 Unity 无关。
    /// <para>
    /// **不使用 box-shadow**（包括 .card / .lg-button 预设）：RmlUi 的阴影实现会把元素背景
    /// 烘焙进一张纹理再采样/再画一次 quad，在这套渲染里那块内容会错位（表现为「偏移的卡片」）。
    /// 玻璃质感改用：半透明底色 + 1px 淡边 + linear-gradient 高光 + 独立贴图泛光。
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
    <div id=""panel""></div>
    <div id=""panelRim""></div>
    <div id=""ptext"">PAUSED</div>
    <button id=""left"" class=""pb""></button>
    <button id=""middle"" class=""pb""></button>
    <button id=""right"" class=""pb""></button>
    <div id=""rimL""></div>
    <div id=""rimM""></div>
    <div id=""rimR""></div>
    <div id=""tip""><div id=""tipName"" class=""tipn""></div><div id=""tipDesc"" class=""tipd""></div></div>
  </div>
</body>
</rml>";

        internal const string Css = @"
body { width: 100%; height: 100%; font-family: __FAMILY__; color: #ffffff; }
#pr { position: absolute; left: 0; top: 0; width: 100%; height: 100%; }
#bg { position: absolute; left: 0; top: 0; width: 100%; height: 100%; background-color: rgba(0,0,0,0.55); }
/* 外泛光：静态贴图元素（渲染路径正确），不参与阴影纹理 */
#panelGlow { position: absolute; left: 50%; top: 50%; width: 900px; height: 900px;
  margin-left: -450px; margin-top: -450px; opacity: 0.18;
  decorator: image(icon:spot contain); pointer-events: none; }
/* 边缘轮廓光（顶部最亮，贴图已带方向性） */
#panelRim { position: absolute; left: 50%; top: 50%; width: 600px; height: 600px;
  margin-left: -300px; margin-top: -300px; opacity: 0.55;
  decorator: image(icon:rim contain); pointer-events: none; }
/* 面板：半透明玻璃 + 1px 淡边 + 上亮下暗的渐变（不用 box-shadow） */
#panel { position: absolute; left: 50%; top: 50%; width: 600px; height: 600px;
  margin-left: -300px; margin-top: -300px; border-radius: 300px;
  background-color: rgba(30,34,44,0.62);
  border-width: 1px; border-color: rgba(255,255,255,0.20);
  decorator: linear-gradient(180deg,
      rgba(255,255,255,0.20) 0%,
      rgba(255,255,255,0.07) 18%,
      rgba(255,255,255,0.02) 55%,
      rgba(255,255,255,0.10) 100%); }
#ptext { position: absolute; left: 50%; top: 50%; width: 555.72px; height: 197.04px;
  margin-left: -277.86px; margin-top: -98.52px;
  min-height: 40px; text-align: center; font-size: 22px; color: #ffffff; }
/* 按钮：同款玻璃，圆形 */
.pb { position: absolute; width: 120px; height: 120px; border-radius: 60px;
  background-color: rgba(18,22,30,0.58);
  border-width: 1px; border-color: rgba(255,255,255,0.26);
  decorator: linear-gradient(180deg,
      rgba(255,255,255,0.26) 0%,
      rgba(255,255,255,0.07) 42%,
      rgba(255,255,255,0.02) 100%); }
#left   { left: 50%; top: 50%; margin-left: -300px; margin-top: 289px; decorator: image(__ICON_LEFT__ contain); }
#middle { left: 50%; top: 50%; margin-left: -60px;  margin-top: 361px; decorator: image(__ICON_MIDDLE__ contain); }
#right  { left: 50%; top: 50%; margin-left: 180px;  margin-top: 289px; decorator: image(__ICON_RIGHT__ contain); }
/* tooltip：跟随鼠标，超出屏幕自动收进去（同样不用 box-shadow） */
#rimL { position: absolute; left: 50%; top: 50%; width: 120px; height: 120px; margin-left: -300px; margin-top: 289px;
  opacity: 0.85; decorator: image(icon:rim contain); pointer-events: none; }
#rimM { position: absolute; left: 50%; top: 50%; width: 120px; height: 120px; margin-left: -60px; margin-top: 361px;
  opacity: 0.85; decorator: image(icon:rim contain); pointer-events: none; }
#rimR { position: absolute; left: 50%; top: 50%; width: 120px; height: 120px; margin-left: 180px; margin-top: 289px;
  opacity: 0.85; decorator: image(icon:rim contain); pointer-events: none; }
#tip { position: absolute; left: 0; top: 0; width: 250px; padding: 10px 12px; border-radius: 12px;
  background-color: rgba(10,12,18,0.94); opacity: 0; pointer-events: none;
  transition: opacity 0.12s;
  border-width: 1px; border-color: rgba(255,255,255,0.12); }
.tipn { font-size: 16px; font-weight: bold; color: #ffffff; }
.tipd { margin-top: 4px; font-size: 14px; color: rgba(255,255,255,0.75); }
";
    }
}
