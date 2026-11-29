using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using BepInEx;
using UnityEngine;

namespace CuMemProbe
{
    /// <summary>
    /// 发布前的<b>运行时内存 / 性能健康采集器</b>。
    ///
    /// <para><b>为什么必须外部观测。</b>之前的性能问题都是在代码里「看着没问题」，
    /// 但没人量过真实的进程行为 —— 泄漏、GC 压力、帧时间漂移只有在<b>时间序列</b>里才看得见。
    /// 本采集器因此刻意<b>不引用被测代码</b>：它只读进程（WorkingSet / GC 计数）和 Unity 的
    /// 资源数据库（对象计数），不做任何配合。玻璃层实例数用 <c>Type.GetType</c> 反射拿，
    /// CuRmlGUI 没装时就是 0，不构成依赖。</para>
    ///
    /// <para><b>门控。</b>插件目录下有 <c>memwatch.armed</c> 才采样；没有时每 60 帧查一次文件，
    /// 零开销，正常游玩不落任何文件。驱动脚本 <c>tools\mem-watch\run_mem_check.cmd</c>
    /// 负责 arm → 起游戏 → 等 → 杀 → 分析。</para>
    ///
    /// <para><b>列名是契约。</b><see cref="Header"/> 与 <c>tools\mem-watch\analyze_mem.py</c>
    /// 必须一致；分析器对列名做严格校验，不匹配就报「契约漂移」而不是静默错读。</para>
    /// </summary>
    [BepInPlugin(Guid, Name, Version)]
    public sealed class MemProbePlugin : BaseUnityPlugin
    {
        public const string Guid = "com.cu.memprobe";
        public const string Name = "CuMemProbe";
        public const string Version = "0.1.0";

        /// <summary>CSV 表头（列名契约）。真身在 <see cref="MemProbeCsv"/>，这里是转发。</summary>
        public const string Header = MemProbeCsv.Header;

        /// <summary>配置：<c>Interval</c>（秒，默认 1）、<c>SlowEvery</c>（每几次采样跑对象计数，默认 15）。</summary>
        private float _interval = 1f;
        private int _slowEvery = 15;

        private string _pluginDir;
        private string _armedPath;
        private string _csvPath;
        private StreamWriter _writer;

        private readonly Stopwatch _clock = new Stopwatch();
        private float _elapsed;
        private int _sampleNo;
        private float _sinceLastSample;
        private long _frames;
        private float _maxFd;
        private float _p95Fd;
        private readonly float[] _fdWindow = new float[512];
        private int _fdWindowCount;

        private Type _glassType;
        private PropertyInfo _glassVisible;
        private bool _slowLogged;
        /// <summary>缓存的当前进程句柄；WorkingSet 要先 Refresh 才不是 0。</summary>
        private Process _proc;
        /// <summary>玻璃层类型解析只做一次（结果无论成功失败都缓存）。</summary>
        private bool _glassResolved;
        /// <summary>CuRmlGUI 没装时提示一次，避免把 '-' 当成「正常」。</summary>
        private bool _glassMissingLogged;
        private bool _wsLogged;

        private void Awake()
        {
            try
            {
                _pluginDir = Path.GetDirectoryName(
                    System.Reflection.Assembly.GetExecutingAssembly().Location);
                _armedPath = Path.Combine(_pluginDir, "memwatch.armed");
                LoadConfig();
            }
            catch (Exception e)
            {
                Logger.LogWarning("config failed: " + e.Message);
            }
        }

        private void LoadConfig()
        {
            var cfg = Path.Combine(_pluginDir, "memwatch.cfg");
            if (!File.Exists(cfg)) return;
            foreach (var raw in File.ReadAllLines(cfg))
            {
                var line = raw.Trim();
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                var key = line.Substring(0, eq).Trim();
                var val = line.Substring(eq + 1).Trim();
                if (key == "Interval" && float.TryParse(val, NumberStyles.Float,
                        CultureInfo.InvariantCulture, out float iv) && iv >= 0.2f) _interval = iv;
                else if (key == "SlowEvery" && int.TryParse(val, out int sv) && sv >= 1) _slowEvery = sv;
            }
        }

