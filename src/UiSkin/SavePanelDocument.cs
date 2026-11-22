namespace CuRmlGUI.UiSkin
{
    /// <summary>
    /// SaveMenu（下到本层底部弹出的「保存并离开 / 继续」）的纯文档。
    ///
    /// 布局取自 Prefab（<c>level1</c> 里 <c>SaveMenu</c>，UnityPy 离线读出）：
    /// <list type="bullet">
    /// <item>背景 <c>blackGradient</c> 612×545 @ 顶部居中（原图「顶部纯黑 → 底部透明」）；</item>
    /// <item>两个 256×256 按钮 @ (-150,-155) / (150,-155)，图标 96×96 居中（saveicon / playicon）；</item>
    /// <item>按钮下方补两行说明（用原版的 <c>UITooltip</c> 文案：saveexit/saveexitdsc、
    ///   savecontinue/savecontinuedsc）—— 原版只有图标，玻璃化后信息量太低。</item>
    /// </list>
    /// 图标是按钮的**同级**绝对定位元素，不放进 <c>&lt;button&gt;</c> 里
    /// （button 内的子元素在部分布局路径下不生成盒子，会导致装饰图不画）。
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
    <button id=""save"" class=""pb""></button>
    <button id=""cont"" class=""pb""></button>
    <div id=""icoSave"" class=""ico""></div>
    <div id=""icoCont"" class=""ico""></div>
    <div id=""capSave"" class=""cap""><div id=""capSaveN"" class=""capn""></div><div id=""capSaveD"" class=""capd""></div></div>
    <div id=""capCont"" class=""cap""><div id=""capContN"" class=""capn""></div><div id=""capContD"" class=""capd""></div></div>
  </div>
</body>
</rml>";

        internal const string Css = @"
body { width: 100%; height: 100%; font-family: __FAMILY__; color: #ffffff; }
#sp { position: absolute; left: 0; top: 0; width: 100%; height: 100%; }
/* 顶部暗角由**原版**的 blackGradient（UGUI，在玻璃之下）提供，这里不再画，
   否则 UI 纹理在玻璃之上，那块 1.0~0.7 的黑会把磨砂整个盖住。 */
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
/* 图标：按钮同级、绝对定位（左 762 / 1062，上 107，96×96） */
.ico { position: absolute; width: 96px; height: 96px; pointer-events: none; }
#icoSave { left: 50%; top: 107px; margin-left: -198px; decorator: image(__ICON_SAVE__ contain); }
#icoCont { left: 50%; top: 107px; margin-left: 102px;  decorator: image(__ICON_CONT__ contain); }
/* 按钮下方说明（来自原版 UITooltip 文案） */
.cap { position: absolute; top: 300px; width: 256px; text-align: center; }
#capSave { left: 50%; margin-left: -278px; }
#capCont { left: 50%; margin-left: 22px; }
.capn { font-size: 17px; font-weight: bold; color: #ffffff; }
.capd { margin-top: 6px; font-size: 13px; line-height: 18px; color: rgba(255,255,255,0.72); }
";
    }
}
