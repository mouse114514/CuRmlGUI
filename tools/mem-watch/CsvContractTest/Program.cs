using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using CuMemProbe;

namespace CsvContractTest
{
    /// <summary>
    /// CSV 列契约的机器校验（三方对齐）：
    /// <list type="number">
    /// <item>采集器 <see cref="MemProbeCsv.Header"/> 自身：列名非空且唯一；</item>
    /// <item>分析器 <c>analyze_mem.py</c> 的 <c>HEADER</c>：与采集器<b>逐列同序</b>相等；</item>
    /// <item><see cref="MemProbeCsv.RowText"/>：字段数 = 列数，且每个列名下确实是那一列的值
    /// （列序一旦在任一侧漂移，这里立刻失败，而不是等下游采出一份读不懂的数据）。</item>
    /// </list>
    /// </summary>
    internal static class Program
    {
        private static int _failures;

        private static int Main()
        {
            var py = FindPython();
            Console.WriteLine("CuMemProbe CSV 列契约校验");
            Console.WriteLine("  分析器: " + (py ?? "(未找到，跳过第 2 项)"));
            Console.WriteLine();

            var cols = MemProbeCsv.Header.Split(',');
            Check(cols.Length > 0, "表头非空");
            Check(!cols.Any(c => string.IsNullOrWhiteSpace(c)), "无空列名");
            Check(cols.Distinct().Count() == cols.Length, "列名唯一（无重复）");

            if (py != null)
                CheckAgainstAnalyzer(py, cols);

            CheckRowShape(cols);
            CheckPlaceholders(cols);
            CheckColumnPositions(cols);
            CheckMissingChannel(cols);

            Console.WriteLine();
            if (_failures == 0)
            {
                Console.WriteLine("ALL CONTRACT CHECKS PASSED");
                return 0;
            }
            Console.WriteLine(_failures + " CONTRACT CHECK(S) FAILED");
            return 1;
        }

        /// <summary>把 analyze_mem.py 里 HEADER 的列名抽出来，与采集器逐列比对。</summary>
        private static void CheckAgainstAnalyzer(string py, string[] cols)
        {
            var text = File.ReadAllText(py);
            int a = text.IndexOf("HEADER = (", StringComparison.Ordinal);
            if (a < 0) { Fail("analyze_mem.py 里找不到 HEADER 定义"); return; }
            int end = text.IndexOf(".split(", a, StringComparison.Ordinal);
            if (end < 0) { Fail("HEADER 定义不闭合"); return; }

            var inner = new List<string>();
            foreach (Match m in Regex.Matches(text.Substring(a, end - a), "\"([^\"]*)\""))
                inner.Add(m.Groups[1].Value);
            var pyHeader = string.Concat(inner).Split(',').Select(s => s.Trim()).ToList();

            if (pyHeader.Count != cols.Length)
            {
                Fail(string.Format("列数不一致：采集器 {0} 列，分析器 {1} 列",
                    cols.Length, pyHeader.Count));
                return;
            }
            for (int i = 0; i < cols.Length; i++)
            {
                if (!string.Equals(cols[i].Trim(), pyHeader[i], StringComparison.Ordinal))
                    Fail(string.Format("第 {0} 列名漂移：采集器 '{1}' / 分析器 '{2}'",
                        i + 1, cols[i], pyHeader[i]));
            }
            Check(pyHeader.SequenceEqual(cols),
                "分析器 HEADER 与采集器表头逐列同序相等（" + cols.Length + " 列）");
        }

        private static void CheckRowShape(string[] cols)
        {
            var row = SentinelRow();
            string text = TryRow(row, "哨兵行");
            if (text == null) return;
            var fields = text.Split(',');
            Check(fields.Length == cols.Length,
                string.Format("行字段数 = 列数（实际 {0} / 应为 {1}）", fields.Length, cols.Length));
        }

        /// <summary>非慢采样行：7 个慢路径列必须是 '-' 占位符，其余必须是数字。</summary>
        private static void CheckPlaceholders(string[] cols)
        {
            string text = TryRow(FastRow(), "占位行");
            if (text == null) return;
            var fields = text.Split(',');
            var slowCols = new HashSet<string>(StringComparer.Ordinal)
            {
                "gc_true_mb", "rt_count", "tex_count", "mat_count", "shd_count",
                "glass_layers", "glass_visible",
            };

            int placeholders = 0, numbers = 0;
            for (int i = 0; i < cols.Length; i++)
            {
                bool isSlow = slowCols.Contains(cols[i]);
                bool isPlaceholder = fields[i] == "-";
                if (isSlow)
                {
                    if (isPlaceholder) placeholders++;
                    else Fail("慢路径列 '" + cols[i] + "' 在非慢采样行未用 '-' 占位（值 '" + fields[i] + "'）");
                }
                else
                {
                    if (double.TryParse(fields[i],
                            System.Globalization.NumberStyles.Float,
                            System.Globalization.CultureInfo.InvariantCulture, out _)) numbers++;
                    else Fail("常规列 '" + cols[i] + "' 不是数字（值 '" + fields[i] + "'）");
                }
            }
            Check(placeholders == slowCols.Count,
                "占位符列数 = 7（实际 " + placeholders + "）");
            Check(numbers == cols.Length - slowCols.Count,
                "常规数字列全部可解析（" + numbers + "/" + (cols.Length - slowCols.Count) + "）");
        }

