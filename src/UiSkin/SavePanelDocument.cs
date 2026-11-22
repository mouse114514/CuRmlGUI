namespace CuRmlGUI.UiSkin
{
    /// <summary>
    /// SaveMenu（下到本层底部弹出的「保存并离开 / 继续」面板）的纯文档。
    ///
    /// 布局取自 Prefab（<c>level1</c> 里 <c>SaveMenu</c>，UnityPy 离线读出）：
    /// <list type="bullet">
    /// <item>整体全屏；</item>
    /// <item>背景 <c>blackGradient</c> 612×545 @ 顶部居中（pos 0,-270.7）；原图是「顶部纯黑 → 底部透明」，用 CSS 渐变等价还原；</item>
    /// <item>两个 256×256 按钮 @ (-150,-155) / (150,-155)，图标 96×96 居中（saveicon / playicon）。</item>
    /// </list>
    /// </summary>
    internal static class SavePanelDocument
    {
        internal static void Build(string iconSave, string iconContinue, string family,
            out string rml, out string css)
        {
            rml = Rml;
            css = LiquidGlassTheme.Css + Css.Replace("__FAMILY__", family ?? "")
                .Replace("__ICON_SAVE__", iconSave)
                .Replace("__ICON_CONT__", iconContinue);
        }

        internal const string Rml = @"
<rml>
<head></head>
<body>
  <div id=""sp"">
    <div id=""grad""></div>
    <button id=""save"" class=""pb""></button>
    <button id=""cont"" class=""pb""></button>
    <div id=""icoSave"" class=""ico""></div>
    <div id=""icoCont"" class=""ico""></div>
    <div id=""tip""><div id=""tipName"" class=""tipn""></div><div id=""tipDesc"" class=""tipd""></div></div>
  </div>
</body>
</rml>";

        internal const string Css = @"
body { width: 100%; height: 100%; font-family: __FAMILY__; color: #ffffff; }
#sp { position: absolute; left: 0; top: 0; width: 100%; height: 100%; }
/* 原版 blackGradient：顶部纯黑 → 底部透明，612×545，顶部居中 */
#grad { position: absolute; left: 50%; top: -2px; width: 612px; height: 545px; margin-left: -306px;
  background-color: transparent;
  decorator: linear-gradient(180deg, rgba(0,0,0,1.00) 0%, rgba(0,0,0,0.55) 45%, rgba(0,0,0,0.00) 100%); }
/* 两个 256×256 圆角方按钮（原版 uiBlockSmall 是黑底 + 1px 白环） */
.pb { position: absolute; width: 256px; height: 256px; border-radius: 28px;
  background-color: rgba(255,255,255,0.03);
  border-width: 1px; border-color: rgba(255,255,255,0.22);
  decorator: linear-gradient(180deg, rgba(255,255,255,0.14) 0%, rgba(255,255,255,0.03) 30%, rgba(255,255,255,0.00) 60%);
  box-shadow: inset 1px 1px 1px -1px rgba(255,255,255,0.80),
              inset -1px -1px 1px -1px rgba(255,255,255,0.30),
              0 8px 20px rgba(0,0,0,0.30); }
#save { left: 50%; top: 27px; margin-left: -278px; }
#cont { left: 50%; top: 27px; margin-left: 22px; }
.ico { position: absolute; width: 96px; height: 96px; pointer-events: none; }
/* 图标放在按钮之外（同级绝对定位），避免 `<button>` 内子元素不生成盒子的风险。
   按钮 #save 左边 682、#cont 左边 982，256 宽；图标 96 居中 → 左 762 / 1062，上 107。 */
#icoSave { left: 50%; top: 107px; margin-left: -198px; decorator: image(__ICON_SAVE__ contain); }
#icoCont { left: 50%; top: 107px; margin-left: 102px;  decorator: image(__ICON_CONT__ contain); }
/* tooltip：跟随鼠标，超出屏幕自动收进去（与暂停菜单同一套） */
#tip { position: absolute; left: 0; top: 0; width: 250px; padding: 10px 12px; border-radius: 12px;
  background-color: rgba(10,12,18,0.90); opacity: 0; pointer-events: none;
  transition: opacity 0.12s;
  border-width: 1px; border-color: rgba(255,255,255,0.12); }
.tipn { font-size: 16px; font-weight: bold; color: #ffffff; }
.tipd { margin-top: 4px; font-size: 14px; color: rgba(255,255,255,0.75); }
";
    }
}
