namespace CuRmlGUI.UiSkin
{
    /// <summary>
    /// 暂停菜单的纯文档（RML + CSS），与 Unity 无关。
    /// <para>
    /// **基线版**：只有黑幕 + 面板 + 三个按钮 + tooltip，全部用静态 CSS 定位
    /// （`50%` + `margin`），不使用任何动画 transform、不使用泛光图层、不使用磨砂。
    /// 目的：先把「位置/尺寸与原版一致、没有任何重影和偏移」做对，再逐项往上加效果。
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
    <div id=""panelGlow""></div>
    <div id=""glowL""></div>
    <div id=""glowM""></div>
    <div id=""glowR""></div>
    <div id=""panel""></div>
    <div id=""ptext"">PAUSED</div>
    <button id=""left"" class=""pb""></button>
    <button id=""middle"" class=""pb""></button>
    <button id=""right"" class=""pb""></button>
    <div id=""tip""><div id=""tipName"" class=""tipn""></div><div id=""tipDesc"" class=""tipd""></div></div>
  </div>
</body>
</rml>";

        internal const string Css = @"
body { width: 100%; height: 100%; font-family: __FAMILY__; color: #ffffff; }
#pr { position: absolute; left: 0; top: 0; width: 100%; height: 100%; }
#bg { position: absolute; left: 0; top: 0; width: 100%; height: 100%; background-color: rgba(0,0,0,0.55); }
/* 泛光：独立贴图元素，坐标和面板用同一套锚点；不参与任何 transform / box-shadow。
   （box-shadow 会把元素背景烘焙进阴影纹理，尺寸/偏移一有偏差就出现重影，所以不用。） */
#panelGlow { position: absolute; left: 50%; top: 50%; width: 800px; height: 800px;
  margin-left: -400px; margin-top: -400px; opacity: 0.16;
  decorator: image(icon:glow contain); pointer-events: none; }
#glowL { position: absolute; left: 50%; top: 50%; width: 220px; height: 220px; margin-left: -350px; margin-top: 239px;
  opacity: 0.20; decorator: image(icon:spot contain); pointer-events: none; }
#glowM { position: absolute; left: 50%; top: 50%; width: 220px; height: 220px; margin-left: -110px; margin-top: 311px;
  opacity: 0.20; decorator: image(icon:spot contain); pointer-events: none; }
#glowR { position: absolute; left: 50%; top: 50%; width: 220px; height: 220px; margin-left: 130px; margin-top: 239px;
  opacity: 0.20; decorator: image(icon:spot contain); pointer-events: none; }
/* 面板：玻璃底色 + 1px 淡边 + 顶部到中段的镜面高光（线性渐变，走 shader，不碰阴影纹理） */
#panel { position: absolute; left: 50%; top: 50%; width: 600px; height: 600px;
  margin-left: -300px; margin-top: -300px; border-radius: 300px;
  background-color: rgba(28,32,42,0.62);
  border-width: 1px; border-color: rgba(255,255,255,0.18);
  decorator: linear-gradient(180deg,
      rgba(255,255,255,0.18) 0%,
      rgba(255,255,255,0.05) 26%,
      rgba(255,255,255,0.00) 60%,
      rgba(255,255,255,0.04) 100%); }
#ptext { position: absolute; left: 50%; top: 50%; width: 555.72px; height: 197.04px;
  margin-left: -277.86px; margin-top: -98.52px;
  min-height: 40px; text-align: center; font-size: 22px; color: #ffffff; }
/* 按钮：底色 + 1px 淡边 + 图标 */
.pb { position: absolute; width: 120px; height: 120px; border-radius: 60px;
  background-color: rgba(16,20,28,0.52);
  border-width: 1px; border-color: rgba(255,255,255,0.26);
  decorator: linear-gradient(180deg,
      rgba(255,255,255,0.22) 0%,
      rgba(255,255,255,0.05) 42%,
      rgba(255,255,255,0.00) 72%); }
#left   { left: 50%; top: 50%; margin-left: -300px; margin-top: 289px; decorator: image(__ICON_LEFT__ contain); }
#middle { left: 50%; top: 50%; margin-left: -60px;  margin-top: 361px; decorator: image(__ICON_MIDDLE__ contain); }
#right  { left: 50%; top: 50%; margin-left: 180px;  margin-top: 289px; decorator: image(__ICON_RIGHT__ contain); }
#tip { position: absolute; left: 0; top: 0; width: 250px; padding: 10px 12px; border-radius: 12px;
  background-color: rgba(10,12,18,0.94); opacity: 0; pointer-events: none;
  transition: opacity 0.12s; }
.tipn { font-size: 16px; font-weight: bold; color: #ffffff; }
.tipd { margin-top: 4px; font-size: 14px; color: rgba(255,255,255,0.75); }
";
    }
}
