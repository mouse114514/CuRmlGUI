using System;
using System.IO;
using CuRmlGUI.Native;
using CuRmlGUI.Render;
using SkiaSharp;

namespace CuRmlGUI.RenderTest
{
    /// <summary>
    /// 库级回归：**结构动态**（运行时创建 / 删除 DOM 节点、读写元素值）必须真的生效。
    ///
    /// <para>覆盖的契约：</para>
    /// <list type="bullet">
    /// <item><c>CreateElement</c> 挂出的节点会被找到（HasElement）、参与排版（盒子按 CSS 定位）、
    ///   并且**真的被画出来**（像素断言，防「创建了但不渲染」的假阳性）。</item>
    /// <item>删除一个节点后，**后面的节点要真的上移**（GetElementRect 的 y 变化）——
    ///   证明这是结构变更而不是「固定槽位 + 显隐」。</item>
    /// <item>输入框 <c>value</c> 写值 → 读值往返一致（ItemCustomizer 这类双向同步的前提）。</item>
    /// </list>
    /// </summary>
    internal static class DynamicDomTest
    {
        private const int W = 420;
        private const int H = 300;

        private const string Rml = @"
<rml>
<head></head>
<body>
  <div id=""list"" class=""dyn-list""></div>
  <input id=""field"" class=""dyn-fld"" type=""text"" />
</body>
</rml>";

