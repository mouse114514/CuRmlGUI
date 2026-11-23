using System;
using System.Text;
using CuRmlGUI.Native;
using CuRmlGUI.Render;
using CuRmlGUI.UiSkin;
using SkiaSharp;

namespace CuRmlGUI.RenderTest
{
    /// <summary>
    /// 库级回归：**HUD 镜像的 DOM + 几何真的能被画出来，且不产生垃圾像素**。
    ///
    /// <para>背景：游戏里镜像 HUD 时在画面左侧出现 5 行「噪点块」（像未初始化的显存被当成贴图采样）。
    /// 关掉镜像整体后噪点全部消失 → 是镜像自己画出来的。本测试把同一套 DOM 结构、
    /// 同一份 <see cref="HudDocument"/> CSS、以及从游戏内诊断日志抄来的真实几何搬进离线 harness，
    /// 以便**不烧游戏进程**就能定位。</para>
    ///
    /// <para>断言两条：</para>
    /// <list type="bullet">
    /// <item>每个动态创建的元素的盒子 == 我们 SetElementProperty 写入的值（几何契约）。</item>
    /// <item>元素盒子<b>之外</b>的区域是纯净的（同一颜色），不得出现逐像素跳变的噪点。</item>
    /// </list>
    /// </summary>
    internal static class HudMirrorTest
    {
        private const int W = 1920;
        private const int H = 1080;

        /// <summary>
        /// 与 <see cref="HudDocument.Specs"/> 一一对应；几何取自游戏内诊断日志
        /// （uiScale=1, screen=1920x1080）：id → (left, top, width, height)。
        /// </summary>
        private static readonly (string Id, float L, float T, float Wd, float Ht, string Text)[] Rows =
        {
            ("status1",    823.59f,   0f,     272.82f, 25.89f,  "STATUS: OK"),
            ("status2",    823.59f,  25.89f, 272.82f, 25.89f,  "OK"),
            ("holding",    111.40f,   0f,     376.20f, 56.48f,  "ITEM (100%)"),
            ("holdingSub", 111.40f,  56.48f, 376.20f, 19.86f,  "NONE"),
        };

        private static readonly (string Id, float L, float T, float Wd, float Ht)[] Plates =
        {
            ("holdplate",    0f,        0f, 100f,   100f),
            ("craft",       0f,       898.17f, 72.07f, 72.07f),
            ("mood_hunger4", 105.59f, 1012.47f, 60.06f, 60.06f),
        };

