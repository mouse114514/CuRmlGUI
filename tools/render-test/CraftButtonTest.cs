using System;
using CuRmlGUI.Native;
using CuRmlGUI.Render;
using CuUiSkin;
using SkiaSharp;

namespace CuRmlGUI.RenderTest
{
    /// <summary>
    /// 复现「合成面板入口按钮巨大化铺满屏幕」的 DOM/几何排查。
    ///
    /// <para>目标：找出在什么条件下 <c>wg_get_element_box("craft")</c> 会返回一个
    /// 远大于按钮实际尺寸的盒子（玻璃网格随之铺满全屏）。离线无法复现游戏里的
    /// 原生 RectTransform 变化，但可以复现 RmlUi 侧的布局行为：</para>
    /// <list type="bullet">
    /// <item>创建 craft（button）+ craftico（.ico）后盒子必须等于写入值（几何契约）。</item>
    /// <item>在 body 下再创建三块大尺寸的 craftback 玻璃板（模拟合成面板打开），
    ///       craft 的盒子必须保持原值、不被兄弟元素撑大。</item>
    /// <item>对 craft 设 display:none 再恢复，盒子必须回到原值（重显不能产生巨盒）。</item>
    /// </list>
    /// </summary>
    internal static class CraftButtonTest
    {
        private const int W = 1920;
        private const int H = 1080;

        private const float CraftL = 0f, CraftT = 898.17f, CraftW = 72.07f, CraftH = 72.07f;

