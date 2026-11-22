using System;
using System.IO;
using CuRmlGUI.UiSkin;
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

            string iconDir = @"D:\BepInEx\CuRmlGUI\assets\icons".Replace("\\", "/");
            string rml, css;
            PauseMenuDocument.Build(iconDir, family ?? "", out rml, out css);

            // 黄金图。
            Render(rml, css, fontPath, "pause-golden.png");

            using (var composed = Render(rml, css, fontPath, null))
            {
                failures += CheckIcon(composed, "return 图标(左)", BtnReturnX, BtnReturnY);
                failures += CheckIcon(composed, "suicide 图标(下)", BtnSuicideX, BtnSuicideY);
                failures += CheckIcon(composed, "settings 图标(右)", BtnSettingsX, BtnSettingsY);

                failures += CheckGlow(composed, "面板左侧泛光", PanelCx - 300 - 40, PanelCy, 60, 100);
                failures += CheckGlow(composed, "按钮外侧泛光", BtnSettingsX + 120 + 24, BtnSettingsY + 60, 60, 100);
            }

            // 回归：故意的「不给几何释放回调」，句柄复用也不能画出旧顶点（白方块）。
            // 依赖 SkiaCompositor 缓存项的顶点指纹校验。
            using (var noRelease = Render(rml, css, fontPath, "pause-nogeorelease.png", skipGeoRelease: true))
            {
                failures += CheckIcon(noRelease, "[无释放回调] return 图标", BtnReturnX, BtnReturnY);
                failures += CheckIcon(noRelease, "[无释放回调] suicide 图标", BtnSuicideX, BtnSuicideY);
                failures += CheckIcon(noRelease, "[无释放回调] settings 图标", BtnSettingsX, BtnSettingsY);
            }

            Console.WriteLine(failures == 0 ? "  ALL PAUSE CHECKS PASSED" : $"  {failures} PAUSE CHECK(S) FAILED");
            return failures;
        }

        /// <summary>渲染 + 叠深色底 + 存 PNG（pngName 为空则不存）。</summary>
        private static SKBitmap Render(string rml, string css, string fontPath, string pngName, bool skipGeoRelease = false)
        {
            SKBitmap composed;
            using (var ui = ControlsTest.RenderCss(rml, css, fontPath, W, H, skipGeoRelease))
            {
                composed = new SKBitmap(W, H, SKColorType.Rgba8888, SKAlphaType.Premul);
                using (var c = new SKCanvas(composed))
                {
                    // 游戏里玻璃背后是近黑的场景，这里用深色底近似。
                    c.Clear(new SKColor(12, 12, 16));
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
            bool pass = hits > 100;
            Console.WriteLine($"  [{(pass ? "PASS" : "FAIL")}] {name} 白色像素={hits}");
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
