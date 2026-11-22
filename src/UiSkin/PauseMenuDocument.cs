namespace CuRmlGUI.UiSkin
{
    /// <summary>
    /// 暂停菜单的纯文档（RML + CSS），与 Unity 无关。
    /// 布局全部取自 Prefab（Canvas UI 单位，50% + margin 以中心为锚点）：
    ///   面板 600×600；Text 555.72×197.04；三按钮 120×120 @ (-240,-349)/(0,-421.2)/(240,-349)。
    /// 图标由调用方给「源名」：游戏里用内存注册的 <c>icon:*</c>（不读文件、不解码），
    /// 离屏测试里用文件路径或注册纹理，布局/装饰器写法完全一致。
    /// 三个按钮后面紧跟各自的 tooltip 元素，用 <c>:hover + .tip</c> 显示（文案来自原版 UITooltip）。
    /// </summary>
    internal static class PauseMenuDocument
    {
        internal static void Build(
            string iconReturn, string iconQuit, string iconSettings, string family,
            string quitTint, out string rml, out string css)
        {
            rml = Rml;
            css = LiquidGlassTheme.Css + Css.Replace("__FAMILY__", family ?? "")
                .Replace("__ICON_RETURN__", iconReturn)
                .Replace("__ICON_QUIT__", iconQuit)
                .Replace("__ICON_SETTINGS__", iconSettings)
                .Replace("__QUIT_TINT__", string.IsNullOrEmpty(quitTint) ? "transparent" : quitTint);
        }

        internal const string Rml = @"
<rml>
<head></head>
<body>
  <div id=""pr"">
    <div id=""panel"" class=""card""></div>
    <div id=""ptext"">PAUSED</div>
    <button id=""return"" class=""lg-button pb""></button>
    <div id=""tipReturn"" class=""tip""><div id=""nReturn"" class=""tipn""></div><div id=""dReturn"" class=""tipd""></div></div>
    <button id=""suicide"" class=""lg-button pb""></button>
    <div id=""tipSuicide"" class=""tip""><div id=""nSuicide"" class=""tipn""></div><div id=""dSuicide"" class=""tipd""></div></div>
    <button id=""settings"" class=""lg-button pb""></button>
    <div id=""tipSettings"" class=""tip""><div id=""nSettings"" class=""tipn""></div><div id=""dSettings"" class=""tipd""></div></div>
    <div id=""qtint""></div>
  </div>
</body>
</rml>";

        internal const string Css = @"
body { width: 100%; height: 100%; font-family: __FAMILY__; color: #ffffff; background-color: rgba(0,0,0,0.35); }
#pr { position: absolute; left: 0; top: 0; width: 100%; height: 100%; }
/* 面板：玻璃 tint + 顶部微高光 + 蓝色泛光（外阴影必须带 spread，否则 RmlUi 会裁掉） */
#panel { position: absolute; left: 50%; top: 50%; width: 600px; height: 600px; margin-left: -300px; margin-top: -300px; border-radius: 300px;
  border-width: 0;
  box-shadow: inset 0 1px 1px rgba(255,255,255,0.30),
              0 0 50px 14px rgba(150,190,255,0.55), 0 0 110px 22px rgba(120,160,255,0.30), 0 10px 36px rgba(0,0,0,0.60); }
#ptext { position: absolute; left: 50%; top: 50%; width: 555.72px; height: 197.04px; margin-left: -277.86px; margin-top: -98.52px;
  min-height: 60px; text-align: center; font-size: 22px; color: #ffffff; }
/* 按钮：圆玻璃 + 泛光，不要描边（描边会像原版白圈） */
.pb { position: absolute; width: 120px; height: 120px; border-radius: 60px;
  border-width: 0;
  box-shadow: inset 0 1px 2px rgba(255,255,255,0.22),
              0 0 20px 6px rgba(150,190,255,0.65), 0 0 50px 12px rgba(120,160,255,0.35), 0 6px 22px rgba(0,0,0,0.60); }
#return   { left: 50%; top: 50%; margin-left: -300px; margin-top: 289px;  decorator: image(__ICON_RETURN__ contain); }
#suicide  { left: 50%; top: 50%; margin-left: -60px;  margin-top: 361px;  decorator: image(__ICON_QUIT__ contain); }
#settings { left: 50%; top: 50%; margin-left: 180px;  margin-top: 289px;  decorator: image(__ICON_SETTINGS__ contain); }
/* 自爆按钮的四段红色反馈：原版是给 Image 换 color，这里用同位置半透明叠加近似 */
#qtint { position: absolute; left: 50%; top: 50%; width: 120px; height: 120px; margin-left: -60px; margin-top: 361px;
  border-radius: 60px; background-color: __QUIT_TINT__; pointer-events: none; }
/* 原版 tooltip：悬停显示在按钮下方 */
.tip { position: absolute; display: none; width: 250px; padding: 10px 12px; border-radius: 12px;
  background-color: rgba(10,12,18,0.94);
  box-shadow: 0 6px 18px 4px rgba(0,0,0,0.55); }
.tipn { font-size: 16px; font-weight: bold; color: #ffffff; }
.tipd { margin-top: 4px; font-size: 14px; color: rgba(255,255,255,0.75); }
#return:hover + #tipReturn     { display: block; left: 50%; top: 50%; margin-left: -340px; margin-top: 420px; }
#suicide:hover + #tipSuicide   { display: block; left: 50%; top: 50%; margin-left: -125px; margin-top: 492px; }
#settings:hover + #tipSettings { display: block; left: 50%; top: 50%; margin-left: 60px;   margin-top: 420px; }
";
    }
}