        public static int Run(bool flip, string fontPath, string family)
        {
            int failures = 0;
            Console.WriteLine($"\n=== CraftButtonTest / 合成面板入口按钮 (flip={flip}) ===");

            var comp = new SkiaCompositor(W, H, flipY: flip);
            IntPtr ctx = IntPtr.Zero;
            try
            {
                ctx = PartialUpdateTest.CreateContext(comp, fontPath, family, flip, W, H);

                string rml, css;
                HudDocument.Build(family ?? "", out rml, out css);
                if (NativeMethods.wg_load_document(
                        ctx, Utf8.ToNullTerminated(rml), Utf8.ToNullTerminated(css)) == 0)
                    throw new InvalidOperationException("load_document failed");
                for (int i = 0; i < 3; i++) NativeMethods.wg_update(ctx);

                // —— 1) 创建 craft 按钮 + ico，写入 72×72 ——
                if (!Create(ctx, null, "button", "craft", "hud glassBtn"))
                {
                    failures++;
                    Console.WriteLine("  [FAIL] 创建 craft 失败");
                }
                else
                {
                    Create(ctx, "craft", "div", "craftico", "ico");
                    SetBox(ctx, "craft", CraftL, CraftT, CraftW, CraftH);
                    for (int i = 0; i < 3; i++) NativeMethods.wg_update(ctx);
                    CheckBox(ctx, "craft", CraftL, CraftT, CraftW, CraftH, "craft 初始", ref failures);
                }

                // —— 2) 在 body 下创建三块大尺寸合成面板玻璃板（模拟面板打开）——
                //    尺寸故意取大：验证 craft 的盒子不会被兄弟元素撑大。
                Create(ctx, null, "div", "craftback1", "hud glass");
                Create(ctx, null, "div", "craftback2", "hud glass");
                Create(ctx, null, "div", "craftback3", "hud glass");
                SetBox(ctx, "craftback1", 360f, 140f, 1200f, 800f);
                SetBox(ctx, "craftback2", 400f, 180f, 1100f, 700f);
                SetBox(ctx, "craftback3", 500f, 240f, 900f, 600f);
                for (int i = 0; i < 3; i++) NativeMethods.wg_update(ctx);
                CheckBox(ctx, "craft", CraftL, CraftT, CraftW, CraftH, "craft 面板打开后", ref failures);

                // —— 3) display:none / 恢复，验证重显不产生巨盒 ——
                Set(ctx, "craft", "display", "none");
                for (int i = 0; i < 3; i++) NativeMethods.wg_update(ctx);
                if (Box(ctx, "craft", out _, out _, out float bw, out float bh))
                {
                    if (bw > 0.01f || bh > 0.01f)
                    {
                        failures++;
                        Console.WriteLine($"  [FAIL] craft display:none 仍量到盒子 {bw}x{bh}");
                    }
                    else
                    {
                        Console.WriteLine($"  [PASS] craft display:none 盒子为 0");
                    }
                }
                else
                {
                    Console.WriteLine($"  [PASS] craft display:none 量不到盒子（返回 0）");
                }

                Set(ctx, "craft", "display", "");
                for (int i = 0; i < 3; i++) NativeMethods.wg_update(ctx);
                CheckBox(ctx, "craft", CraftL, CraftT, CraftW, CraftH, "craft 重显后", ref failures);

                // —— 4) 把 craft 的写入值改成巨大（模拟游戏里误读到巨盒），
                //        观察玻璃层 UpdateLayout 会得到多大的 rect ——
                //        这里直接验证「巨盒会被 UpdateLayout 原样采用」这一机制，
                //        以确认库侧需要一道防线。
                float huge = 2000f;
                SetBox(ctx, "craft", 0f, 0f, huge, huge);
                for (int i = 0; i < 3; i++) NativeMethods.wg_update(ctx);
                Box(ctx, "craft", out _, out _, out float hw, out float hh);
                Console.WriteLine($"  [INFO] craft 写入 {huge}x{huge} -> 盒子量得 {hw}x{hh}");

                // 模拟玻璃层 UpdateLayout：盒子 × dpiScale（1）就是玻璃 rect。
                Console.WriteLine($"  [INFO] 玻璃 rect = 盒子 × 1 = {hw}x{hh}（>1080 即为铺满全屏）");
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

            Console.WriteLine(failures == 0 ? "  ALL CRAFT-BUTTON CHECKS PASSED" : $"  {failures} CRAFT-BUTTON CHECK(S) FAILED");
            return failures;
        }

        /// <summary>
        /// 关键单元判定：<c>wg_get_element_box</c> 返回的是 dp 还是物理像素？
        /// 在 dpi=2 的上下文里给元素写 width:72px，若盒子量得 72 → dp（玻璃 ×dpi 才转屏幕像素）；
        /// 若量得 144 → 物理像素（玻璃再 ×dpi 会双重放大 → 大屏 dpi&gt;1 时玻璃铺满全屏的根因）。
        /// </summary>
        public static int RunBoxUnit(bool flip, string fontPath, string family)
        {
            int failures = 0;
            Console.WriteLine($"\n=== CraftButtonTest / box 单位判定 (dpi=2, flip={flip}) ===");

            var comp = new SkiaCompositor(W, H, flipY: flip);
            IntPtr ctx = IntPtr.Zero;
            try
            {
                ctx = PartialUpdateTest.CreateContext(comp, fontPath, family, flip, W, H, dpi: 2f);

                string rml, css;
                HudDocument.Build(family ?? "", out rml, out css);
                if (NativeMethods.wg_load_document(
                        ctx, Utf8.ToNullTerminated(rml), Utf8.ToNullTerminated(css)) == 0)
                    throw new InvalidOperationException("load_document failed");
                for (int i = 0; i < 3; i++) NativeMethods.wg_update(ctx);

                Create(ctx, null, "button", "craft", "hud glassBtn");
                Create(ctx, "craft", "div", "craftico", "ico");
                SetBox(ctx, "craft", 0f, 0f, CraftW, CraftH);
                for (int i = 0; i < 3; i++) NativeMethods.wg_update(ctx);

                if (!Box(ctx, "craft", out _, out _, out float bw, out float bh))
                {
                    failures++;
                    Console.WriteLine("  [FAIL] craft 量不到盒子");
                }
                else
                {
                    // 写入 72.07；dpi=2 时：
                    //   dp 空间 → 量得 72.07，玻璃 = 72.07 × 2 = 144（= 按钮物理尺寸）→ 正确。
                    //   物理空间 → 量得 144.14，玻璃 = 144.14 × 2 = 288 → 错误（2× 放大）。
                    bool dpSpace = Math.Abs(bw - CraftW) <= 2.5f;
                    Console.WriteLine($"  [INFO] dpi=2 写入 {CraftW}px -> 盒子量得 {bw}x{bh}"
                        + (dpSpace ? "（dp 空间，玻璃 ×2 正确）" : "（物理像素空间，玻璃再 ×2 会双重放大 → 根因）"));
                }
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

            Console.WriteLine(failures == 0 ? "  BOX-UNIT CHECKS DONE" : $"  {failures} BOX-UNIT CHECK(S) FAILED");
            return failures;
        }

        /// <summary>
        /// 非有限值判定：<c>DocRect</c> 里 <c>worldW > Screen.width</c> 对 NaN 恒为 false
        /// （NaN 与任何数比较都是 false），会漏过；<c>Fmt(NaN)="NaN"</c> 写进 DOM 后，
        /// RmlUi 会把它当多大盒子？这里直接写 NaN / Infinity 宽度，量出 RmlUi 的盒子。
        /// 若 RmlUi 把 NaN 解析成巨盒 → 就是「铺满整屏」的根因（离线可复现）。
        /// </summary>
        public static int RunNonFinite(bool flip, string fontPath, string family)
        {
            int failures = 0;
            Console.WriteLine($"\n=== CraftButtonTest / 非有限值盒子判定 (flip={flip}) ===");

            var comp = new SkiaCompositor(W, H, flipY: flip);
            IntPtr ctx = IntPtr.Zero;
            try
            {
                ctx = PartialUpdateTest.CreateContext(comp, fontPath, family, flip, W, H);

                string rml, css;
                HudDocument.Build(family ?? "", out rml, out css);
                if (NativeMethods.wg_load_document(
                        ctx, Utf8.ToNullTerminated(rml), Utf8.ToNullTerminated(css)) == 0)
                    throw new InvalidOperationException("load_document failed");
                for (int i = 0; i < 3; i++) NativeMethods.wg_update(ctx);

                Create(ctx, null, "button", "craft", "hud glassBtn");
                Create(ctx, "craft", "div", "craftico", "ico");
                SetBox(ctx, "craft", 0f, 0f, CraftW, CraftH);
                for (int i = 0; i < 3; i++) NativeMethods.wg_update(ctx);

                // NaN 宽高
                Set(ctx, "craft", "width", "NaNpx");
                Set(ctx, "craft", "height", "NaNpx");
                for (int i = 0; i < 3; i++) NativeMethods.wg_update(ctx);
                if (Box(ctx, "craft", out _, out _, out float nw, out float nh))
                {
                    bool ok = nw <= W && nh <= H;
                    if (!ok) failures++;
                    Console.WriteLine($"  [{(ok ? "PASS" : "FAIL")}] 写 NaNpx -> 盒子量得 {nw}x{nh}（期望 ≤ {W}x{H}，不铺满）");
                }
                else
                {
                    Console.WriteLine("  [PASS] 写 NaNpx -> 量不到盒子（返回 0）");
                }

                // Infinity 宽高
                Set(ctx, "craft", "width", "Infinitypx");
                Set(ctx, "craft", "height", "Infinitypx");
                for (int i = 0; i < 3; i++) NativeMethods.wg_update(ctx);
                if (Box(ctx, "craft", out _, out _, out float iw, out float ih))
                {
                    bool ok = iw <= W && ih <= H;
                    if (!ok) failures++;
                    Console.WriteLine($"  [{(ok ? "PASS" : "FAIL")}] 写 Infinitypx -> 盒子量得 {iw}x{ih}（期望 ≤ {W}x{H}，不铺满）");
                }
                else
                {
                    Console.WriteLine("  [PASS] 写 Infinitypx -> 量不到盒子（返回 0）");
                }

                // 恢复正常，确认还能回到 72×72
                SetBox(ctx, "craft", 0f, 0f, CraftW, CraftH);
                for (int i = 0; i < 3; i++) NativeMethods.wg_update(ctx);
                CheckBox(ctx, "craft", 0f, 0f, CraftW, CraftH, "craft 恢复", ref failures);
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

            Console.WriteLine(failures == 0 ? "  NON-FINITE CHECKS DONE" : $"  {failures} NON-FINITE CHECK(S) FAILED");
            return failures;
        }

        private static void CheckBox(IntPtr ctx, string id, float l, float t, float w, float h, string label, ref int failures)
        {
            if (!Box(ctx, id, out float x, out float y, out float bw, out float bh))
            {
                failures++;
                Console.WriteLine($"  [FAIL] {label}: {id} 量不到盒子");
                return;
            }
            // 玻璃元素带 1px 边框，盒子比写入值大 2px，允许这个偏差
            bool ok = Math.Abs(x - l) <= 1.5f && Math.Abs(y - t) <= 1.5f
                     && Math.Abs(bw - w) <= 2.5f && Math.Abs(bh - h) <= 2.5f;
            if (!ok) failures++;
            Console.WriteLine($"  [{(ok ? "PASS" : "FAIL")}] {label}: {id} 盒子 ({x:0.##},{y:0.##},{bw:0.##},{bh:0.##}) 期望 ({l},{t},{w},{h})");
        }

        private static bool Create(IntPtr ctx, string parentId, string tag, string id, string cls)
        {
            return NativeMethods.wg_create_element(ctx,
                Utf8.ToNullTerminated(parentId ?? string.Empty), Utf8.ToNullTerminated(tag),
                Utf8.ToNullTerminated(id), Utf8.ToNullTerminated(cls)) != 0;
        }

        private static void Set(IntPtr ctx, string id, string prop, string value)
        {
            NativeMethods.wg_set_element_property(ctx,
                Utf8.ToNullTerminated(id), Utf8.ToNullTerminated(prop), Utf8.ToNullTerminated(value));
        }

        private static void SetBox(IntPtr ctx, string id, float l, float t, float w, float h)
        {
            Set(ctx, id, "left", Px(l));
            Set(ctx, id, "top", Px(t));
            Set(ctx, id, "width", Px(w));
            Set(ctx, id, "height", Px(h));
        }

        private static string Px(float v)
        {
            return ((float)Math.Round(v * 100f) / 100f).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + "px";
        }

        private static bool Box(IntPtr ctx, string id, out float x, out float y, out float w, out float h)
        {
            return NativeMethods.wg_get_element_box(ctx, Utf8.ToNullTerminated(id), out x, out y, out w, out h) != 0;
        }
    }
}
