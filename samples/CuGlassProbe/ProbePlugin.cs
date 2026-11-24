using BepInEx;
using BepInEx.Logging;
using UnityEngine;

namespace CuGlassProbe
{
    /// <summary>
    /// CuGlassProbe — CuRmlGUI 的**最小下游探针**。
    ///
    /// <para>唯一目的：在游戏里<b>同时</b>显示三块常驻面板，把「显示不出来」定位到具体档位：</para>
    /// <list type="number">
    /// <item><b>PLAIN</b>：只有 RCSS 背景/边框/圆角，不接任何 GPU 玻璃 —— 它显示 = IMGUI 呈现链路本身没问题。</item>
    /// <item><b>FROSTED</b>：<see cref="CuRmlGUI.Render.GlassMode.Frosted"/> 磨砂玻璃。</item>
    /// <item><b>LIQUID</b>：<see cref="CuRmlGUI.Render.GlassMode.Liquid"/> 液态玻璃。</item>
    /// </list>
    ///
    /// <para>三块面板各用一个独立 <see cref="CuRmlGUI.WebGuiView"/>（一个视图只能挂一个玻璃层），
    /// 互不影响，所以某一块消失时能直接指认是哪一档的问题。</para>
    ///
    /// <para>只用 CuRmlGUI 公开 API，不依赖 CCL，不引用任何游戏类型。</para>
    /// </summary>
    [BepInPlugin(Guid, "CuGlassProbe", "0.1.0")]
    [BepInDependency(CuRmlGUI.CuRmlGuiPlugin.Guid)]
    public sealed class ProbePlugin : BaseUnityPlugin
    {
        public const string Guid = "com.cu.glassprobe";

        private void Awake()
        {
            var panels = gameObject.AddComponent<ProbePanels>();
            panels.Log = Logger;
            Logger.LogInfo("[CuGlassProbe] v" + Info.Metadata.Version
                + " loaded — 3 always-on panels: plain / frosted / liquid");
        }
    }
}
