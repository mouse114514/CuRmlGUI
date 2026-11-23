using System.Text;

namespace CuRmlGUI.UiSkin
{
    /// <summary>
    /// 一个 HUD 元素的镜像角色。
    /// <para>角色决定「原版背景怎么处理」，这是所有分支的唯一判据。</para>
    /// </summary>
    internal enum HudRole
    {
        /// <summary>纯文本（原版无底板）：只镜像文本，**不画底板**。</summary>
        TextOnly,

        /// <summary>原版是块底板（黑底白框）：隐藏底板本身，画玻璃底；**内容保留原版渲染**。</summary>
        GlassPlate,

        /// <summary>原版是可点按钮（图标=整个元素）：整棵子树隐藏，玻璃按钮 + 图标 + 点击代理。</summary>
        GlassButton,
    }

    /// <summary>
    /// 一条镜像规则：**唯一的布局数据源**。
    /// 几何不写在这里——运行时从 <c>NativeName</c> 对应的 <see cref="RectTransform"/> 读，
    /// 所以窗口缩放、分辨率变化、运行时改位置都自动跟随，没有一处手写像素。
    /// </summary>
    internal struct HudSpec
    {
        /// <summary>
        /// 相对 **Canvas** 的精确路径（用 <c>/</c> 分层）。
        /// 不是「MainView 下的名字」——CraftPanel 在 MainView 下，Moodles 却是 MainView 的兄弟，
        /// 只有以 Canvas 为根、写清路径才能全部覆盖。
        /// </summary>
        public string NativeName;
        public string Id;            // 我们镜像元素的 id
        public HudRole Role;
        public string TextId;        // 文本子元素 id（TextOnly 用）
        public string Css;           // 追加的 CSS 类
        public bool HideSubtree;    // true = 连子节点一起隐藏（按钮整体替换）
    }

    /// <summary>
    /// HUD 玻璃化文档。RML 里**不放任何元素**——全部在运行时镜像时创建；
    /// 这里只提供 <see cref="Specs"/>（要镜像谁）与通用 CSS（画成什么样）。
    /// </summary>
    internal static class HudDocument
    {
        /// <summary>镜像规则表。加一个 HUD 件 = 加一行，不碰任何坐标。</summary>
        internal static readonly HudSpec[] Specs =
        {
            // —— HUD 常驻文本（原版无底板 → 只镜像文字，不画底板）——
            new HudSpec { NativeName = "MainView/Status1",              Id = "status1",    Role = HudRole.TextOnly,
                          TextId = "status1t", Css = "" },
            new HudSpec { NativeName = "MainView/Status2",              Id = "status2",    Role = HudRole.TextOnly,
                          TextId = "status2t", Css = "" },
            new HudSpec { NativeName = "MainView/CurrentlyHolding",     Id = "holding",    Role = HudRole.TextOnly,
                          TextId = "holdingt", Css = "" },
            new HudSpec { NativeName = "MainView/CurrentlyHolding (1)", Id = "holdingSub", Role = HudRole.TextOnly,
                          TextId = "holdingSubT", Css = "" },

            // —— HUD 底板：原版是块底板（黑底白框）→ 隐底板本身，画玻璃；内容保留原版渲染 ——
            // 手持物品图标容器：根节点 sprite=uiBlockMini（黑底白框）→ 只隐底板，动态物品图标保留原版
            new HudSpec { NativeName = "MainView/HoldingImageContainer", Id = "holdplate", Role = HudRole.GlassPlate,
                          Css = "glass", HideSubtree = false },
            // 枪械菜单底板：gunmenubackground 是 64x20 拉伸图 → 只隐底板，菜单内图标/文本保留原版
            new HudSpec { NativeName = "MainView/GunMenu",              Id = "gunmenu",    Role = HudRole.GlassPlate,
                          Css = "glass", HideSubtree = false },

            // —— 合成按钮：原版就是图标本身 → 整棵子树隐藏，玻璃按钮 + 图标 + 点击代理 ——
            new HudSpec { NativeName = "MainView/CraftButton",          Id = "craft",      Role = HudRole.GlassButton,
                          Css = "glassBtn", HideSubtree = true },

            // —— 合成面板底板：三块 uiBlock 拼成的大面板 → 各自换成玻璃；
            //    面板内的配方列表 / 搜索框 / 分类按钮保留原版渲染（它们是运行时动态内容）——
            new HudSpec { NativeName = "MainView/CraftPanel/Back1",     Id = "craftback1", Role = HudRole.GlassPlate,
                          Css = "glass", HideSubtree = false },
            new HudSpec { NativeName = "MainView/CraftPanel/Back1 (1)",  Id = "craftback2", Role = HudRole.GlassPlate,
                          Css = "glass", HideSubtree = false },
            new HudSpec { NativeName = "MainView/CraftPanel/Back1 (2)",  Id = "craftback3", Role = HudRole.GlassPlate,
                          Css = "glass", HideSubtree = false },
        };

        internal static void Build(string family, out string rml, out string css)
        {
            rml = "<rml><head></head><body></body></rml>";
            css = Css.Replace("__FAMILY__", family ?? "").Replace("__ICON_CRAFT__", "icon:itemcraft");
        }

        private static string Css = @"
body { width: 100%; height: 100%; font-family: __FAMILY__; color: #ffffff;
       pointer-events: none; }

/* 镜像出来的元素：几何全由运行时 SetElementProperty 给，这里只管样子 */
.hud { position: absolute; pointer-events: none; }

/* 纯文本：原版无底板 → 不画底板，只画字（阴影保证在动态画面上可读） */
.line { display: block; width: 100%; height: 100%; overflow: hidden; white-space: nowrap;
        text-align: center; color: rgba(255,255,255,0.95);
        font-effect: shadow(2px 2px 0 rgba(0,0,0,0.75)); }

/* 玻璃底板 / 面板 */
.glass { border-radius: 14px; background-color: rgba(255,255,255,0.10);
         border-width: 1px; border-color: rgba(255,255,255,0.22);
         box-shadow:
             inset 0 1px 1px rgba(255,255,255,0.34),
             inset 0 -1px 1px rgba(255,255,255,0.12),
             0 2px 10px rgba(0,0,0,0.30); }

/* 可点玻璃按钮 */
button.glassBtn { border-radius: 16px; pointer-events: auto;
                  background-color: rgba(255,255,255,0.09);
                  box-shadow:
                      inset 0 1px 1px rgba(255,255,255,0.34),
                      inset 0 -1px 1px rgba(255,255,255,0.12),
                      0 2px 8px rgba(0,0,0,0.26); }
button.glassBtn:hover  { background-color: rgba(255,255,255,0.16); }
button.glassBtn:active { background-color: rgba(0,0,0,0.22);
                         box-shadow: inset 0 2px 5px rgba(0,0,0,0.55),
                                     inset 0 -1px 2px rgba(0,0,0,0.25); }
.ico { position: absolute; left: 50%; top: 50%; width: 48px; height: 48px;
       margin-left: -24px; margin-top: -24px; pointer-events: none;
       decorator: image(__ICON_CRAFT__ contain); }

/* 状态图标（moodles）玻璃块：HudSkin 按 moodle 运行时位置动态创建 */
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