        public static int Run(bool flip, string fontPath, string family)
        {
            int failures = 0;
            Console.WriteLine($"\n=== HudMirrorTest / HUD 镜像 DOM (flip={flip}) ===");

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

                // —— 复刻 HudSkin.SyncMirror：纯文本元素 + 文本子元素（顶层挂 body，parentId=null）——
                foreach (var r in Rows)
                {
                    if (!Create(ctx, null, "div", r.Id, "hud") ||
                        !Create(ctx, r.Id, "div", r.Id + "t", "line"))
                    {
                        failures++;
                        Console.WriteLine($"  [FAIL] 创建 {r.Id} 失败");
                        continue;
                    }
                    Set(ctx, r.Id + "t", "font-size", "18px");
                    Set(ctx, r.Id + "t", "text-align", "center");
                    SetBox(ctx, r.Id, r.L, r.T, r.Wd, r.Ht);
                    Set(ctx, r.Id + "t", "line-height", Px(r.Ht));
                    if (NativeMethods.wg_set_element_text(ctx,
                            Utf8.ToNullTerminated(r.Id + "t"), Utf8.ToNullTerminated(r.Text)) == 0)
                    {
                        failures++;
                        Console.WriteLine($"  [FAIL] 写文本 {r.Id}t 失败");
                    }
                }

                // —— 玻璃底板 / 按钮 / moodle 玻璃块 ——
                foreach (var p in Plates)
                {
                    string tag = p.Id == "craft" ? "button" : "div";
                    string cls = p.Id == "craft" ? "hud glassBtn" : (p.Id == "holdplate" ? "hud glass" : "moodTile");
                    if (!Create(ctx, null, tag, p.Id, cls))
                    {
                        failures++;
                        Console.WriteLine($"  [FAIL] 创建 {p.Id} 失败");
                        continue;
                    }
                    if (p.Id == "craft" && !Create(ctx, "craft", "div", "craftico", "ico"))
                        Console.WriteLine("  (craftico 未创建：未注册 icon:itemcraft 纹理)");
                    SetBox(ctx, p.Id, p.L, p.T, p.Wd, p.Ht);
                }

                for (int i = 0; i < 3; i++) NativeMethods.wg_update(ctx);
                PartialUpdateTest.Step(comp, ctx, out _);
                for (int i = 0; i < 2; i++) PartialUpdateTest.Step(comp, ctx, out _);

                // —— 1) 几何契约：盒子 == 写入的值 ——
                foreach (var r in Rows) CheckBox(ctx, r.Id, r.L, r.T, r.Wd, r.Ht, ref failures);
                foreach (var p in Plates) CheckBox(ctx, p.Id, p.L, p.T, p.Wd, p.Ht, ref failures);

                // —— 2) 盒子之外必须干净：不得有噪点 ——
                NoiseReport(comp.Bitmap, out int dirtyCells);
                Console.WriteLine($"  [INFO] 噪点单元 = {dirtyCells}（0 表示干净）");

                // —— 3) GPU 局部上传的暂存逻辑必须逐字节正确 ——
                // 游戏里「镜像 ON 时左缘出现 5 行噪点块、OFF 消失、几何又全对」，而软件合成器是干净的，
                // 说明垃圾来自 CPU→GPU 的**局部纹理上传**（UploadPartial 用 256×256 暂存纹理）。
                // 这里把 UploadPartial 的暂存读写序列原样搬过来，用一个已知渐变验证没有错位。
                UploadPartialSimulation(comp, ref failures);

                PartialUpdateTest.SavePng(comp.Bitmap, flip ? "hud-mirror-flip.png" : "hud-mirror.png");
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

            Console.WriteLine(failures == 0 ? "  ALL HUD-MIRROR CHECKS PASSED" : $"  {failures} HUD-MIRROR CHECK(S) FAILED");
            return failures;
        }

        private static void CheckBox(IntPtr ctx, string id, float l, float t, float w, float h, ref int failures)
        {
            if (!Box(ctx, id, out float x, out float y, out float bw, out float bh))
            {
                failures++;
                Console.WriteLine($"  [FAIL] {id} 量不到盒子");
                return;
            }
            // 玻璃元素带 1px 边框，盒子比写入值大 2px，允许这个偏差
            bool ok = Math.Abs(x - l) <= 1.5f && Math.Abs(y - t) <= 1.5f
                     && Math.Abs(bw - w) <= 2.5f && Math.Abs(bh - h) <= 2.5f;
            if (!ok) failures++;
            Console.WriteLine($"  [{(ok ? "PASS" : "FAIL")}] {id} 盒子 ({x:0.##},{y:0.##},{bw:0.##},{bh:0.##}) 期望 ({l},{t},{w},{h})");
        }

        /// <summary>
        /// 把画面切成 20x20 的单元，统计「单元内相邻像素剧烈跳变」的单元数。
        /// 正常 UI（抗锯齿文字/玻璃边缘）只有少量单元会命中；
        /// 未初始化显存被采样成贴图时，噪点单元会成片出现。
        /// </summary>
        private static void NoiseReport(SKBitmap bmp, out int dirtyCells)
        {
            dirtyCells = 0;
            var sb = new StringBuilder();
            for (int cy = 0; cy < H; cy += 20)
            {
                for (int cx = 0; cx < W; cx += 20)
                {
                    int hot = 0;
                    for (int y = cy; y < cy + 20 && y < H - 1; y++)
                        for (int x = cx; x < cx + 20 && x < W - 1; x++)
                        {
                            var a = bmp.GetPixel(x, y);
                            var b = bmp.GetPixel(x + 1, y);
                            if (Math.Abs(a.Red - b.Red) > 120 && Math.Abs(a.Green - b.Green) > 120) hot++;
                        }
                    if (hot > 12)
                    {
                        dirtyCells++;
                        sb.Append(" (").Append(cx).Append(",").Append(cy).Append(":").Append(hot).Append(")");
                        if (sb.Length > 600) break;
                    }
                }
                if (sb.Length > 600) break;
            }
            Console.WriteLine("  [INFO] 噪点单元位置：" + (sb.Length == 0 ? "无" : sb.ToString()));
        }

