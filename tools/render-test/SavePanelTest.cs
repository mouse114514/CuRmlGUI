using System;
using System.IO;
using CuUiSkin;
using SkiaSharp;

namespace CuRmlGUI.RenderTest
{
    /// <summary>
    /// SaveMenu（保存并离开 / 继续）黄金图：加载游戏里同一份 <see cref="SavePanelDocument"/>，
    /// 在 1920×1080 下渲染，检查：
    ///  1) 两个 256×256 按钮在 (<c>-150,-155</c>) / (<c>150,-155</c>) 锚点算出来的位置；
    ///  2) 两个按钮里都画出了 96×96 图标（白色像素量在合理区间）；
    ///  3) 顶部黑渐变存在（按钮上方的黑比屏幕底部更不透明）。
    /// 同时输出 PNG 供人眼比对。
    /// </summary>
    internal static class SavePanelTest
    {
        private const int W = 1920;
        private const int H = 1080;

        // 按钮：anchor (0.5,1) pivot 0.5，尺寸 256×256，pos (-150,-155)/(150,-155)
        private const int BtnSaveX = W / 2 - 150 - 128;   // 682
        private const int BtnSaveY = 155 - 128;           // 27
        private const int BtnContX = W / 2 + 150 - 128;   // 982
        private const int BtnContY = 27;

        public static int Run(bool flip, string fontPath, string family)
        {
            int failures = 0;
            Console.WriteLine($"\n=== SavePanelTest (flip={flip}) ===");

            RegisterIcons();
            string rml, css;
            SavePanelDocument.Build("icon:saveicon", "icon:playicon", family ?? "", out rml, out css);

            using (var bmp = ControlsTest.RenderCss(rml, css, fontPath, W, H, false, flip))
            {
                failures += CheckIcon(bmp, "save 图标(左)", BtnSaveX, BtnSaveY);
                failures += CheckIcon(bmp, "continue 图标(右)", BtnContX, BtnContY);
                failures += CheckGradient(bmp);

                try
                {
                    string od = Path.Combine(Path.GetTempPath(), "opencode");
                    Directory.CreateDirectory(od);
                    string p = Path.Combine(od, flip ? "savemenu-flip.png" : "savemenu.png");
                    using (var img = SKImage.FromBitmap(bmp))
                    using (var data = img.Encode(SKEncodedImageFormat.Png, 100))
                        File.WriteAllBytes(p, data.ToArray());
                    Console.WriteLine("  PNG saved: " + p);
                }
                catch (Exception e) { Console.WriteLine("  PNG save failed: " + e.Message); }
            }

            Console.WriteLine(failures == 0 ? "  ALL SAVEMENU CHECKS PASSED" : $"  {failures} SAVEMENU CHECK(S) FAILED");
            return failures;
        }

        private static void RegisterIcons()
        {
            string dir = @"D:\BepInEx\CuRmlGUI\samples\CuUiSkin\icons";
            foreach (string name in new[] { "saveicon", "playicon" })
            {
                string path = Path.Combine(dir, name + ".rgba");
                if (!File.Exists(path)) { Console.WriteLine("  [WARN] missing icon: " + path); continue; }
                int n = (int)Math.Sqrt(new FileInfo(path).Length / 4);
                ControlsTest.RegisterTexture("icon:" + name, File.ReadAllBytes(path), n, n);
            }
        }

        /// <summary>按钮中心 1/3 区域内白色像素量：图标画出来才有，纯色块会接近 0。</summary>
        private static int CheckIcon(SKBitmap bmp, string name, int x, int y)
        {
            int hits = 0;
            for (int j = y + 128 - 48; j < y + 128 + 48; j++)
                for (int i = x + 128 - 48; i < x + 128 + 48; i++)
                {
                    var c = bmp.GetPixel(i, j);
                    if (c.Red > 200 && c.Green > 200 && c.Blue > 200 && c.Alpha > 200) hits++;
                }
            bool pass = hits > 40 && hits < 6000;   // 96×96 全白 = 9216，必须排除整块白
            Console.WriteLine($"  [{(pass ? "PASS" : "FAIL")}] {name} 白色像素={hits}");
            return pass ? 0 : 1;
        }

        /// <summary>
        /// 文档里**不能**再画顶部黑渐变：UI 纹理画在磨砂玻璃之上，0.7~1.0 的黑会把磨砂
        /// 整个盖掉（表现为「按钮完全不透明、没有模糊」）。渐变交给原版 blackGradient
        /// （UGUI，在玻璃之下）。这里断言那块区域是透明的。
        /// </summary>
        private static int CheckGradient(SKBitmap bmp)
        {
            // 位图是预乘 RGBA：透明处 RGB 都是 0，只能比 alpha。
            var top = bmp.GetPixel(660, 30);
            var bottom = bmp.GetPixel(660, 1000);
            bool pass = top.Alpha < 16 && bottom.Alpha < 16;
            Console.WriteLine($"  [{(pass ? "PASS" : "FAIL")}] 文档不覆盖黑渐变 alpha top={top.Alpha} bottom={bottom.Alpha}");
            return pass ? 0 : 1;
        }
    }
}
