using System.Globalization;
using System.Text;

namespace CuMemProbe
{
    /// <summary>
    /// CuMemProbe 的 <b>CSV 列契约与行格式化</b>。
    ///
    /// <para><b>为什么单独一个类。</b>这些逻辑是纯函数，但住在 <see cref="MemProbePlugin"/> 里会
    /// 被拖进 Unity / BepInEx 的类型加载链 —— <c>MemProbePlugin : BaseUnityPlugin</c>，
    /// 在裸 .NET 控制台里 JIT 它直接崩（诊断见 <c>tools\mem-watch\CsvContractTest</c>）。
    /// 拆出来后，<c>tools\mem-watch\CsvContractTest</c> 能在<b>没有 Unity</b> 的机器上
    /// 编译并执行本类，把「采集器列 ↔ 分析器列」的契约变成一条会失败的检查。
    /// 插件里只剩一行转发（<c>MemProbePlugin.Header</c> / <c>RowText</c> 都是 const / 静态转发），
    /// 所以两边不可能漂移。</para>
    /// </summary>
    public static class MemProbeCsv
    {
        private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

        private static readonly char[] FieldSep = new[] { ',' };

        /// <summary>
        /// CSV 表头（列名契约，改这里必须同步改 analyze_mem.py）。
        /// 曾是 20 列：删掉了 glass_visible —— GpuGlassLayer 是纯 C# 类，
        /// 无法枚举实例，那一列结构上就测不到，留着只会产生永远的缺失项。
        /// </summary>
        public const string Header =
            "t,elapsed_s,frame,ws_mb,gc_false_mb,gc_true_mb,gc0,gc1,gc2," +
            "rt_count,tex_count,mat_count,shd_count,glass_layers," +
            "p95_fd_ms,max_fd_ms,frames,screen_w,screen_h";

        /// <summary>一行采样的所有字段。慢采样才取的值、以及读不到值的列用 '-' 占位。</summary>
        public struct CsvRow
        {
            public double T, ElapsedS, Frame, GcFalseMb, P95FdMs, MaxFdMs, Frames, ScreenW, ScreenH;
            /// <summary>进程 WorkingSet（MB）。读不到时为 "-" —— 不能写 0，
            /// 0 会被分析器读成「内存稳定」，等于最重要的曲线凭空消失还显示健康。</summary>
            public string WsMb;
            public string GcTrueMb, Gc0, Gc1, Gc2, RtCount, TexCount, MatCount, ShdCount,
                           GlassLayers;
        }

        /// <summary>把一行拼成 CSV 文本（不含换行）。</summary>
        public static string RowText(CsvRow r)
        {
            var sb = new StringBuilder(256);
            Push(sb, r.T.ToString("F3", Invariant));
            Push(sb, r.ElapsedS.ToString("F3", Invariant));
            Push(sb, r.Frame.ToString(Invariant));
            Push(sb, r.WsMb);
            Push(sb, r.GcFalseMb.ToString(Invariant));
            Push(sb, r.GcTrueMb);
            Push(sb, r.Gc0);
            Push(sb, r.Gc1);
            Push(sb, r.Gc2);
            Push(sb, r.RtCount);
            Push(sb, r.TexCount);
            Push(sb, r.MatCount);
            Push(sb, r.ShdCount);
            Push(sb, r.GlassLayers);
            Push(sb, r.P95FdMs.ToString("F3", Invariant));
            Push(sb, r.MaxFdMs.ToString("F3", Invariant));
            Push(sb, r.Frames.ToString(Invariant));
            Push(sb, r.ScreenW.ToString(Invariant));
            sb.Append(r.ScreenH.ToString(Invariant));
            return sb.ToString();
        }

        private static void Push(StringBuilder sb, string v)
        {
            sb.Append(v).Append(FieldSep);
        }
    }
}