using System;
using System.Collections.Generic;
using System.IO;
using BepInEx;
using BepInEx.Logging;
using CuRmlGUI.Render;
using UnityEngine;

namespace CuRmlGUI.Stress
{
    /// <summary>
    /// <b>临时调试模块</b>：玻璃层生命周期的自动化压力测试 + 内存采集编排。
    ///
    /// <para><b>命名空间叫 <c>Stress</c> 而不是 <c>Debug</c>。</b>后者会和
    /// <c>UnityEngine.Debug</c> 撞名，本库所有 <c>Debug.LogWarning</c> 都会被解析到命名空间上。
    ///
    /// <para><b>为什么有它。</b>发布前的内存门禁需要一段<b>真实运行</b>的数据，
    /// 而手工反复开关面板、切磨砂/液态档位五分钟既不现实也会累。
    /// 这个模块把那段「人肉操作」自动化：</para>
    /// <list type="number">
    /// <item>自己 arm <c>CuMemProbe</c>（写 <c>memwatch.armed</c>），不用人管；</item>
    /// <item>按固定节奏 <b>创建 → 显示 → 切档位 → 重建网格 → 销毁</b> 玻璃层，
    /// 每一轮都完整走一遍 RT 分配与释放路径；</item>
    /// <item>到点后解除 arm，把采集到的 CSV 路径打进日志。</item>
    /// </list>
    ///
    /// <para><b>零成本启用：</b>插件目录下没有 <c>memstress.cfg</c> 就完全不启动，
    /// 正常游玩与发行版行为不变。用法：在 <c>plugins\CuRmlGUI\</c> 下放一个
    /// <c>memstress.cfg</c>（内容可空，或写 <c>Duration=300</c>），
    /// 游戏里按 <b>Insert</b> 开始、<b>Delete</b> 提前结束。</para>
    /// </summary>
    internal static class MemStressHarness
    {
        private const string CfgName = "memstress.cfg";
        private const string ArmName = "memwatch.armed";

        private static ManualLogSource _log;
        private static string _pluginDir;
        private static bool _cfgPresent;

        private static HarnessMono _runner;
        private static bool _running;

        /// <summary>由 CuRmlGuiPlugin.Awake 调一次。找不到 cfg 就保持关闭。</summary>
        public static void Init(ManualLogSource log, string pluginDir)
        {
            _log = log;
            _pluginDir = pluginDir;
            _cfgPresent = pluginDir != null && File.Exists(Path.Combine(pluginDir, CfgName));
            if (_cfgPresent)
                log.LogInfo("[MemStress] 已启用：按 Insert 开始自动压力测试（cfg 存在）");
        }

        /// <summary>每帧调；只在 cfg 存在时检查快捷键。</summary>
        public static void PollInput()
        {
            if (!_cfgPresent) return;

            if (Input.GetKeyDown(KeyCode.Insert)) Start();
            else if (_running && Input.GetKeyDown(KeyCode.Delete)) Stop();
        }

        private static void Start()
        {
            if (_running) return;

            var cfg = LoadConfig();
            int duration = cfg.Duration;
            int phaseSeconds = cfg.PhaseSeconds;

            // arm 采集器：路径在兄弟插件目录 plugins\CuMemProbe\
            string armedPath = ArmFile();
            try
            {
                if (armedPath != null && Directory.Exists(Path.GetDirectoryName(armedPath)))
                    File.WriteAllText(armedPath, "armed by MemStressHarness\n");
            }
            catch (Exception e)
            {
                _log?.LogWarning("[MemStress] arm 失败（采集器不会开始）：" + e.Message);
            }

            var go = new GameObject("[CuRmlGUI] MemStress Harness");
            _runner = go.AddComponent<HarnessMono>();
            _runner.Configure(duration, phaseSeconds);
            _running = true;

            _log?.LogInfo("[MemStress] 开始：时长 " + duration + "s，相位 " + phaseSeconds +
                           "s，共约 " + (duration / Mathf.Max(1, phaseSeconds)) + " 轮");
            _log?.LogInfo("[MemStress] 按 Delete 提前结束。结束后跑 tools\\mem-watch\\stop.cmd");
        }

        private static void Stop()
        {
            _running = false;
            if (_runner != null) _runner.Finish();
            Disarm();
        }

        private static void Disarm()
        {
            var p = ArmFile();
            try { if (p != null && File.Exists(p)) File.Delete(p); }
            catch (Exception) { }
        }

        private static string ArmFile()
        {
            if (_pluginDir == null) return null;
            // plugins\CuRmlGUI\ -> plugins\CuMemProbe\memwatch.armed
            var parent = Path.GetDirectoryName(_pluginDir);
            if (parent == null) return null;
            return Path.Combine(parent, "CuMemProbe", ArmName);
        }

