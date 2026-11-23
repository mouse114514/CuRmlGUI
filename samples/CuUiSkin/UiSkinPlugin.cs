using System;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using UnityEngine;

namespace CuUiSkin
{
    /// <summary>
    /// CuUiSkin — Casualties Unknown 原版 UGUI → CuRmlGUI 磨砂玻璃皮肤的<b>消费端模组</b>。
    ///
    /// <para>本模组是 <see cref="CuRmlGUI.CuRmlGuiPlugin"/> 的消费者：只用库的公开 API
    /// （<see cref="CuRmlGUI.WebGuiView"/> / <see cref="CuRmlGUI.WebGuiFonts"/> /
    /// <see cref="CuRmlGUI.Render.GlassMode"/>），**不修改库**。原版 RectTransform
    /// 只用于运行时读几何（<c>GetWorldCorners</c>）与 Harmony patch 签名。</para>
    ///
    /// <para>已实现的皮肤：</para>
    /// <list type="bullet">
    /// <item>HUD 镜像（<see cref="HudSkin"/>）：Status / CurrentlyHolding / 合成按钮 /
    ///   合成面板三块底板 / 状态图标行。</item>
    /// <item>暂停菜单（<see cref="PauseMenuSkin"/>）、存档菜单（<see cref="SavePanelSkin"/>）。</item>
    /// <item>F1 玻璃演示页（<see cref="FrostedGlassDemo"/>）。</item>
    /// <item>开发工具：<see cref="UiProbe"/>（F9 层级转储）、<see cref="DebugWarp"/>（F7/F8 瞬移）。</item>
    /// </list>
    /// </summary>
    [BepInPlugin("com.cu.uiskin", "CuUiSkin", "1.0.0")]
    [BepInDependency(CuRmlGUI.CuRmlGuiPlugin.Guid)]
    public sealed class UiSkinPlugin : BaseUnityPlugin
    {
        private ConfigEntry<bool> _pauseSkin;

        private void Awake()
        {
            // 原生运行时由提供者 CuRmlGUI 在它的 Awake 里加载（BepInDependency 保证它先跑）；
            // 这里不重复加载，只消费它的公开 API。

            _pauseSkin = Config.Bind(
                "UiSkin", "PauseMenu", true,
                "用 RmlUi 玻璃（磨砂）替代暂停菜单（cull 原生 pauseContainer，按钮代理回原生）。" +
                "若异常/无法操作，改 false 关闭。");

            if (_pauseSkin.Value)
            {
                var m = gameObject.AddComponent<PauseMenuSkin>();
                m.Log = Logger;
            }

            // 开发期诊断：F9 把全部 Canvas 的 UI 层级（sprite 名 / TMP 文本 / 按钮方法 / 屏幕矩形）
            // 写进日志。UnityPy 读不了 level1 里的 MonoBehaviour，这条是唯一精确来源。
            var probe = gameObject.AddComponent<UiProbe>();
            probe.Log = Logger;

            // 开发期快捷键：F8 瞬移到本层底部（直接触发 SaveMenu，省掉跑图），F7 回顶部。
            var warp = gameObject.AddComponent<DebugWarp>();
            warp.Log = Logger;

            var saveSkin = gameObject.AddComponent<SavePanelSkin>();
            saveSkin.Log = Logger;

            // HUD 常驻件（静态玻璃）：Status1/2、CurrentlyHolding、CraftButton。常驻且背景在动，
            // 默认不做实时磨砂（避免每帧整屏抓屏）；要真玻璃把 HudSkin.EnableLiveGlass 置真。
            var hud = gameObject.AddComponent<HudSkin>();
            hud.Log = Logger;

            var demo = gameObject.AddComponent<FrostedGlassDemo>();
            demo.Init(KeyCode.F1, 1f, Logger, false, true);

            Logger.LogInfo($"[CuUiSkin] v{Info.Metadata.Version} loaded. (consumer of CuRmlGUI)");
        }
    }
}
