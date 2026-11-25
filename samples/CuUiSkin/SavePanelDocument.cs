using CuRmlGUI;

namespace CuUiSkin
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
            css = FrostedGlassTheme.Css + Css.Replace("__FAMILY__", family ?? "")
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
    <div id=""capSave"" class=""cap""><div id=""capSaveN"" class=""capn"">Save &amp; Exit</div><div id=""capSaveD"" class=""capd""><div id=""capSaveD0"">Save the run and</div><div id=""capSaveD1"">return to the main menu.</div><div id=""capSaveD2""></div></div></div>
    <div id=""capCont"" class=""cap""><div id=""capContN"" class=""capn"">Save &amp; Continue</div><div id=""capContD"" class=""capd""><div id=""capContD0"">Save the run and</div><div id=""capContD1"">keep descending.</div><div id=""capContD2""></div></div></div>
    <div id=""bandTop"" class=""bandEdge""></div>
    <div id=""bandBottom"" class=""bandEdge""></div>
    <div id=""bandLeft"" class=""bandEdge""></div>
    <div id=""bandRight"" class=""bandEdge""></div>
    <div id=""layerTitle""></div>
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
/* 原版黑带（UGUI，位于玻璃之下）的可见边距上补一点细节，
   让它不像一块硬边黑矩形；这些元素都在按钮矩形之外，不会盖住磨砂。 */
.bandEdge { position: absolute; background-color: rgba(255,255,255,0.14); }
#bandTop    { left: 50%; top: 0;    width: 612px; height: 1px; margin-left: -306px; }
#bandBottom { left: 50%; top: 543px; width: 612px; height: 1px; margin-left: -306px; background-color: rgba(255,255,255,0.08); }
#bandLeft   { left: 50%; top: 0;    width: 1px; height: 545px; margin-left: -306px; background-color: rgba(255,255,255,0.06); }
#bandRight  { left: 50%; top: 0;    width: 1px; height: 545px; margin-left: 305px;  background-color: rgba(255,255,255,0.06); }
/* 层号/层名（用游戏自己的 Locale key：layer + layertitleN） */
#layerTitle { position: absolute; left: 50%; top: 430px; width: 612px; margin-left: -306px;
  text-align: center; font-size: 15px; color: rgba(255,255,255,0.55); }
/* 按钮下方说明（来自原版 UITooltip 文案） */
.cap { position: absolute; top: 300px; width: 256px; text-align: center; }
#capSave { left: 50%; margin-left: -278px; }
#capCont { left: 50%; margin-left: 22px; }
.capn { display: block; font-size: 17px; font-weight: bold; color: #ffffff; }
.capd { display: block; margin-top: 6px; font-size: 13px; line-height: 18px; color: rgba(255,255,255,0.72); }
.capd div { display: block; }
";
    }
}