        private void LateUpdate()
        {
            _frames++;

            // 未 arm：60 帧查一次文件，几乎零开销。
            if (_writer == null)
            {
                if (_frames % 60 != 0) return;
                if (!File.Exists(_armedPath)) return;
                OpenCsv();
                if (_writer == null) return;
            }

            // 帧间隔窗口（用于 P95 / 最大值）。用 unscaledDeltaTime：它是不受 TimeScale 影响的
            // 真实帧耗时，正好用来发现帧时间漂移（scaled 版本会被慢放/加速污染）。
            float fd = Time.unscaledDeltaTime;
            if (fd >= 0f)
            {
                _fdWindow[_fdWindowCount % _fdWindow.Length] = fd;
                if (_fdWindowCount < _fdWindow.Length) _fdWindowCount++;
                if (fd > _maxFd) _maxFd = fd;
            }

            _sinceLastSample += Time.unscaledDeltaTime;
            if (_sinceLastSample < _interval) return;
            _sinceLastSample = 0f;

            try
            {
                _elapsed = (float)_clock.Elapsed.TotalSeconds;
                bool slow = _sampleNo % _slowEvery == 0;
                EmitRow(slow);
                _sampleNo++;
            }
            catch (Exception e)
            {
                // 绝不把异常抛回游戏主循环。
                if (!_slowLogged)
                {
                    _slowLogged = true;
                    Logger.LogError("sampling stopped: " + e);
                    CloseWriter();
                }
            }
        }

        private void OpenCsv()
        {
            var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            _csvPath = Path.Combine(_pluginDir, "memwatch-" + stamp + ".csv");
            _writer = new StreamWriter(new FileStream(_csvPath, FileMode.Create, FileAccess.Write,
                                                      FileShare.Read, 4096))
            {
                NewLine = "\n",
                AutoFlush = true,
            };
            _writer.WriteLine(Header);
            _clock.Restart();
            _elapsed = 0f;
            _sampleNo = 0;
            _fdWindowCount = 0;
            _slowLogged = false;
            Logger.LogInfo("armed: sampling every " + _interval.ToString(CultureInfo.InvariantCulture) +
                            "s -> " + _csvPath);
        }

        private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

        private void EmitRow(bool slow)
        {
            long wsBytes = WorkingSetBytes();
            var row = new MemProbeCsv.CsvRow
            {
                T = _elapsed,
                ElapsedS = _clock.Elapsed.TotalSeconds,
                Frame = _frames,
                WsMb = wsBytes <= 0 ? "-" : Mb(wsBytes).ToString("F0", Invariant),
                GcFalseMb = Mb(GC.GetTotalMemory(false)),
                // gc_true 会触发一次完整回收，属侵入式 —— 只在慢采样上取，做长期基线；
                // 每秒都取会把锯齿抹平，反而掩盖 GC 压力。
                GcTrueMb = slow ? Mb(GC.GetTotalMemory(true)).ToString(Invariant) : "-",
                Gc0 = GC.CollectionCount(0).ToString(Invariant),
                Gc1 = GC.CollectionCount(1).ToString(Invariant),
                Gc2 = GC.CollectionCount(2).ToString(Invariant),
                P95FdMs = _p95Fd * 1000f,
                MaxFdMs = _maxFd * 1000f,
                Frames = _frames,
                ScreenW = Screen.width,
                ScreenH = Screen.height,
            };

            if (slow)
                FillCounts(ref row);
            else
                row.RtCount = row.TexCount = row.MatCount = row.ShdCount =
                    row.GlassLayers = row.GlassVisible = "-";

            _maxFd = 0f;
            _p95Fd = ComputeP95();
            _writer.WriteLine(MemProbeCsv.RowText(row));
        }

        /// <summary>
        /// 进程 WorkingSet。<b>必须先 <see cref="Process.Refresh()"/> 再读</b>：
        /// Mono 里 <c>GetCurrentProcess()</c> 返回的 <c>Process</c> 其缓存值是 0，
        /// 不 Refresh 就永远读到 0 —— 而 0 会被分析器读成「内存稳定无增长」，
        /// 等于整条最重要的曲线凭空消失还显示健康。读不到就返回 0，
        /// 调用方把它写成 '-' 而不是 0。
        /// </summary>
        private long WorkingSetBytes()
        {
            if (_proc == null)
            {
                try { _proc = Process.GetCurrentProcess(); }
                catch (Exception) { return 0; }
            }
            try { _proc.Refresh(); }
            catch (Exception) { return 0; }
            long bytes = _proc.WorkingSet64;
            if (bytes <= 0 && !_wsLogged)
            {
                _wsLogged = true;
                Logger.LogWarning("WorkingSet unavailable (read as 0); ws_mb will be reported as '-'");
            }
            return bytes;
        }