        private static Config LoadConfig()
        {
            var c = new Config();
            try
            {
                var path = Path.Combine(_pluginDir, CfgName);
                foreach (var raw in File.ReadAllLines(path))
                {
                    var line = raw.Trim();
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    var key = line.Substring(0, eq).Trim();
                    var val = line.Substring(eq + 1).Trim();
                    if (key == "Duration" && int.TryParse(val, out int d) && d >= 10) c.Duration = d;
                    else if (key == "PhaseSeconds" && int.TryParse(val, out int p) && p >= 1) c.PhaseSeconds = p;
                }
            }
            catch (Exception e)
            {
                _log?.LogWarning("[MemStress] 读取 cfg 失败，用默认值：" + e.Message);
            }
            return c;
        }

        private sealed class Config
        {
            public int Duration = 300;
            public int PhaseSeconds = 2;
        }

        /// <summary>
        /// 驱动 MonoBehaviour。挂在临时 GameObject 上，结束时连对象一起销毁。
        /// 这里不用协程：<see cref="GpuGlassLayer.Capture()"/> 与 <see cref="GpuGlassLayer.Draw()"/>
        /// 必须发生在 <c>OnGUI</c> 里（IMGUI 合帧之后），协程做不到。
        /// </summary>
        private sealed class HarnessMono : MonoBehaviour
        {
            private int _durationFrames;
            private int _phaseFrames;
            private int _elapsed;
            private int _round;
            private int _frameNo;

            private GpuGlassLayer _glass;
            private readonly FixedRectSource _source = new FixedRectSource();
            private bool _liquid;

            public void Configure(int durationSeconds, int phaseSeconds)
            {
                _durationFrames = durationSeconds * 60;
                _phaseFrames = Mathf.Max(1, phaseSeconds) * 60;
            }

            private void Update()
            {
                _elapsed++;
                _frameNo++;

                if (_elapsed >= _durationFrames)
                {
                    Finish();
                    return;
                }

                // 每相位换一次档位 + 挪一次面板：迫使 BuildLiquid/网格重建，
                // 同时走一遍完整的 ReleaseTargets → EnsureTargets 路径。
                if (_elapsed % _phaseFrames == 0 && _elapsed > 0)
                {
                    _round++;
                    _liquid = !_liquid;
                    Recreate();
                }

                if (_glass == null)
                {
                    Recreate();
                    return;
                }

                if (_glass.Visible)
                {
                    _glass.UpdateLayout(_source, 1f, 1f);
                    _glass.Blur();
                }
            }

            private void Recreate()
            {
                // 销毁 → 重新创建，每一轮都完整走一遍 RT 分配与释放。
                // 这正是「rt_count 涨 21 到底是活实例持有还是孤儿泄漏」要测的路径。
                if (_glass != null)
                {
                    _glass.Dispose();
                    _glass = null;
                }

                var g = new GpuGlassLayer();
                var c = new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);
                _source.Set(0, c + new Vector2(-170f, -20f), 520f, 320f);
                _source.Set(1, c + new Vector2(190f, 60f), 360f, 240f);
                g.Attach(new[] { "stress-0", "stress-1" });
                g.Mode = _liquid ? GlassMode.Liquid : GlassMode.Frosted;
                g.CornerRadius = 28;
                _glass = g;

                // 每三轮藏一次：Visible=false 也走一遍，确认隐藏不泄漏。
                g.Visible = _round % 3 != 2;
            }

            private void OnGUI()
            {
                if (_glass == null || !_glass.Visible || !_glass.IsAvailable) return;
                try
                {
                    _glass.Capture();
                    _glass.Draw();
                }
                catch (Exception)
                {
                    // 压力测试里不因为一帧失败就崩；下一相位会重建。
                }
            }

            public void Finish()
            {
                if (_glass != null)
                {
                    _glass.Dispose();
                    _glass = null;
                }
                var obj = gameObject;
                _running = false;
                DestroyImmediate(obj);
                Disarm();
                MemStressHarness._log?.LogInfo(
                    "[MemStress] 结束：共 " + _round + " 轮，已解除 arm。" +
                    "跑 tools\\mem-watch\\stop.cmd 出判定。");
            }

            private void OnDestroy()
            {
                try
                {
                    if (_glass != null) _glass.Dispose();
                }
                catch (Exception) { }
            }
        }

        /// <summary>
        /// 不依赖 RmlUi 的几何源：给两个固定矩形，足以驱动
        /// <see cref="GpuGlassLayer.UpdateLayout"/>。这样压力测试不用加载任何 CSS/文档。
        /// </summary>
        private sealed class FixedRectSource : IGlassRectSource
        {
            private readonly Rect[] _rects = new Rect[8];
            private readonly bool[] _valid = new bool[8];

            public void Set(int i, Vector2 center, float w, float h)
            {
                if (i < 0 || i >= _rects.Length) return;
                _rects[i] = new Rect(center.x - w * 0.5f, center.y - h * 0.5f, w, h);
                _valid[i] = true;
            }

            public bool TryGetElementRect(string id, out Rect rect)
            {
                int i = -1;
                if (id != null && id.Length > 0 && char.IsDigit(id[id.Length - 1]))
                    i = id[id.Length - 1] - '0';
                bool ok = i >= 0 && i < _rects.Length && _valid[i];
                rect = ok ? _rects[i] : default(Rect);
                return ok;
            }
        }
    }
}