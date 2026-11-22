using System;
using BepInEx;
using BepInEx.Logging;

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

        private void Awake()
        {
            Logger = base.Logger;
            Logger.LogInfo($"{Name} v{Version} loaded. (library mod)");

            // 预加载原生运行时，尽早暴露 ABI/依赖问题。
            try
            {
                Native.NativeLoader.EnsureLoaded();
                Logger.LogInfo("Native runtime (WebGUINative) loaded: " + Utf8Version());
            }
            catch (Exception e)
            {
                Logger.LogError("Failed to load native runtime: " + e);
            }
        }

        private static string Utf8Version()
        {
            try { return Native.Utf8.FromPtr(Native.NativeMethods.wg_version()); }
            catch { return "?"; }
        }
    }
}
