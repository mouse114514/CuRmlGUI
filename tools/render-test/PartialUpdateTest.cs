using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using CuRmlGUI.Native;
using CuRmlGUI.Render;
using SkiaSharp;

namespace CuRmlGUI.RenderTest
{
    /// <summary>
    /// 库级回归：**局部更新**（记录遍 → 脏区域 → 只重画脏区域）必须和整帧重绘逐像素一致。
    /// <para>
    /// 用例：文档里有若干静态方块 + 一个会移动的方块。先跑若干帧让它稳定，
    /// 然后移动那个方块，走「记录遍 → 局部渲染」，把结果和紧接着的**整帧渲染**比较：
    /// 任何差异（漏擦旧位置、漏画新位置、裁剪错位）都会红。
    /// 同时断言「脏区域明显小于整屏」以及「没有变化时记录遍报告 unchanged」。
    /// </para>
    /// <para>
    /// <see cref="RunPauseDoc"/> 把同一套流程跑在**真实的暂停菜单文档**上（渐变 decorator、
    /// 圆角裁剪遮罩、box-shadow 纹理、图标），用来确认这些特性不会让「无变化」被误判成脏。
    /// </para>
    /// </summary>
    internal static class PartialUpdateTest
    {
        private const int W = 480;
        private const int H = 360;

        private static NativeMethods.DrawGeometryFn s_draw;
        private static NativeMethods.CreateTextureFn s_create;
        private static NativeMethods.DestroyTextureFn s_destroy;
        private static NativeMethods.GenerateTextureFn s_gen;
        private static NativeMethods.SetScissorFn s_scissor;
        private static NativeMethods.CompileFilterFn s_compile;
        private static NativeMethods.ReleaseFilterFn s_release;
        private static NativeMethods.PushLayerFn s_push;
        private static NativeMethods.PopLayerFn s_pop;
        private static NativeMethods.CompositeLayersFn s_composite;
        private static NativeMethods.SaveLayerAsMaskImageFn s_saveMask;
        private static NativeMethods.SaveLayerAsTextureFn s_saveTex;
        private static NativeMethods.EnableClipMaskFn s_enableMask;
        private static NativeMethods.RenderToClipMaskFn s_renderMask;
        private static NativeMethods.SetTransformFn s_transform;
        private static NativeMethods.EventFn s_event;
        private static NativeMethods.CompileShaderFn s_compileShader;
        private static NativeMethods.RenderShaderFn s_renderShader;
        private static NativeMethods.ReleaseShaderFn s_releaseShader;
        private static NativeMethods.LoadTextureFn s_loadTexture;
        private static NativeMethods.ReleaseGeometryFn s_releaseGeometry;

        // 内嵌图标目录（存在则按 icon:xxx 懒加载，和插件里的 RegisterTexture 等价）。
        private static string s_iconDir;
        private static readonly Dictionary<string, UIntPtr> s_iconHandles = new Dictionary<string, UIntPtr>();
        private static readonly Dictionary<string, int> s_iconSizes = new Dictionary<string, int>();

        public static int Run(bool flip, string fontPath, string family)
        {
            Console.WriteLine($"\n=== PartialUpdateTest (flip={flip}) ===");
            return RunDoc(flip, fontPath, family, W, H, Rml, Css, null,
                "移动方块",
                (ctx) => NativeMethods.wg_set_element_property(ctx, Utf8.ToNullTerminated("mover"),
                    Utf8.ToNullTerminated("left"), Utf8.ToNullTerminated("260px")),
                maxDirtyW: 280, maxDirtyH: 220, pngName: flip ? "partial-flip.png" : "partial-noflip.png");
        }