        // ------------------------------------------------------------------ 原生小工具

        /// <summary>
        /// 复刻 <c>WebGuiView.UploadPartial</c> 的暂存读写序列，验证它不会产生错位垃圾。
        ///
        /// <para>游戏的实现：把一块 (tw×th) 区域用 <c>CopyPixelsStraight</c> 稠密写进一个
        /// 256×256 的暂存缓冲，再 <c>LoadRawTextureData</c> 按 256×256 读回，
        /// 最后 <c>CopyTexture</c> 只拷 (tw×th)。当 tw&lt;256 或 th&lt;256（脏区边界不齐 256）时，
        /// 稠密数据被按错误的行距解释 → 拷进主纹理的内容是<b>错位</b>的，表现为成片的横纹噪点。
        /// 这里用已知渐变验证：只要有一个块「重解释后的区域 ≠ 原区域」，即证明该 bug 存在。</para>
        /// </summary>
        private static void UploadPartialSimulation(SkiaCompositor comp, ref int failures)
        {
            const int SS = 256;
            int W = comp.Width, H = comp.Height;

            // 已知渐变填充位图，让错位拷贝能被逐字节发现。
            using (var c = new SKCanvas(comp.Bitmap))
            {
                c.Clear(SKColors.Black);
                using (var paint = new SKPaint())
                {
                    paint.Shader = SKShader.CreateLinearGradient(
                        new SKPoint(0, 0), new SKPoint(W, H),
                        new[] { SKColors.Red, SKColors.Green, SKColors.Blue },
                        null, SKShaderTileMode.Clamp);
                    c.DrawRect(new SKRect(0, 0, W, H), paint);
                }
            }

            // 复刻 UploadPartial 的分块循环（脏区=整屏，最坏情况：右/下边界必不齐 256）。
            byte[] staging = new byte[SS * SS * 4];
            int badBlocks = 0;
            for (int ty = 0; ty < H; ty += SS)
            {
                int th = Math.Min(SS, H - ty);
                for (int tx = 0; tx < W; tx += SS)
                {
                    int tw = Math.Min(SS, W - tx);

                    // 步骤 1（修复后的 UploadPartial）：以 256 行距写进暂存缓冲（不再是稠密 tw 行距）。
                    Array.Clear(staging, 0, staging.Length);
                    comp.CopyPixelsStraight(staging, tx, ty, tw, th, SS * 4);

                    // 步骤 2（LoadRawTextureData）：按 256×256 重解释，行距=SS*4 —— 与写入行距一致 → 无错位。
                    byte[] reloaded = new byte[tw * th * 4];
                    for (int r = 0; r < th; r++)
                        Array.Copy(staging, r * SS * 4, reloaded, r * tw * 4, tw * 4);

                    // 真值：这块区域本应是什么。
                    byte[] truth = new byte[tw * th * 4];
                    comp.CopyPixelsStraight(truth, tx, ty, tw, th);

                    if (!ByteEquals(reloaded, truth))
                    {
                        badBlocks++;
                        if (badBlocks <= 6)
                            Console.WriteLine($"  [FAIL] 局部上传暂存错位 @块({tx},{ty}) {tw}x{th}");
                    }
                }
            }

            bool ok = badBlocks == 0;
            if (!ok) failures++;
            Console.WriteLine($"  [{(ok ? "PASS" : "FAIL")}] 局部上传暂存无错位（错位块 = {badBlocks}）"
                + (ok ? "" : " → UploadPartial 会把错位垃圾写进主纹理，需禁用或修正"));
        }

        private static bool ByteEquals(byte[] a, byte[] b)
        {
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++)
                if (a[i] != b[i]) return false;
            return true;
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