        /// <summary>
        /// 对象计数（慢路径）。玻璃层实例数与 <c>Visible</c> 走反射，因此本插件<b>不引用</b>
        /// CuRmlGUI —— 被测代码没装时这两列写 '-'（而不是 0），不构成依赖。
        /// 任何一步失败就把这一批字段全置 '-'（而不是留 0）：0 会被误读成「没有泄漏」，
        /// 而 '-' 会和分析器一起在报告里显式缺失。
        /// </summary>
        private void FillCounts(ref MemProbeCsv.CsvRow row)
        {
            long rt = 0, tex = 0, mat = 0, shd = 0, layers = 0, visible = 0;
            try
            {
                rt = Resources.FindObjectsOfTypeAll<RenderTexture>().Length;
                tex = Resources.FindObjectsOfTypeAll<Texture>().Length;
                mat = Resources.FindObjectsOfTypeAll<Material>().Length;
                shd = Resources.FindObjectsOfTypeAll<Shader>().Length;

                ResolveGlassType();
                if (_glassType != null)
                {
                    var all = Resources.FindObjectsOfTypeAll(_glassType);
                    layers = all?.Length ?? 0;
                    if (layers > 0 && _glassVisible != null)
                    {
                        var v = _glassVisible.GetValue(all[0]);
                        if (v is bool b) visible = b ? 1 : 0;
                    }
                }
            }
            catch (Exception e)
            {
                if (!_slowLogged)
                {
                    _slowLogged = true;
                    Logger.LogWarning("object counting unavailable: " + e.Message);
                }
                row.RtCount = row.TexCount = row.MatCount = row.ShdCount =
                    row.GlassLayers = row.GlassVisible = "-";
                return;
            }

            row.RtCount = rt.ToString(Invariant);
            row.TexCount = tex.ToString(Invariant);
            row.MatCount = mat.ToString(Invariant);
            row.ShdCount = shd.ToString(Invariant);
            row.GlassLayers = _glassType != null ? layers.ToString(Invariant) : "-";
            row.GlassVisible = _glassType != null ? visible.ToString(Invariant) : "-";
        }

        /// <summary>
        /// 解析 CuRmlGUI 的玻璃层类型，只用一次（结果无论成败都缓存）。
        ///
        /// <b>不用 <c>Type.GetType</c>。</b>BepInEx 装载插件程序集的方式让
        /// <c>Type.GetType("..., CuRmlGUI")</c> 在游戏里返回 null —— 实测玻璃层计数
        /// 因此恒为 0，而 0 恰好是「健康」的值，门禁就对着一个从未量过的指标打了勾。
        /// 改为遍历当前 AppDomain 里已加载的程序集按 FullName 找，绕开搜索范围限制。
        /// 找不到就保持 null，调用方写 '-'：宁可显式缺失，也不能让 0 冒充「没有泄漏」。
        /// </summary>
        private void ResolveGlassType()
        {
            if (_glassResolved) return;
            _glassResolved = true;

            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type t;
                try { t = asm.GetType("CuRmlGUI.Render.GpuGlassLayer", false); }
                catch (Exception) { continue; }
                if (t == null) continue;
                _glassType = t;
                try
                {
                    _glassVisible = t.GetProperty("Visible",
                        BindingFlags.Public | BindingFlags.Instance);
                }
                catch (Exception) { _glassVisible = null; }
                break;
            }

            if (_glassType == null && !_glassMissingLogged)
            {
                _glassMissingLogged = true;
                Logger.LogWarning("CuRmlGUI glass layer type not resolvable; " +
                                 "glass_layers/glass_visible will be reported as '-'");
            }
        }

        private float ComputeP95()
        {
            if (_fdWindowCount == 0) return 0f;
            var copy = new float[_fdWindowCount];
            Array.Copy(_fdWindow, copy, _fdWindowCount);
            Array.Sort(copy);
            int idx = (int)((_fdWindowCount - 1) * 0.95f);
            return copy[idx];
        }

        private void CloseWriter()
        {
            try { _writer?.Dispose(); }
            catch { /* 收尾失败不影响游戏 */ }
            _writer = null;
        }

        private void OnDestroy()
        {
            CloseWriter();
        }

        private static double Mb(long bytes) => bytes / 1048576.0;
    }
}