        /// <summary>
        /// 每列都写一个独一无二的值，验证值确实落在该列名下。
        /// 数值列比较<b>数值</b>（RowText 对部分列用 F3 格式化，字符串必然不等），
        /// 字符串列比较<b>原文</b>。
        /// </summary>
        private static void CheckColumnPositions(string[] cols)
        {
            var row = SentinelRow();
            string text = TryRow(row, "列序行");
            if (text == null) return;
            var fields = text.Split(',');

            string Expect(MemProbeCsv.CsvRow r, string col)
            {
                switch (col)
                {
                    case "t": case "elapsed_s": return "11";
                    case "frame": return "12";
                    case "ws_mb": return "13";
                    case "gc_false_mb": return "14";
                    case "gc_true_mb": return r.GcTrueMb;
                    case "gc0": return r.Gc0;
                    case "gc1": return r.Gc1;
                    case "gc2": return r.Gc2;
                    case "rt_count": return r.RtCount;
                    case "tex_count": return r.TexCount;
                    case "mat_count": return r.MatCount;
                    case "shd_count": return r.ShdCount;
                    case "glass_layers": return r.GlassLayers;
                    case "glass_visible": return r.GlassVisible;
                    case "p95_fd_ms": return "15";
                    case "max_fd_ms": return "16";
                    case "frames": return "17";
                    case "screen_w": return "18";
                    case "screen_h": return "19";
                    default: return null;
                }
            }

            bool allOk = true;
            for (int i = 0; i < cols.Length; i++)
            {
                string expect = Expect(row, cols[i]);
                if (expect == null)
                {
                    Fail("列 '" + cols[i] + "' 没有对应期望（期望表漏列？）");
                    allOk = false;
                    continue;
                }
                bool ok = expect == "-"
                    ? fields[i] == "-"
                    : double.TryParse(fields[i], System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out double v)
                      && Math.Abs(v - double.Parse(expect,
                        System.Globalization.CultureInfo.InvariantCulture)) < 1e-9;
                if (!ok)
                {
                    Fail(string.Format("列 '{0}'（第 {1} 列）的值错位：'{2}' ≠ '{3}'",
                        cols[i], i + 1, fields[i], expect));
                    allOk = false;
                }
            }
            Check(allOk, "每一列的值都落在自己列名下（列序正确）");
        }

        /// <summary>
        /// 「缺失通道」契约：读不到值时必须写成 '-'，绝不能写成 0。
        /// 0 本身就是「健康」的读数 —— ws_mb 恒为 0 时分析器会说「内存稳定」，
        /// glass_layers 恒为 0 时门禁对着一个从未真正量过的指标打勾。
        /// </summary>
        private static void CheckMissingChannel(string[] cols)
        {
            var row = SentinelRow();
            row.WsMb = "-";
            row.GlassLayers = "-";
            row.GlassVisible = "-";
            string text = TryRow(row, "缺失行");
            if (text == null) return;
            var fields = text.Split(',');

            string[] wantMissing = { "ws_mb", "glass_layers", "glass_visible" };
            bool allOk = true;
            foreach (var c in wantMissing)
            {
                int i = Array.IndexOf(cols, c);
                if (i < 0) { Fail("表头里没有 " + c); allOk = false; continue; }
                if (fields[i] != "-")
                {
                    Fail("列 '" + c + "' 的缺失值被写成了 '" + fields[i] + "'（必须是 '-'，"
                        + "写 0 会被误读成健康）");
                    allOk = false;
                }
            }
            Check(allOk, "缺失值写成 '-' 而不是 0（防假阴性）");
        }

        /// <summary>调用 <see cref="MemProbeCsv.RowText"/>，把失败显式报出来而不是炸掉整个检查。</summary>
        private static string TryRow(MemProbeCsv.CsvRow row, string what)
        {
            try
            {
                return MemProbeCsv.RowText(row);
            }
            catch (Exception e)
            {
                Fail("RowText(" + what + ") 调用失败: " + e.GetType().FullName + " | " + e.Message);
                var inner = e.InnerException;
                while (inner != null)
                {
                    Fail("  ↳ " + inner.GetType().FullName + ": " + inner.Message);
                    inner = inner.InnerException;
                }
                return null;
            }
        }

        /// <summary>
        /// 数值列各给一个独一无二的值；字符串列也给各不同的值 —— 列序错位一定暴露。
        /// </summary>
        private static MemProbeCsv.CsvRow SentinelRow()
        {
            return new MemProbeCsv.CsvRow
            {
                T = 11, ElapsedS = 11, Frame = 12, WsMb = "13", GcFalseMb = 14,
                GcTrueMb = "-", Gc0 = "100", Gc1 = "101", Gc2 = "102",
                RtCount = "103", TexCount = "104", MatCount = "105", ShdCount = "106",
                GlassLayers = "107", GlassVisible = "108",
                P95FdMs = 15, MaxFdMs = 16, Frames = 17, ScreenW = 18, ScreenH = 19,
            };
        }

        private static MemProbeCsv.CsvRow FastRow()
        {
            var r = SentinelRow();
            r.GcTrueMb = r.RtCount = r.TexCount = r.MatCount = r.ShdCount =
                r.GlassLayers = r.GlassVisible = "-";
            return r;
        }

        private static string FindPython()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            for (int i = 0; i < 8 && dir != null; i++)
            {
                var candidate = Path.Combine(dir.FullName, "analyze_mem.py");
                if (File.Exists(candidate)) return candidate;
                dir = dir.Parent;
            }
            return null;
        }

        private static void Check(bool ok, string what)
        {
            Console.WriteLine("  [" + (ok ? "PASS" : "FAIL") + "] " + what);
            if (!ok) _failures++;
        }

        private static void Fail(string what) => Check(false, what);
    }
}