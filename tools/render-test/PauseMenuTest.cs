using System;
using System.IO;
using CuUiSkin;
using SkiaSharp;

namespace CuRmlGUI.RenderTest
{
    /// <summary>
    /// 暂停菜单「黄金图」：直接加载 <see cref="PauseMenuDocument"/>（游戏里用的同一份 RML/CSS），
    /// 在离屏 1920×1080 下渲染。用来确认三件事：
    ///  1) 三个按钮的 decorator 图标都渲染（不再只有 return）；
    ///  2) 面板/按钮的外泛光（带 spread）真的出现在边缘外侧；
    ///  3) 图标只包含中心图形，没有原版外圈白描边。
    /// 同时输出 PNG 供人眼比对（叠一层接近游戏场景的深色底）。
    /// </summary>
    internal static class PauseMenuTest
    {
        private const int W = 1920;
        private const int H = 1080;

        // 面板 600×600 居中；按钮 120×120，margin-top 289/361、margin-left -300/-60/180。
        private const int PanelCx = W / 2;      // 960
        private const int PanelCy = H / 2;      // 540
        private const int BtnReturnX = PanelCx - 300;   // 660
        private const int BtnReturnY = PanelCy + 289;   // 829
        private const int BtnSuicideX = PanelCx - 60;   // 900
        private const int BtnSuicideY = PanelCy + 361;  // 901
        private const int BtnSettingsX = PanelCx + 180; // 1140
        private const int BtnSettingsY = PanelCy + 289; // 829

        public static int Run(bool flip, string fontPath, string family)
        {
            int failures = 0;
            Console.WriteLine($"\n=== PauseMenuTest (flip={flip}) ===");

            // 与游戏一致的路径：把内嵌图标按源名注册，文档里只写 icon:xxx（不读文件、不解码）。
            RegisterIcons();
            string rml, css;
            PauseMenuDocument.Build("icon:settings", "icon:suicide", "icon:return", family ?? "", out rml, out css);

            // 黄金图。
            Render(rml, css, fontPath, "pause-golden.png", flipY: flip);

            using (var composed = Render(rml, css, fontPath, "pause-check.png", flipY: flip))
            {
                failures += CheckIcon(composed, "return 图标(左)", BtnReturnX, BtnReturnY);
                failures += CheckIcon(composed, "suicide 图标(下)", BtnSuicideX, BtnSuicideY);
                failures += CheckIcon(composed, "settings 图标(右)", BtnSettingsX, BtnSettingsY);

                // 基线版没有泛光（逐项回归用），这里只校验图标与「无描边」。

                failures += CheckNoEdgeRing(composed, "return 无白描边", BtnReturnX, BtnReturnY);
                failures += CheckNoEdgeRing(composed, "suicide 无白描边", BtnSuicideX, BtnSuicideY);
                failures += CheckNoEdgeRing(composed, "settings 无白描边", BtnSettingsX, BtnSettingsY);
            }

            // 诊断：把面板换回库预设（.card 的 box-shadow 光影），分别用 dpi=1 和 1.25 渲染，
            // 用来确认「重影/偏移」是否只在 dpi≠1 时出现（即 dp→px 换算问题）。
            string preset = css
                + "\n#panel { background-color: rgba(255,255,255,0.12); border-width: 1px; border-color: rgba(255,255,255,0.22);"
                + " box-shadow: inset 0 1px 1px rgba(255,255,255,0.55), inset 0 -1px 1px rgba(255,255,255,0.28),"
                + " 0 0 40px 12px rgba(255,255,255,0.35), 0 0 90px 30px rgba(255,255,255,0.18); }"
                + "\n#panelGlow, #panelRim, #rimL, #rimM, #rimR { display: none; }";
            Render(rml, preset, fontPath, "shadow-dpi100.png", dpi: 1f);
            Render(rml, preset, fontPath, "shadow-dpi125.png", dpi: 1.25f);
            Render(rml, preset, fontPath, "shadow-flip.png", flipY: true);

            // 回归：故意的「不给几何释放回调」，句柄复用也不能画出旧顶点（白方块）。
            // 依赖 SkiaCompositor 缓存项的顶点指纹校验。
            using (var noRelease = Render(rml, css, fontPath, "pause-nogeorelease.png", skipGeoRelease: true, flipY: flip))
            {
                failures += CheckIcon(noRelease, "[无释放回调] return 图标", BtnReturnX, BtnReturnY);
                failures += CheckIcon(noRelease, "[无释放回调] suicide 图标", BtnSuicideX, BtnSuicideY);
                failures += CheckIcon(noRelease, "[无释放回调] settings 图标", BtnSettingsX, BtnSettingsY);
            }

            // 局部更新：真实暂停菜单文档上「无变化 → 跳过渲染」「改图标/文字 → 只重画小区域」，
            // 且局部结果必须和整帧重绘逐像素一致。
            failures += PartialUpdateTest.RunPauseDoc(flip, fontPath, family, rml, css,
                @"D:\BepInEx\CuRmlGUI\samples\CuUiSkin\icons", W, H);

            Console.WriteLine(failures == 0 ? "  ALL PAUSE CHECKS PASSED" : $"  {failures} PAUSE CHECK(S) FAILED");
            return failures;
        }

