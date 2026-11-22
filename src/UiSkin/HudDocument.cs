namespace CuRmlGUI.UiSkin
{
    /// <summary>
    /// HUD 常驻件（MainView 下、固定位置、非 WoundView）的玻璃化文档。
    ///
    /// 布局取自 Prefab（<c>level1 / MainView</c>，UnityPy 离线读出，逻辑 px = Canvas 参考分辨率，
    /// uiScale 由 <see cref="WebGuiView"/> 处理）：
    /// <list type="bullet">
    /// <item><c>Status1</c> / <c>Status2</c>：状态标签/值，272.82×25.89，顶部中央（锚 0.5,1）；</item>
    /// <item><c>CurrentlyHolding</c> / <c>CurrentlyHolding (1)</c>：手持名/副文本，376.2 宽，左上（锚 0,1）；</item>
    /// <item><c>CraftButton</c>：合成按钮，72×72，左下（锚 0,0，bottom 不含 H）。</item>
    /// </list>
    /// 玻璃底用「静态玻璃」（半透明填充 + inset 高光 + 外阴影），**不注册 GPU 磨砂**：
    /// HUD 常驻且背景在动，每帧抓屏+高斯会拖游戏帧率；需要实时磨砂时再切 FastMode。
    /// </summary>
    internal static class HudDocument
    {
        internal static void Build(string iconCraft, string family, out string rml, out string css)
        {
            rml = Rml;
            css = LiquidGlassTheme.Css + Css.Replace("__FAMILY__", family ?? "")
                .Replace("__ICON_CRAFT__", iconCraft);
        }

        internal const string Rml = @"
<rml>
<head></head>
<body>
  <div id=""status1"" class=""hud""><div id=""status1t"" class=""txt""></div></div>
  <div id=""status2"" class=""hud""><div id=""status2t"" class=""txt""></div></div>
  <div id=""holding"" class=""hud""><div id=""holdingt"" class=""txt big""></div></div>
  <div id=""holdingSub"" class=""hud""><div id=""holdingSubT"" class=""txt small""></div></div>
  <button id=""craft"" class=""hudBtn""><div id=""craftIco"" class=""ico""></div></button>
</body>
</rml>";

        internal const string Css = @"
body { width: 100%; height: 100%; font-family: __FAMILY__; color: #ffffff; }

/* 静态玻璃底：更透明（HUD 不遮游戏画面），圆角小，inset 高光 + 外阴影浮起。 */
.hud { position: absolute; border-radius: 10px;
  background-color: rgba(255,255,255,0.06);
  border-width: 1px; border-color: rgba(255,255,255,0.16);
  box-shadow:
      inset 0 1px 1px rgba(255,255,255,0.30),
      inset 0 -1px 1px rgba(255,255,255,0.12),
      0 2px 8px rgba(0,0,0,0.18); }
.hud .txt { display: block; text-align: center; line-height: 25.89px;
  font-size: 14px; color: rgba(255,255,255,0.82); }
.hud .txt.big  { line-height: 56.48px; font-size: 18px; color: rgba(255,255,255,0.92); }
.hud .txt.small{ line-height: 19.86px; font-size: 12px; color: rgba(255,255,255,0.60); }

/* 状态标签/值：顶部中央（锚 0.5,1，ap=0,-12.94 / -38.83） */
#status1 { left: 50%; top: 0;        margin-left: -136.41px; width: 272.82px; height: 25.89px; }
#status2 { left: 50%; top: 25.89px;  margin-left: -136.41px; width: 272.82px; height: 25.89px; }

/* 手持名/副文本：左上（锚 0,1，ap=299.5,-28.24 / -66.41） */
#holding    { left: 111.4px; top: 0;       width: 376.2px; height: 56.48px; }
#holdingSub { left: 111.4px; top: 56.48px; width: 376.2px; height: 19.86px; }

/* 合成按钮：左下（锚 0,0，ap=36.04,145.79，bottom 不含 H） */
.hudBtn { position: absolute; left: 0; bottom: 109.79px; width: 72px; height: 72px;
  border-radius: 14px;
  background-color: rgba(255,255,255,0.10);
  border-width: 1px; border-color: rgba(255,255,255,0.25);
  box-shadow:
      inset 0 1px 1px rgba(255,255,255,0.40),
      inset 0 -1px 1px rgba(255,255,255,0.18),
      0 2px 8px rgba(0,0,0,0.25); }
.hudBtn:hover { background-color: rgba(255,255,255,0.16); }
.hudBtn:active {
  background-color: rgba(0,0,0,0.22);
  box-shadow:
      inset 0 2px 5px rgba(0,0,0,0.55),
      inset 0 -1px 2px rgba(0,0,0,0.25); }
.hudBtn .ico { position: absolute; left: 50%; top: 50%; width: 48px; height: 48px;
  margin-left: -24px; margin-top: -24px; pointer-events: none;
  decorator: image(__ICON_CRAFT__ contain); }
";
    }
}
