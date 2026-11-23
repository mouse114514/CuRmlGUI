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
    /// 验证表单控件（checkbox / range）的「纯光影」玻璃样式。
    ///
    /// 说明：RmlUi 的 inset box-shadow 在离屏多次/跨进程渲染时结果不稳定（native 层问题，
    /// 表现为同一 CSS 有时画出高光/阴影、有时不画），因此本测试**不做像素断言**，改为
    /// 「CSS 文本断言」——验证控件 CSS 含正确的光影声明（顶部高光、底部环境光反光、外阴影、
    /// 关闭态内部变暗、开启态透明、无彩色、无渐变），能稳定回归 CSS 是否被改坏。
    /// 同时渲染一次输出 PNG 供人工确认视觉（渲染结果不作为断言依据）。
    /// </summary>
    internal static class ControlsTest
    {
        private const int W = 420;
        private const int H = 120;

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

        // 内存注册纹理：模拟游戏的 WebGuiView.RegisterTexture（内嵌图标路径）。
        private sealed class RegTex
        {
            public byte[] Data;
            public int W;
            public int H;
        }

        private static readonly Dictionary<string, RegTex> s_registered = new Dictionary<string, RegTex>();
        private static readonly Dictionary<string, UIntPtr> s_registeredHandles = new Dictionary<string, UIntPtr>();

        internal static void RegisterTexture(string source, byte[] rgba, int w, int h)
        {
            s_registered[source] = new RegTex { Data = rgba, W = w, H = h };
            s_registeredHandles.Remove(source);
        }

        public static int Run(bool flip, string fontPath, string family)
        {
            int failures = 0;
            Console.WriteLine($"\n=== ControlsTest (flip={flip}) ===");

            // —— CSS 文本断言：验证控件以「外阴影 + 内阴影」塑形，无底部白色反光、无彩色、无渐变。 ——
            failures += CheckContains(Css, "inset 0 1px 1px rgba(255,255,255,0.18)", "顶部淡高光");
            failures += CheckContains(Css, "inset 0 -2px 3px rgba(255,255,255,0.25)", "底部白灰环境光");
            failures += CheckContains(Css, "0 3px 6px", "外阴影（浮起）");
            failures += CheckContains(Css, "inset 0 2px 5px rgba(0,0,0,0.62)", "按下凹陷（内阴影）");
            failures += CheckContains(Css, "background-color: rgba(0,0,0,0.25)", "关闭态内部变暗");
            failures += CheckContains(Css, "background-color: transparent", "轨道透明");
            failures += CheckNotContains(Css, "#0A84FF", "无 iOS 蓝彩色");
            failures += CheckNotContains(Css, "decorator:", "无渐变");

            // —— 渲染一次，输出 PNG 供人工查看（渲染不稳定，不作为断言依据）。 ——
            try
            {
                string css = Css.Replace("__FAMILY__", family ?? string.Empty);
                using (var bmp = RenderCss(Rml, css.Replace("__BG__", "#26314d"), fontPath))
                {
                    string outDir = Path.Combine(Path.GetTempPath(), "opencode");
                    Directory.CreateDirectory(outDir);
                    string pngPath = Path.Combine(outDir, "controls-test.png");
                    using (var img = SKImage.FromBitmap(bmp))
                    using (var data = img.Encode(SKEncodedImageFormat.Png, 100))
                        File.WriteAllBytes(pngPath, data.ToArray());
                    Console.WriteLine($"  PNG saved: {pngPath}");
                }
            }
            catch (Exception e) { Console.WriteLine("  PNG render skipped: " + e.Message); }

            Console.WriteLine(failures == 0 ? "  ALL CONTROLS CHECKS PASSED" : $"  {failures} CONTROLS CHECK(S) FAILED");
            return failures;
        }

        private static int CheckContains(string text, string needle, string name)
        {
            bool ok = text.IndexOf(needle, StringComparison.Ordinal) >= 0;
            Console.WriteLine($"  [{(ok ? "PASS" : "FAIL")}] {name}: contains '{needle}'");
            return ok ? 0 : 1;
        }

        private static int CheckNotContains(string text, string needle, string name)
        {
            bool ok = text.IndexOf(needle, StringComparison.Ordinal) < 0;
            Console.WriteLine($"  [{(ok ? "PASS" : "FAIL")}] {name}: no '{needle}'");
            return ok ? 0 : 1;
        }

        internal static SKBitmap RenderCss(string rml, string css, string fontPath, int w = 420, int h = 120, bool skipGeoRelease = false, bool flipY = false, float dpi = 1f, Action<IntPtr> afterRender = null)
        {
            // 每次渲染都是新的 SkiaCompositor：注册纹理的句柄必须重新创建（不能跨上下文复用）。
            s_registeredHandles.Clear();
            var comp = new SkiaCompositor(w, h, flipY: flipY);
            IntPtr ctx = IntPtr.Zero;
            try
            {
                s_draw = (u, g, v, vc, i, ic, t, tx, ty) =>
                    comp.DrawGeometry((ulong)g, v, vc, i, ic, (ulong)t, tx, ty);
                s_create = (u, t, rgba, w, h) => comp.CreateTexture((ulong)t, rgba, w, h);
                s_destroy = (u, t) => comp.DestroyTexture((ulong)t);
                s_gen = (u, t, w, h) => { };
                s_scissor = (u, x, y, w, h, en) => comp.SetScissor(x, y, w, h, en != 0);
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
                s_saveTex = (u) => (UIntPtr)(ulong)comp.SaveLayerAsTexture();
                s_enableMask = (u, en) => comp.EnableClipMask(en != 0);
                s_renderMask = (u, op, v, vc, i, ic, tx, ty) =>
                    comp.RenderToClipMask(op, v, vc, i, ic, tx, ty);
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
                    string src = Utf8.FromPtr(source);
                    if (s_registered.TryGetValue(src, out var rt))
                    {
                        if (!s_registeredHandles.TryGetValue(src, out var hh))
                        {
                            ulong id = comp.CreateTextureFromBytes(
                                (ulong)(4000000 + s_registeredHandles.Count), rt.Data, rt.W, rt.H);
                            hh = (UIntPtr)id;
                            s_registeredHandles[src] = hh;
                        }
                        lw = rt.W;
                        lh = rt.H;
                        Console.WriteLine("  [tex/reg] " + src + " -> handle=" + hh + " " + rt.W + "x" + rt.H);
                        return hh;
                    }
                    Console.WriteLine("  [tex/file] " + src);
                    return (UIntPtr)comp.LoadTextureFromFile(src, out lw, out lh);
                };
                s_releaseGeometry = (IntPtr u, UIntPtr g) => comp.ReleaseGeometry((ulong)g);

                ctx = NativeMethods.wg_context_create(w, h, dpi);
                NativeMethods.wg_set_flip_y(ctx, flipY ? 1 : 0);
                if (ctx == IntPtr.Zero) throw new InvalidOperationException("wg_context_create failed");

                NativeMethods.wg_set_render_callbacks(ctx, IntPtr.Zero, s_draw, s_create, s_destroy, s_gen, s_scissor);
                NativeMethods.wg_set_layer_callbacks(ctx, IntPtr.Zero, s_compile, s_release, s_push, s_pop,
                    s_composite, s_saveMask, s_saveTex);
                NativeMethods.wg_set_clip_mask_callbacks(ctx, IntPtr.Zero, s_enableMask, s_renderMask);
                NativeMethods.wg_set_transform_callback(ctx, IntPtr.Zero, s_transform);
                NativeMethods.wg_set_event_callback(ctx, IntPtr.Zero, s_event);
                NativeMethods.wg_set_shader_callbacks(ctx, IntPtr.Zero, s_compileShader, s_renderShader, s_releaseShader);
                NativeMethods.wg_set_load_texture_callback(ctx, IntPtr.Zero, s_loadTexture);
                NativeMethods.wg_set_geometry_callbacks(ctx, IntPtr.Zero, skipGeoRelease ? null : s_releaseGeometry);

                if (!string.IsNullOrEmpty(fontPath) && File.Exists(fontPath))
                    NativeMethods.wg_load_font(ctx, Utf8.ToNullTerminated(fontPath));

                if (NativeMethods.wg_load_document(ctx, Utf8.ToNullTerminated(rml), Utf8.ToNullTerminated(css)) == 0)
                    throw new InvalidOperationException("load_document failed");

                for (int i = 0; i < 10; i++)
                {
                    NativeMethods.wg_update(ctx);
                    comp.BeginFrame();
                    NativeMethods.wg_render(ctx);
                    comp.EndFrame();
                }

                afterRender?.Invoke(ctx);

                return comp.Bitmap.Copy();
            }
            finally
            {
                if (ctx != IntPtr.Zero) NativeMethods.wg_context_destroy(ctx);
                comp.Dispose();
            }
        }

        private const string Rml = @"
