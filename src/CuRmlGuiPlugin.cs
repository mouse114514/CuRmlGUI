using System;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using UnityEngine;

namespace CuRmlGUI
{
    /// <summary>
    /// CuRmlGUI — 为 CU 模组开发者提供的 HTML/CSS(RML/RCSS) UI 组件库。
    /// 基于重编译的 RmlUi 原生运行时 + SkiaSharp 合成 + Unity 纹理桥接。
    ///
    /// 本插件是「库模组」：只负责初始化原生运行时，供其他模组通过 <see cref="WebGuiView"/> 使用。
    /// </summary>
    [BepInPlugin(Guid, Name, Version)]
    public sealed class CuRmlGuiPlugin : BaseUnityPlugin
    {
        public const string Guid = "com.cu.curmlgui";
        public const string Name = "CuRmlGUI";
        public const string Version = "1.1.0";

        internal static new ManualLogSource Logger;

        private ConfigEntry<bool> _pauseSkin;

        private void Awake()
        {
            Logger = base.Logger;
            Logger.LogInfo($"{Name} v{Version} loaded. (library mod)");

            try
            {
                Native.NativeLoader.EnsureLoaded();
                Logger.LogInfo("Native runtime (WebGUINative) loaded: " + Utf8Version());
            }
            catch (Exception e)
            {
                Logger.LogError("Failed to load native runtime: " + e);
                return;
            }

            _pauseSkin = Config.Bind(
                "UiSkin", "PauseMenu", true,
                "用 RmlUi Liquid Glass 替代暂停菜单（cull 原生 pauseContainer，按钮代理回原生）。" +
                "若异常/无法操作，改 false 关闭。");

            if (_pauseSkin.Value)
            {
                var m = gameObject.AddComponent<UiSkin.PauseMenuSkin>();
                m.Log = Logger;
            }

            // 开发期诊断：F9 把全部 Canvas 的 UI 层级（sprite 名 / TMP 文本 / 按钮方法 / 屏幕矩形）
            // 写进日志。UnityPy 读不了 level1 里的 MonoBehaviour，这条是唯一精确来源。
            var probe = gameObject.AddComponent<UiSkin.UiProbe>();
            probe.Log = Logger;

            // 开发期快捷键：F8 瞬移到本层底部（直接触发 SaveMenu，省掉跑图），F7 回顶部。
            var warp = gameObject.AddComponent<UiSkin.DebugWarp>();
            warp.Log = Logger;

            var saveSkin = gameObject.AddComponent<UiSkin.SavePanelSkin>();
            saveSkin.Log = Logger;

            // HUD 常驻件（静态玻璃）：Status1/2、CurrentlyHolding、CraftButton。常驻且背景在动，
            // 默认不做实时磨砂（避免每帧整屏抓屏）；要真玻璃把 HudSkin.EnableLiveGlass 置真。
            var hud = gameObject.AddComponent<UiSkin.HudSkin>();
            hud.Log = Logger;

            var demo = gameObject.AddComponent<Presentation.LiquidGlassDemo>();
            demo.Init(KeyCode.F1, 1f, Logger, false, true);
        }

        private static string Utf8Version()
        {
            try { return Native.Utf8.FromPtr(Native.NativeMethods.wg_version()); }
            catch { return "?"; }
        }
    }
}
