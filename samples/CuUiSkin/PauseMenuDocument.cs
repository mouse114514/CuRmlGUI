using CuRmlGUI;

namespace CuUiSkin
{
    /// <summary>
    /// 暂停菜单的纯文档（RML + CSS），与 Unity 无关。
    /// <para>
    /// <b>光影是本文件自写的</b>（<c>#panel</c> / <c>.pb</c> 上的 inset 边缘光 + 对角 sheen +
    /// 外投影 + 顶部内高光）：<c>FrostedGlassTheme.Css</c> 只是被前置为通用基底，
    /// 但这里的元素<b>没有</b>使用它的 <c>class="card"</c> / <c>class="lg-button"</c>。
    /// 底色透明度调到 iOS 磨砂玻璃的区间（约 0.14~0.22），不叠加任何自带贴图的
    /// 「描边/光晕」—— 那些会把玻璃做成金属环。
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
            css = FrostedGlassTheme.Css + Css.Replace("__FAMILY__", family ?? "")
                .Replace("__ICON_LEFT__", iconLeft)
                .Replace("__ICON_MIDDLE__", iconMiddle)
                .Replace("__ICON_RIGHT__", iconRight);
        }

        internal const string Rml = @"
<rml>
<head></head>
<body>
  <div id=""pr"">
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
/* 黑色遮罩不放在文档里：它由 PresentOnGui 在「玻璃之后、UI 之前」用一次 GPU 四边形绘制，
   这样入场动画（淡入 + 整体缩放）完全不需要重绘文档，遮罩也不会被一起缩放。 */
/* 面板：光影自写（inset 边缘光 + 对角 sheen + 外投影），不套用 FrostedGlassTheme 的 .card */
#panel { position: absolute; left: 50%; top: 50%; width: 600px; height: 600px;
  margin-left: -300px; margin-top: -300px; border-radius: 300px;
  background-color: rgba(255,255,255,0.02);
  border-width: 1px; border-color: rgba(255,255,255,0.26);
  decorator: linear-gradient(180deg, rgba(255,255,255,0.14) 0%, rgba(255,255,255,0.03) 14%, rgba(255,255,255,0.00) 32%);
  box-shadow: 0 24px 48px rgba(0,0,0,0.35),
              inset 2px 2px 1px -1px rgba(255,255,255,0.70),
              inset -1px -1px 1px -1px rgba(255,255,255,0.35),
              inset 0 0 18px 2px rgba(255,255,255,0.05); }
#ptext { position: absolute; left: 50%; top: 50%; width: 555.72px; height: 197.04px;
  margin-left: -277.86px; margin-top: -98.52px;
  min-height: 40px; text-align: center; font-size: 22px; color: #ffffff; }
/* 跟随鼠标的镜面高光（参考实现里的 radial-gradient at cursor，用径向贴图近似） */
#spec_removed_placeholder { display: none; }
/* 按钮：光影自写（白玻璃 + 1px 边 + 顶部内高光），不套用 FrostedGlassTheme 的 .lg-button */
.pb { position: absolute; width: 120px; height: 120px; border-radius: 60px;
  background-color: rgba(255,255,255,0.03);
  border-width: 1px; border-color: rgba(255,255,255,0.22);
  decorator: linear-gradient(180deg, rgba(255,255,255,0.16) 0%, rgba(255,255,255,0.03) 30%, rgba(255,255,255,0.00) 60%);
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