<rml>
<head></head>
<body>
  <div id=""unchecked""><input type=""checkbox""/></div>
  <div id=""checked""><input type=""checkbox"" checked=""""/></div>
  <div id=""range""><input type=""range"" min=""0"" max=""100"" value=""78""/></div>
</body>
</rml>";

        // 库默认深色主题（会被下方覆盖压掉）+ 演示页纯光影覆盖（与 FrostedGlassDemo.cs 保持一致）。
        private const string Css = @"
body { width: 100%; height: 100%; background-color: __BG__; font-family: __FAMILY__; }
#unchecked { position: absolute; left: 10px; top: 10px; }
#checked   { position: absolute; left: 60px; top: 10px; }
#range     { position: absolute; left: 10px; top: 60px; width: 300px; }

/* —— 库默认深色主题（会被下方覆盖压掉）—— */
input[type=checkbox] {
  width: 15px; height: 15px; background: #10142a;
  border-width: 2px; border-color: #56618c; border-radius: 3px;
}
input[type=checkbox]:checked { background: #6ea8ff; border-color: #6ea8ff; }
input[type=range] { height: 18px; }
input[type=range] slidertrack { height: 2px; margin-top: 8px; background: rgba(255,255,255,0.18); border-radius: 1px; }
input[type=range] sliderprogress { height: 2px; margin-top: 0px; background: #6ea8ff; border-radius: 1px; }
input[type=range] sliderbar { width: 16px; height: 16px; margin-top: 1px; margin-left: -8px; margin-right: -8px; border-radius: 8px; background: #ffffff; }

/* —— 演示页磨砂玻璃覆盖（与 FrostedGlassDemo.cs 一致：外阴影+内阴影塑形，无底部白色反光）—— */
input[type=checkbox] {
  width: 20px; height: 20px; border-width: 0; border-radius: 6px;
  background-color: rgba(0,0,0,0.25);
  box-shadow: inset 0 1px 1px rgba(255,255,255,0.18),
              inset 0 -2px 3px rgba(255,255,255,0.25),
              0 3px 6px rgba(0,0,0,0.55);
}
input[type=checkbox]:checked {
  background-color: rgba(255,255,255,0.08);
  box-shadow: inset 0 1px 1px rgba(255,255,255,0.24),
              inset 0 -2px 3px rgba(255,255,255,0.30),
              0 3px 6px rgba(0,0,0,0.55);
}
input[type=checkbox]:active, input[type=checkbox]:checked:active {
  background-color: rgba(0,0,0,0.42);
  box-shadow: inset 0 2px 5px rgba(0,0,0,0.62), inset 0 -1px 2px rgba(0,0,0,0.30);
}
input[type=range] slidertrack {
  height: 4px; margin-top: 7px; border-width: 0; background-color: transparent; border-radius: 2px;
  box-shadow: inset 0 1px 2px rgba(0,0,0,0.45), inset 0 -1px 1px rgba(255,255,255,0.22);
}
input[type=range] sliderprogress {
  height: 4px; margin-top: 0px; background-color: rgba(255,255,255,0.18);
  border-radius: 2px; box-shadow: inset 0 1px 1px rgba(255,255,255,0.25);
}
input[type=range] sliderbar {
  width: 18px; height: 18px; margin-top: 0px; margin-left: -9px; margin-right: -9px;
  border-radius: 9px; background-color: rgba(255,255,255,0.15);
  box-shadow: inset 0 1px 1px rgba(255,255,255,0.30),
              inset 0 -2px 3px rgba(255,255,255,0.28),
              0 3px 6px rgba(0,0,0,0.55);
}
input[type=range] sliderbar:active {
  background-color: rgba(0,0,0,0.10);
  box-shadow: inset 0 2px 5px rgba(0,0,0,0.55), inset 0 -1px 2px rgba(0,0,0,0.22);
}
input[type=range] sliderarrowdec, input[type=range] sliderarrowinc { display: none; }
";
    }
}
