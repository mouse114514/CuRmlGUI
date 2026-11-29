using System;
using BepInEx;
using BepInEx.Logging;
using UnityEngine;

namespace CuRmlGUI
{
    /// <summary>
    /// CuRmlGUI — 为 CU 模组开发者提供的 HTML/CSS(RML/RCSS) UI 组件库。
    /// 基于重编译的 RmlUi 原生运行时 + SkiaSharp 合成 + Unity 纹理桥接。
    ///
    /// 本插件是「库模组」：只负责初始化原生运行时，供其他模组通过 <see cref="WebGuiView"/> 使用。
    ///
    /// <para><b>日志约定。</b>库内代码（<see cref="WebGuiView"/> / <see cref="Render.GpuGlassLayer"/> 等）
    /// 统一用 <c>Debug.Log*("[CuRmlGUI] …")</c> 打诊断，前缀是契约的一部分 —— 本插件在 <c>Awake</c>
    /// 里把带该前缀的 Unity 日志转发到 BepInEx <see cref="Logger"/>，否则 BepInEx 5 不捕获
    /// Unity 日志，下游作者在 <c>LogOutput.log</c> 里什么都看不到。新增库内诊断请保持该前缀。</para>
    /// </summary>
    [BepInPlugin(Guid, Name, Version)]
    public sealed class CuRmlGuiPlugin : BaseUnityPlugin
    {
        public const string Guid = "com.cu.curmlgui";
        public const string Name = "CuRmlGUI";
        public const string Version = "1.1.0";

        internal static new ManualLogSource Logger;

        private bool _forwarding;

        private void Awake()
        {
            Logger = base.Logger;
            Logger.LogInfo($"{Name} v{Version} loaded. (library mod)");

            // 库的诊断全部走 UnityEngine.Debug.*（WebGuiView / GpuGlassLayer 等），
            // 而 BepInEx 5 <b>不捕获 Unity 日志</b>（LogOutput.log 里 Unity 标记行数为 0）——
            // 下游作者排查「玻璃为什么没生效」时会看不到任何日志。这里把本库自己的
            // 日志（统一前缀 [CuRmlGUI]）转发进 BepInEx Logger，一处接管全部调用点。
            Application.logMessageReceived += OnUnityLog;

            try
            {
                Native.NativeLoader.EnsureLoaded();
                Logger.LogInfo("Native runtime (WebGUINative) loaded: " + Utf8Version());
            }
            catch (Exception e)
            {
                Logger.LogError("Failed to load native runtime: " + e);
            }

            // 临时调试模块：插件目录下有 memstress.cfg 才启用（Insert 开始 / Delete 结束），
            // 用来自动化「反复开关玻璃面板」的压力测试 + 内存采集编排。cfg 不存在则完全不启动。
            CuRmlGUI.Stress.MemStressHarness.Init(Logger,
                System.IO.Path.GetDirectoryName(
                    System.Reflection.Assembly.GetExecutingAssembly().Location));
        }

        private void Update()
        {
            CuRmlGUI.Stress.MemStressHarness.PollInput();
        }

        private void OnDestroy()
        {
            Application.logMessageReceived -= OnUnityLog;
        }

        private void OnUnityLog(string condition, string stackTrace, LogType type)
        {
            // _forwarding 防递归：BepInEx 的 ConsoleLogSource 会把日志回灌到 Unity 控制台。
            if (_forwarding) return;
            if (string.IsNullOrEmpty(condition) ||
                condition.IndexOf("[CuRmlGUI]", StringComparison.Ordinal) < 0) return;

            _forwarding = true;
            try
            {
                switch (type)
                {
                    case LogType.Error:
                    case LogType.Exception: Logger.LogError(condition); break;
                    case LogType.Warning: Logger.LogWarning(condition); break;
                    default: Logger.LogInfo(condition); break;
                }
            }
            finally
            {
                _forwarding = false;
            }
        }

        private static string Utf8Version()
        {
            try { return Native.Utf8.FromPtr(Native.NativeMethods.wg_version()); }
            catch { return "?"; }
        }
    }
}