        /// <summary>在真实暂停菜单文档上再跑一遍（渐变/圆角遮罩/阴影纹理/图标全都参与）。</summary>
        public static int RunPauseDoc(bool flip, string fontPath, string family, string rml, string css,
            string iconDir, int width, int height)
        {
            Console.WriteLine($"\n=== PartialUpdateTest / 暂停菜单文档 (flip={flip}) ===");
            int failures = 0;

            // 最常见的交互：tooltip 跟随鼠标（只挪位置 + 淡入）
            failures += RunDoc(flip, fontPath, family, width, height, rml, css, iconDir,
                "tooltip 跟随鼠标",
                (ctx) =>
                {
                    NativeMethods.wg_set_element_property(ctx, Utf8.ToNullTerminated("tip"),
                        Utf8.ToNullTerminated("left"), Utf8.ToNullTerminated("700px"));
                    NativeMethods.wg_set_element_property(ctx, Utf8.ToNullTerminated("tip"),
                        Utf8.ToNullTerminated("top"), Utf8.ToNullTerminated("300px"));
                    NativeMethods.wg_set_element_property(ctx, Utf8.ToNullTerminated("tip"),
                        Utf8.ToNullTerminated("opacity"), Utf8.ToNullTerminated("1"));
                },
                maxDirtyW: 400, maxDirtyH: 200, pngName: flip ? "partial-pause-tip-flip.png" : "partial-pause-tip.png");

            // 自爆按钮变色（点击「自爆」时逐级变红）
            failures += RunDoc(flip, fontPath, family, width, height, rml, css, iconDir,
                "自爆图标变色",
                (ctx) => NativeMethods.wg_set_element_property(ctx, Utf8.ToNullTerminated("middle"),
                    Utf8.ToNullTerminated("decorator"), Utf8.ToNullTerminated("image(icon:suicide1 contain)")),
                maxDirtyW: 200, maxDirtyH: 200, pngName: flip ? "partial-pause-icon-flip.png" : "partial-pause-icon.png");

            // 暂停文案变化（换一条 quote）
            failures += RunDoc(flip, fontPath, family, width, height, rml, css, iconDir,
                "暂停文案变化",
                (ctx) => NativeMethods.wg_set_element_text(ctx, Utf8.ToNullTerminated("ptext"),
                    Utf8.ToNullTerminated("PAUSED (changed)")),
                maxDirtyW: 700, maxDirtyH: 300, pngName: flip ? "partial-pause-text-flip.png" : "partial-pause-text.png");

            return failures;
        }

        private static int RunDoc(bool flip, string fontPath, string family, int w, int h,
            string rml, string css, string iconDir, string label, Action<IntPtr> mutate,
            int maxDirtyW, int maxDirtyH, string pngName)
        {
            int failures = 0;
            Console.WriteLine("  -- " + label + " --");
            s_iconDir = iconDir;
            s_iconHandles.Clear();

            var comp = new SkiaCompositor(w, h, flipY: flip);
            IntPtr ctx = IntPtr.Zero;
            try
            {
                ctx = CreateContext(comp, fontPath, family, flip, w, h);
                css = css.Replace("__FAMILY__", family ?? "");
                if (NativeMethods.wg_load_document(ctx, Utf8.ToNullTerminated(rml), Utf8.ToNullTerminated(css)) == 0)
                    throw new InvalidOperationException("load_document failed");

                // 稳定下来（前几帧会有字体图集/阴影纹理生成，必然整帧）。
                for (int i = 0; i < 8; i++) Step(comp, ctx, out _);

                // 再走一帧：没有任何变化 → 记录遍应报告 unchanged（零光栅、零上传）。
                comp.BeginRecordPass();
                NativeMethods.wg_render(ctx);
                bool unchanged = comp.EndRecordPass(out _);
                Console.WriteLine($"  [{(unchanged ? "PASS" : "FAIL")}] 无变化时跳过渲染");
                if (!unchanged) failures++;

                mutate(ctx);
                for (int i = 0; i < 3; i++) NativeMethods.wg_update(ctx);

                Step(comp, ctx, out SKRect dirty);
                Console.WriteLine($"  dirty = ({dirty.Left:0},{dirty.Top:0}) {dirty.Width:0}x{dirty.Height:0}");

                bool partial = dirty.Width < w || dirty.Height < h;
                Console.WriteLine($"  [{(partial ? "PASS" : "FAIL")}] 走的是局部路径（脏区域小于整屏）");
                if (!partial) failures++;

                bool tight = dirty.Width <= maxDirtyW && dirty.Height <= maxDirtyH;
                Console.WriteLine($"  [{(tight ? "PASS" : "FAIL")}] 脏区域收缩到变化元素附近 ({dirty.Width:0}x{dirty.Height:0} <= {maxDirtyW}x{maxDirtyH})");
                if (!tight) failures++;

                using (var partialBmp = comp.Bitmap.Copy())
                {
                    // 同一上下文里再做一次整帧渲染，作为黄金参照。
                    comp.BeginFrame(false, default);
                    NativeMethods.wg_render(ctx);
                    comp.EndFrame();

                    int diff = CountDiff(partialBmp, comp.Bitmap, out int maxDelta);
                    bool ok = maxDelta <= 2;
                    Console.WriteLine($"  [{(ok ? "PASS" : "FAIL")}] 局部结果 == 整帧结果（不同像素 {diff}，最大通道差 {maxDelta}）");
                    if (!ok) failures++;

                    SavePng(partialBmp, pngName);
                }
            }
            catch (Exception e)
            {
                Console.WriteLine("  EXCEPTION: " + e);
                failures++;
            }
            finally
            {
                if (ctx != IntPtr.Zero) NativeMethods.wg_context_destroy(ctx);
                comp.Dispose();
            }

            Console.WriteLine(failures == 0 ? "  ALL PARTIAL-UPDATE CHECKS PASSED" : $"  {failures} PARTIAL-UPDATE CHECK(S) FAILED");
            return failures;
        }