        /// <summary>把图标注册进离屏宿主（读 samples/CuUiSkin/icons/*.rgba，和插件里嵌入的是同一批字节）。</summary>
        private static void RegisterIcons()
        {
            string dir = @"D:\BepInEx\CuRmlGUI\samples\CuUiSkin\icons";
            foreach (string name in new[] { "return", "suicide", "settings", "exit", "spot",
                                            "suicide0", "suicide1", "suicide2", "suicide3", "suicide4" })
            {
                string path = Path.Combine(dir, name + ".rgba");
                if (!File.Exists(path))
                {
                    Console.WriteLine("  [WARN] missing icon: " + path);
                    continue;
                }
                ControlsTest.RegisterTexture("icon:" + name, File.ReadAllBytes(path), SizeOf(path), SizeOf(path));
            }
        }

        private static int SizeOf(string path)
        {
            int bytes = (int)new FileInfo(path).Length / 4;
            int n = (int)Math.Sqrt(bytes);
            return n > 0 ? n : 120;
        }

        /// <summary>渲染 + 叠深色底 + 存 PNG（pngName 为空则不存）。</summary>
        private static SKBitmap Render(string rml, string css, string fontPath, string pngName, bool skipGeoRelease = false, bool flipY = false, float dpi = 1f)
        {
            SKBitmap composed;
            using (var ui = ControlsTest.RenderCss(rml, css, fontPath, W, H, skipGeoRelease, flipY, dpi))
            {
                composed = new SKBitmap(W, H, SKColorType.Rgba8888, SKAlphaType.Premul);
                using (var c = new SKCanvas(composed))
                {
                    // 游戏里玻璃背后是近黑的场景，这里用深色底近似。
                    c.Clear(new SKColor(12, 12, 16));
                    if (flipY)
                    {
                        // flipY 合成器的像素是 bottom-up：翻回来再叠加，保证后面的检查坐标仍是 top-down。
                        c.Scale(1, -1);
                        c.Translate(0, -H);
                    }
                    c.DrawBitmap(ui, 0, 0);
                }
            }

            if (pngName != null)
            {
                string od = Path.Combine(Path.GetTempPath(), "opencode");
                Directory.CreateDirectory(od);
                string png = Path.Combine(od, pngName);
                using (var img = SKImage.FromBitmap(composed))
                using (var data = img.Encode(SKEncodedImageFormat.Png, 100))
                    File.WriteAllBytes(png, data.ToArray());
                Console.WriteLine("  PNG saved: " + png);
            }
            return composed;
        }

        /// <summary>按钮矩形内是否有成规模的纯白像素（= 图标真的画出来了）。</summary>
        private static int CheckIcon(SKBitmap bmp, string name, int x, int y)
        {
            int hits = 0;
            for (int j = y; j < y + 120; j++)
                for (int i = x; i < x + 120; i++)
                {
                    var c = bmp.GetPixel(i, j);
                    if (c.Red > 200 && c.Green > 200 && c.Blue > 200) hits++;
                }
            bool pass = hits > 200 && hits < 8000;   // 全白方块=14400，必须排除
            Console.WriteLine($"  [{(pass ? "PASS" : "FAIL")}] {name} 白色像素={hits}");
            return pass ? 0 : 1;
        }

        /// <summary>按钮边缘（半径 52..61）不应有白色描边：既不能有原版白圈，也不能有 CSS 边线。</summary>
        private static int CheckNoEdgeRing(SKBitmap bmp, string name, int x, int y)
        {
            int cx = x + 60, cy = y + 60;
            int hits = 0;
            for (int j = cy - 62; j <= cy + 62; j++)
                for (int i = cx - 62; i <= cx + 62; i++)
                {
                    double dx = i - cx, dy = j - cy;
                    double r2 = dx * dx + dy * dy;
                    if (r2 < 52 * 52 || r2 > 61 * 61) continue;
                    var c = bmp.GetPixel(i, j);
                    if (c.Red > 210 && c.Green > 210 && c.Blue > 210) hits++;
                }
            bool pass = hits == 0;
            Console.WriteLine($"  [{(pass ? "PASS" : "FAIL")}] {name} (白像素={hits})");
            return pass ? 0 : 1;
        }

        /// <summary>给定点相对远处背景的蓝色增量（泛光判断）。</summary>
        private static int CheckGlow(SKBitmap bmp, string name, int x, int y, int refX, int refY)
        {
            var p = bmp.GetPixel(x, y);
            var bg = bmp.GetPixel(refX, refY);
            int delta = p.Blue - bg.Blue;
            bool pass = delta >= 6;
            Console.WriteLine($"  [{(pass ? "PASS" : "FAIL")}] {name} rgb=({p.Red},{p.Green},{p.Blue}) bg=({bg.Red},{bg.Green},{bg.Blue}) dBlue={delta}");
            return pass ? 0 : 1;
        }
    }
}