        private const string Css = @"
body { width: 100%; height: 100%; background-color: #1e1e28; font-family: __FAMILY__; color: #ffffff; }
.dyn-list { position: absolute; left: 10px; top: 10px; width: 220px; height: 200px; }
/* RmlUi 对未声明 display 的元素默认按 inline 排版（width/height 会被忽略），
           动态创建的列表行必须显式 display:block —— 这也是真实用法要注意的点。 */
.dynrow { display: block; width: 192px; height: 40px;
           background-color: #e04040; padding-left: 8px; font-size: 18px; }
.dyn-fld { position: absolute; left: 260px; top: 40px; width: 140px; height: 28px; }
";

        public static int Run(bool flip, string fontPath, string family)
        {
            int failures = 0;
            Console.WriteLine($"\n=== DynamicDomTest / 结构动态 (flip={flip}) ===");

            var comp = new SkiaCompositor(W, H, flipY: flip);
            IntPtr ctx = IntPtr.Zero;
            try
            {
                ctx = PartialUpdateTest.CreateContext(comp, fontPath, family, flip, W, H);
                if (NativeMethods.wg_load_document(
                        ctx, Utf8.ToNullTerminated(Rml), Utf8.ToNullTerminated(Css.Replace("__FAMILY__", family ?? ""))) == 0)
                    throw new InvalidOperationException("load_document failed");

                // 稳定下来（前几帧会生成字体图集）。
                for (int i = 0; i < 3; i++) NativeMethods.wg_update(ctx);

                // —— 0) 创建之前：节点不存在 ——
                if (NativeMethods.wg_has_element(ctx, Utf8.ToNullTerminated("row-1")) != 0)
                {
                    failures++;
                    Console.WriteLine("  [FAIL] 创建前 HasElement 误报存在");
                }
                else Console.WriteLine("  [PASS] 创建前节点不存在");

                // —— 1) 运行时创建 3 行，挂在 <div id="list"> 下 ——
                string[] names = { "BREAD", "AMMO", "MEDKIT" };
                for (int i = 0; i < 3; i++)
                {
                    if (!CreateRow(ctx, "list", "row-" + (i + 1), names[i]))
                    {
                        failures++;
                        Console.WriteLine($"  [FAIL] 创建 row-{i + 1} 失败");
                        return failures;
                    }
                    NativeMethods.wg_update(ctx);
                }
                Console.WriteLine("  [PASS] 运行时创建 3 个节点（挂到既有容器下）");

                // —— 2) 创建出的节点参与排版：盒子高度 40、垂直依次堆叠 ——
                float x1 = 0, y1 = 0, w1 = 0, h1 = 0, x2 = 0, y2 = 0, w2 = 0, h2 = 0, y3 = 0;
                if (!Box(ctx, "row-1", out x1, out y1, out w1, out h1) ||
                    !Box(ctx, "row-2", out x2, out y2, out w2, out h2) ||
                    !Box(ctx, "row-3", out _, out y3, out _, out _))
                {
                    failures++;
                    Console.WriteLine("  [FAIL] 动态节点量不到盒子（没参与排版）");
                }
                else
                {
                    bool sizeOk = Math.Abs(w1 - 200f) <= 1f && Math.Abs(h1 - 40f) <= 1f && Math.Abs(h2 - 40f) <= 1f;
                    Log(sizeOk, $"动态节点尺寸符合 CSS（{w1:0}x{h1:0} / {w2:0}x{h2:0}）");
                    bool stackOk = y2 > y1 && y3 > y2 && Math.Abs((y2 - y1) - (y3 - y2)) <= 1f;
                    Log(stackOk, $"动态节点依次堆叠（y={y1:0},{y2:0},{y3:0}）");
                    if (!sizeOk || !stackOk) failures += 2;
                }

                // —— 3) 动态节点的文本能读写 ——
                string read1 = MarshalPtr(NativeMethods.wg_get_element_text(ctx, Utf8.ToNullTerminated("row-1")));
                bool textOk = read1 != null && read1.IndexOf("BREAD", StringComparison.Ordinal) >= 0;
                Log(textOk, "动态节点文本可读（\"" + (read1 ?? "<null>") + "\"）");
                if (!textOk) failures++;

                // —— 4) 输入框 value：写值 → 读值往返（双向同步的前提）——
                if (NativeMethods.wg_set_element_attribute(ctx, Utf8.ToNullTerminated("field"),
                        Utf8.ToNullTerminated("value"), Utf8.ToNullTerminated("hello gpu")) == 0)
                {
                    failures++;
                    Console.WriteLine("  [FAIL] 设置 input 的 value 属性失败");
                }
                else
                {
                    NativeMethods.wg_update(ctx);
                    string v = MarshalPtr(NativeMethods.wg_get_element_text(ctx, Utf8.ToNullTerminated("field")));
                    bool ok = string.Equals(v, "hello gpu", StringComparison.Ordinal);
                    Log(ok, $"输入框 value 写→读往返一致（\"{v}\"）");
                    if (!ok) failures++;
                }

                // —— 5) 删掉第一行，第二行要真的上移（结构变更，不是显隐）——
                float before = y2;
                if (NativeMethods.wg_remove_element(ctx, Utf8.ToNullTerminated("row-1")) == 0)
                {
                    failures++;
                    Console.WriteLine("  [FAIL] 删除 row-1 失败");
                }
                else
                {
                    NativeMethods.wg_update(ctx);
                    bool gone = NativeMethods.wg_has_element(ctx, Utf8.ToNullTerminated("row-1")) == 0;
                    Log(gone, "删除后 HasElement 为假");
                    if (!gone) failures++;

                    float xb = 0, yb = 0, wb = 0, hb = 0;
                    if (!Box(ctx, "row-2", out xb, out yb, out wb, out hb))
                    {
                        failures++;
                        Console.WriteLine("  [FAIL] 删除后量不到 row-2");
                    }
                    else
                    {
                        bool moved = yb < before - 1f && Math.Abs(yb - y1) <= 1f;
                        Log(moved, $"删除后后续节点真的上移（y {before:0} → {yb:0}，应到 {y1:0}）");
                        if (!moved) failures++;
                    }
                }

                // —— 6) 渲染：动态节点必须真的画出来（非翻转下做像素断言）——
                PartialUpdateTest.Step(comp, ctx, out _);
                if (!flip)
                {
                    // row-1 已删、row-2 上移到它原来的位置：该处应是行的红底 #e04040。
                    int px = (int)(x1 + 100), py = (int)(y1 + 20);
                    var c = comp.Bitmap.GetPixel(px, py);
                    bool drawn = c.Red > 150 && c.Green < 120 && c.Blue < 120;
                    Log(drawn, $"动态节点真的被渲染（px({px},{py}) = #{c.Red:X2}{c.Green:X2}{c.Blue:X2}）");
                    if (!drawn) failures++;
                }
                PartialUpdateTest.SavePng(comp.Bitmap, flip ? "dynamic-dom-flip.png" : "dynamic-dom.png");
            }
            catch (Exception e)
            {
                failures++;
                Console.WriteLine("  EXCEPTION: " + e);
            }
            finally
            {
                if (ctx != IntPtr.Zero) NativeMethods.wg_context_destroy(ctx);
                comp.Dispose();
            }

            Console.WriteLine(failures == 0 ? "  ALL DYNAMIC-DOM CHECKS PASSED" : $"  {failures} DYNAMIC-DOM CHECK(S) FAILED");
            return failures;
        }

        /// <summary>创建一个列表行并把文本填进去（模拟库存/配方列表的运行时生成）。</summary>
        private static bool CreateRow(IntPtr ctx, string parentId, string id, string text)
        {
            if (NativeMethods.wg_create_element(ctx, Utf8.ToNullTerminated(parentId), Utf8.ToNullTerminated("div"),
                    Utf8.ToNullTerminated(id), Utf8.ToNullTerminated("dynrow")) == 0)
                return false;
            return NativeMethods.wg_set_element_text(ctx, Utf8.ToNullTerminated(id), Utf8.ToNullTerminated(text)) != 0;
        }

        private static bool Box(IntPtr ctx, string id, out float x, out float y, out float w, out float h)
        {
            return NativeMethods.wg_get_element_box(ctx, Utf8.ToNullTerminated(id), out x, out y, out w, out h) != 0;
        }

        private static string MarshalPtr(IntPtr p)
        {
            if (p == IntPtr.Zero) return null;
            string s = Utf8.FromPtr(p);
            NativeMethods.wg_free_string(p);
            return s;
        }

        private static void Log(bool ok, string what)
        {
            Console.WriteLine($"  [{(ok ? "PASS" : "FAIL")}] {what}");
        }
    }
}