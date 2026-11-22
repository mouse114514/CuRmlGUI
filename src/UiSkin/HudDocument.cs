namespace CuRmlGUI.UiSkin
{
    /// <summary>
    /// HUD 常驻件（<c>MainView</c> 下、固定位置、非 WoundView）的玻璃化文档。
    ///
    /// 坐标取自 Prefab（<c>level1 / MainView</c>，<c>read_rects.py</c> 离线读出），
    /// 按 Unity RectTransform 规则换算成 RmlUi 绝对坐标（参考分辨率 1920×1080，
    /// pivot 全为 (0.5,0.5)，uiScale 由 <see cref="WebGuiView"/> 处理）：
    /// <code>
    /// center = (ax*W + ap.x, (1-ay)*H - ap.y)     // 屏幕向下为正
    /// left   = center.x - size.w/2    top = center.y - size.h/2
    /// </code>
    /// <list type="bullet">
    /// <item><c>Status1</c>  272.82×25.89 @ left 823.59, top 0       （原版**无底板**）</item>
    /// <item><c>Status2</c>  272.82×25.89 @ left 823.59, top 25.89   （原版**无底板**）</item>
    /// <item><c>CurrentlyHolding</c>    376.2×56.48 @ left 111.4, top 0      （原版**无底板**）</item>
    /// <item><c>CurrentlyHolding (1)</c> 376.2×19.86 @ left 111.4, top 56.48  （副文本，原版**无底板**）</item>
    /// <item><c>CraftButton</c> 72.07×72.07 @ left 0, bottom <b>9.76</b>（原版就是可点图标 → 玻璃按钮）</item>
    /// </list>
    ///
    /// <para><b>关键约束</b>：前四个在原版里**没有面板背景**，所以这里**不画玻璃底板**，
    /// 只画文本（带 font-effect 投影保证在动态背景上可读）。上一版在这里凭空加了半透明色块，
    /// 是错的——玻璃只能出现在原版真的有底板的地方（如 <c>GunMenu</c> 的 <c>gunmenubackground</c>）。</para>
    ///
    /// <para>字号与对齐**不写死**：由 <see cref="HudSkin"/> 从原版 TMP 组件实时读
    /// （<c>fontSize</c> / <c>alignment</c>）传进来，保证和原版排版一致。</para>
    /// </summary>
    internal static class HudDocument
    {
        /// <summary>一个文本件的完整几何 + 排版参数。</summary>
        internal struct TextSpec
        {
            public string ElemId;   // 外层容器 id（用于 activeSelf 显隐）
            public string TextId;   // 内层文本 id（SetElementText 的目标）
            public float Left, Top, Width, Height;
            public float FontSize;
            public string Align;    // left / center / right
        }

        internal static void Build(TextSpec[] texts, string iconCraft, string family, out string rml, out string css)
        {
            var r = new System.Text.StringBuilder();
            var c = new System.Text.StringBuilder();

            r.AppendLine("<rml>");
            r.AppendLine("<head></head>");
            r.AppendLine("<body>");

            foreach (var t in texts)
            {
                r.AppendLine("  <div id=\"" + t.ElemId + "\" class=\"hudtxt\"><div id=\"" + t.TextId + "\" class=\"line\"></div></div>");
                c.AppendLine("#" + t.ElemId + " { left: " + F(t.Left) + "px; top: " + F(t.Top)
                    + "px; width: " + F(t.Width) + "px; height: " + F(t.Height) + "px; }");
                c.AppendLine("#" + t.TextId + " { display: block; height: 100%; line-height: " + F(t.Height)
                    + "px; font-size: " + F(t.FontSize) + "px; text-align: " + t.Align
                    + "; white-space: nowrap; }");
            }

            r.AppendLine("  <div id=\"holdplate\" class=\"glassPlate\"></div>");
            r.AppendLine("  <button id=\"craft\" class=\"glassBtn\"><div id=\"craftIco\" class=\"ico\"></div></button>");
            r.AppendLine("  <div id=\"gunmenu\" class=\"glassPanel\"></div>");
            r.AppendLine("</body>");
            r.AppendLine("</rml>");

            c.Append(LiquidGlassTheme.Css);
            c.Append(Css.Replace("__FAMILY__", family ?? "").Replace("__ICON_CRAFT__", iconCraft ?? "none"));

            rml = r.ToString();
            css = c.ToString();
        }

        private static string F(float v)
        {
            // 去掉多余的 0，保持 CSS 干净
            return v.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
        }

        internal const string Css = @"
body { width: 100%; height: 100%; font-family: __FAMILY__; color: #ffffff;
       pointer-events: none; }

/* ===== 纯文本件：原版无底板 → 不画玻璃板，只画字 =====
   font-effect: shadow 保证文字在动态游戏画面上仍可读（原版 TMP 自带描边/投影）。 */
.hudtxt { position: absolute; pointer-events: none; overflow: hidden; }
.hudtxt .line { color: rgba(255,255,255,0.95);
  font-effect: shadow(2px 2px 0 rgba(0,0,0,0.75)); }

/* ===== 合成按钮：原版就是可点图标 → 玻璃按钮 ===== */
.glassBtn { position: absolute; left: 0px; bottom: 9.76px; width: 72.07px; height: 72.07px;
  border-radius: 16px; pointer-events: auto;
  background-color: rgba(255,255,255,0.09);
  box-shadow:
      inset 0 1px 1px rgba(255,255,255,0.34),
      inset 0 -1px 1px rgba(255,255,255,0.12),
      0 2px 8px rgba(0,0,0,0.26); }
.glassBtn:hover { background-color: rgba(255,255,255,0.16); }
.glassBtn:active {
  background-color: rgba(0,0,0,0.22);
  box-shadow: inset 0 2px 5px rgba(0,0,0,0.55), inset 0 -1px 2px rgba(0,0,0,0.25); }
.glassBtn .ico { position: absolute; left: 50%; top: 50%; width: 48px; height: 48px;
  margin-left: -24px; margin-top: -24px; pointer-events: none;
  decorator: image(__ICON_CRAFT__ contain); }

/* ===== 手持物品图标底板：原版 uiBlockMini 是黑底白框 → 换成玻璃 =====
   HoldingImageContainer 100x100，锚点(0,1) ap(50,-50) → left 0, top 0（左上角）。
   子节点 Holding（动态物品图标）仍是原版渲染，玻璃只补底。 */
.glassPlate { position: absolute; left: 0px; top: 0px; width: 100px; height: 100px;
  border-radius: 14px; pointer-events: none;
  background-color: rgba(255,255,255,0.10);
  border-width: 1px; border-color: rgba(255,255,255,0.22);
  box-shadow:
      inset 0 1px 1px rgba(255,255,255,0.34),
      inset 0 -1px 1px rgba(255,255,255,0.12),
      0 2px 10px rgba(0,0,0,0.30); }

/* ===== 枪械菜单底板：原版 gunmenubackground 是 64x20 拉伸图 → 换成玻璃面板 =====
   只替换底板本身，菜单内的图标/文本仍是原版渲染（不 cull 子节点）。 */
.glassPanel { position: absolute; left: 50%; bottom: 238px; margin-left: -96px;
  width: 192px; height: 60px;
  border-radius: 12px; pointer-events: none;
  background-color: rgba(255,255,255,0.10);
  border-width: 1px; border-color: rgba(255,255,255,0.24);
  box-shadow:
      inset 0 1px 1px rgba(255,255,255,0.36),
      inset 0 -1px 1px rgba(255,255,255,0.14),
      0 2px 8px rgba(0,0,0,0.28); }

/* ===== 状态图标（moodles）玻璃块 =====
   HudSkin 按 moodle 运行时位置动态创建；半透明玻璃，内层原版图标从底下透出来。 */
.moodTile { position: absolute; border-radius: 12px; pointer-events: none;
  background-color: rgba(255,255,255,0.08);
  border-width: 1px; border-color: rgba(255,255,255,0.18);
  box-shadow:
      inset 0 1px 1px rgba(255,255,255,0.26),
      inset 0 -1px 1px rgba(255,255,255,0.08),
      0 2px 8px rgba(0,0,0,0.20); }
";
    }
}