        /// <summary>与 WebGuiView.Update 完全相同的两遍流程。</summary>
        internal static bool Step(SkiaCompositor comp, IntPtr ctx, out SKRect dirty)
        {
            NativeMethods.wg_update(ctx);
            comp.BeginRecordPass();
            NativeMethods.wg_render(ctx);
            if (comp.EndRecordPass(out dirty)) return false;   // 画面没变
            bool partial = dirty.Width < comp.Width || dirty.Height < comp.Height;
            comp.BeginFrame(partial, dirty);
            NativeMethods.wg_render(ctx);
            comp.EndFrame();
            return true;
        }

        private static int CountDiff(SKBitmap a, SKBitmap b, out int maxDelta)
        {
            maxDelta = 0;
            int diff = 0;
            for (int y = 0; y < a.Height; y++)
            {
                for (int x = 0; x < a.Width; x++)
                {
                    var ca = a.GetPixel(x, y);
                    var cb = b.GetPixel(x, y);
                    int d = Math.Max(Math.Abs(ca.Red - cb.Red),
                            Math.Max(Math.Abs(ca.Green - cb.Green), Math.Abs(ca.Blue - cb.Blue)));
                    d = Math.Max(d, Math.Abs(ca.Alpha - cb.Alpha));
                    if (d > 0) diff++;
                    if (d > maxDelta) maxDelta = d;
                }
            }
            return diff;
        }

        internal static void SavePng(SKBitmap bmp, string name)
        {
            try
            {
                string dir = Path.Combine(Path.GetTempPath(), "opencode");
                Directory.CreateDirectory(dir);
                string p = Path.Combine(dir, name);
                using (var img = SKImage.FromBitmap(bmp))
                using (var data = img.Encode(SKEncodedImageFormat.Png, 100))
                    File.WriteAllBytes(p, data.ToArray());
                Console.WriteLine("  PNG saved: " + p);
            }
            catch (Exception e) { Console.WriteLine("  PNG save failed: " + e.Message); }
        }

        internal static IntPtr CreateContext(SkiaCompositor comp, string fontPath, string family, bool flip, int w, int h, float dpi = 1f)
        {
            s_draw = (u, g, v, vc, i, ic, t, tx, ty) => comp.DrawGeometry((ulong)g, v, vc, i, ic, (ulong)t, tx, ty);
            s_create = (u, t, rgba, cw, ch) => comp.CreateTexture((ulong)t, rgba, cw, ch);
            s_destroy = (u, t) => comp.DestroyTexture((ulong)t);
            s_gen = (u, t, cw, ch) => { };
            s_scissor = (u, x, y, cw, ch, en) => comp.SetScissor(x, y, cw, ch, en != 0);
            s_compile = (IntPtr u, IntPtr name, IntPtr fp) =>
            {
                WgFilterParams p = Marshal.PtrToStructure<WgFilterParams>(fp);
                return (UIntPtr)(ulong)comp.CompileFilter(Utf8.FromPtr(name), ref p);
            };
            s_release = (u, f) => comp.ReleaseFilter((int)f);
            s_push = (u) => (UIntPtr)(ulong)comp.PushLayer();
            s_pop = (u) => comp.PopLayer();
            s_composite = (u, s, d, bm, f, fc) => comp.CompositeLayers((int)s, (int)d, bm, f, fc);
            s_saveMask = (u) => (UIntPtr)(ulong)comp.SaveLayerAsMaskImage();
            s_saveTex = (u) => (UIntPtr)comp.SaveLayerAsTexture();
            s_enableMask = (u, en) => comp.EnableClipMask(en != 0);
            s_renderMask = (u, op, v, vc, i, ic, tx, ty) => comp.RenderToClipMask(op, v, vc, i, ic, tx, ty);
            s_transform = (u, m, identity) =>
            {
                if (identity != 0 || m == IntPtr.Zero) { comp.SetTransform(null); return; }
                var arr = new float[16];
                Marshal.Copy(m, arr, 0, 16);
                comp.SetTransform(arr);
            };
            s_event = (u, t, id) => { };
            s_compileShader = (u, name, fn, px, py, vx, vy, stopPtr, stopCount) =>
            {
                var stops = new WgColorStop[Math.Max(0, stopCount)];
                int size = Marshal.SizeOf(typeof(WgColorStop));
                for (int i = 0; i < stops.Length; i++)
                    stops[i] = Marshal.PtrToStructure<WgColorStop>(stopPtr + i * size);
                return (UIntPtr)(ulong)comp.CompileShader(fn, px, py, vx, vy, stops);
            };
            s_renderShader = (u, sh, v, vc, idx, ic, tex, tx, ty) =>
                comp.RenderShader((int)sh, v, vc, idx, ic, (ulong)tex, tx, ty);
            s_releaseShader = (u, sh) => comp.ReleaseShader((int)sh);

            s_loadTexture = (IntPtr u, IntPtr source, out int lw, out int lh) =>
            {
                lw = lh = 0;
                string src = Utf8.FromPtr(source);
                if (string.IsNullOrEmpty(src) || s_iconDir == null) return UIntPtr.Zero;

                if (s_iconHandles.TryGetValue(src, out var handle))
                {
                    lw = lh = s_iconSizes[src];
                    return handle;
                }
                return UIntPtr.Zero;
            };
            s_releaseGeometry = (IntPtr u, UIntPtr g) => comp.ReleaseGeometry((ulong)g);

            // 和游戏一样：图标在 Init 阶段一次性注册（不依赖运行时懒加载）。
            if (!string.IsNullOrEmpty(s_iconDir) && Directory.Exists(s_iconDir))
            {
                foreach (string path in Directory.GetFiles(s_iconDir, "*.rgba"))
                {
                    byte[] rgba = File.ReadAllBytes(path);
                    int n = (int)Math.Sqrt(rgba.Length / 4);
                    if (n <= 0) continue;
                    string name = Path.GetFileNameWithoutExtension(path);
                    ulong id = comp.CreateTextureFromBytes((ulong)(5000000 + s_iconHandles.Count), rgba, n, n);
                    s_iconHandles["icon:" + name] = (UIntPtr)id;
                    s_iconSizes["icon:" + name] = n;
                }
            }

            IntPtr ctx = NativeMethods.wg_context_create(w, h, dpi);
            NativeMethods.wg_set_flip_y(ctx, flip ? 1 : 0);
            if (ctx == IntPtr.Zero) throw new InvalidOperationException("wg_context_create failed");

            NativeMethods.wg_set_render_callbacks(ctx, IntPtr.Zero, s_draw, s_create, s_destroy, s_gen, s_scissor);
            NativeMethods.wg_set_layer_callbacks(ctx, IntPtr.Zero, s_compile, s_release, s_push, s_pop,
                s_composite, s_saveMask, s_saveTex);
            NativeMethods.wg_set_clip_mask_callbacks(ctx, IntPtr.Zero, s_enableMask, s_renderMask);
            NativeMethods.wg_set_transform_callback(ctx, IntPtr.Zero, s_transform);
            NativeMethods.wg_set_event_callback(ctx, IntPtr.Zero, s_event);
            NativeMethods.wg_set_shader_callbacks(ctx, IntPtr.Zero, s_compileShader, s_renderShader, s_releaseShader);
            NativeMethods.wg_set_load_texture_callback(ctx, IntPtr.Zero, s_loadTexture);
            NativeMethods.wg_set_geometry_callbacks(ctx, IntPtr.Zero, s_releaseGeometry);

            if (!string.IsNullOrEmpty(fontPath) && File.Exists(fontPath))
                NativeMethods.wg_load_font(ctx, Utf8.ToNullTerminated(fontPath));

            return ctx;
        }

        private const string Rml = @"
<rml>
<head></head>
<body>
  <div id=""a""></div>
  <div id=""b""></div>
  <div id=""mover""></div>
</body></rml>";

        private const string Css = @"
body { width: 100%; height: 100%; background-color: #101018; font-family: __FAMILY__; }
#a { position: absolute; left: 20px; top: 20px; width: 120px; height: 120px;
     border-radius: 60px; background-color: #3a4a6a;
     box-shadow: inset 0 1px 2px rgba(255,255,255,0.5), 0 12px 24px 4px rgba(0,0,0,0.5); }
#b { position: absolute; left: 330px; top: 210px; width: 110px; height: 110px;
     border-radius: 18px; background-color: #6a3a4a;
     box-shadow: inset 0 1px 2px rgba(255,255,255,0.5), 0 10px 20px 3px rgba(0,0,0,0.5); }
#mover { position: absolute; left: 180px; top: 90px; width: 90px; height: 90px;
     border-radius: 14px; background-color: #4a6a3a;
     box-shadow: inset 0 1px 2px rgba(255,255,255,0.5), 0 8px 16px 3px rgba(0,0,0,0.5); }
";
    }
}
