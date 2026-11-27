using System;
using System.IO;
using CuRmlGUI;
using SkiaSharp;

namespace CuRmlGUI.RenderTest
{
    /// <summary>
    /// 验证两套主题预设：<see cref="FrostedGlassTheme"/>（磨砂）与 <see cref="LiquidGlassTheme"/>（液态）。
    ///
    /// <para>两者是<b>不同材质</b>，测试要钉住这个区别，而不是只检查「CSS 里有 .card」：</para>
    /// <list type="bullet">
    /// <item>磨砂：必须有明显 tint（0.12）+ 对角 sheen + 柔和外阴影；</item>
    /// <item>液态：tint 必须极淡（≤0.10，否则就成了磨砂）、必须是 1px 硬亮边（blur=0）、
    ///   按钮必须是胶囊形、文字必须有投影（不能靠压暗背景保可读性）；</item>
    /// <item>两套 CSS 不能相同（防止某次改动把一套复制成另一套）。</item>
    /// </list>
    /// <para>另外各渲染一张示例 PNG 供人工确认。</para>
    /// </summary>
    internal static class ThemeTest
    {
        public static int Run(bool flip, string fontPath, string family)
        {
            int failures = 0;
            Console.WriteLine($"\n=== ThemeTest (flip={flip}) ===");

            string frosted = FrostedGlassTheme.Css;
            string liquid = LiquidGlassTheme.Css;

            // —— 磨砂：原有契约不变 ——
            failures += CheckContains(frosted, ".card", "磨砂·玻璃面板 .card");
            failures += CheckContains(frosted, ".lg-button", "磨砂·玻璃按钮 .lg-button");
            failures += CheckContains(frosted, "input[type=checkbox]", "磨砂·复选框");
            failures += CheckContains(frosted, "input[type=range] sliderbar", "磨砂·滑块圆钮");
            failures += CheckContains(frosted, "inset 0 1px 1px rgba(255,255,255,0.55)", "磨砂·面板顶部边缘高光");
            failures += CheckContains(frosted, "0 8px 24px", "磨砂·面板外阴影");
            failures += CheckContains(frosted, "135deg", "磨砂·对角 sheen");
            failures += CheckContains(frosted, "rgba(255,255,255,0.12)", "磨砂·可辨识的 tint（0.12）");
            failures += CheckNotContains(frosted, "#ff5a5a", "磨砂·无红色炫彩");
            failures += CheckNotContains(frosted, "#34C759", "磨砂·无绿色炫彩");

            // —— 液态：同一套类名契约，但材质必须不一样 ——
            failures += CheckContains(liquid, ".card", "液态·面板 .card（与磨砂同一契约）");
            failures += CheckContains(liquid, ".lg-button", "液态·按钮 .lg-button（与磨砂同一契约）");
            failures += CheckContains(liquid, "input[type=checkbox]", "液态·复选框");
            failures += CheckContains(liquid, "input[type=range] sliderbar", "液态·滑块圆钮");
            failures += CheckContains(liquid, "border-radius: 999px", "液态·按钮胶囊形");
            failures += CheckContains(liquid, "border-radius: 28px", "液态·面板圆角矩形（28px，非胶囊——面板不该是胶囊型）");
            failures += CheckContains(liquid, "font-effect: shadow(", "液态·文字投影（保可读性）");
            failures += CheckContains(liquid, "inset 0 1px 0 rgba(255,255,255,0.55)", "液态·1px 硬亮边（无模糊半径）");
            failures += CheckNotContains(liquid, "backdrop-filter", "液态·不依赖 CSS 背景模糊（折射由 GPU 层负责）");
            failures += CheckNotContains(liquid, "rgba(255,255,255,0.12)", "液态·tint 不能是磨砂那种浓度");
            failures += CheckTrue(frosted != liquid, "两套主题 CSS 不相同（不是复制品）");

            // 液态面板 tint 必须 ≤ 0.10：抽 .card 段里的 background-color 判断。
            float alpha = ExtractCardAlpha(liquid);
            failures += CheckTrue(alpha > 0f && alpha <= 0.10f,
                $"液态·面板 tint 极淡（alpha={alpha:0.00}，上限 0.10）");

            Render(frosted, family, fontPath, "theme-frosted.png");
            Render(liquid, family, fontPath, "theme-liquid.png");

            Console.WriteLine(failures == 0 ? "  ALL THEME CHECKS PASSED" : $"  {failures} THEME CHECK(S) FAILED");
            return failures;
        }

        /// <summary>取液态主题 <c>.card</c> 的 background-color alpha（写成十六进制或关键字时返回 -1）。</summary>
        private static float ExtractCardAlpha(string css)
        {
            int i = css.IndexOf(".card", StringComparison.Ordinal);
            if (i < 0) return -1f;
            int bg = css.IndexOf("background-color:", i, StringComparison.Ordinal);
            if (bg < 0) return -1f;
            int open = css.IndexOf('(', bg);
            int close = css.IndexOf(')', open);
            if (open < 0 || close < 0) return -1f;

            string[] parts = css.Substring(open + 1, close - open - 1).Split(',');
            if (parts.Length < 4) return -1f;

            float a;
            return float.TryParse(parts[3].Trim(), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out a) ? a : -1f;
        }

        private static void Render(string themeCss, string family, string fontPath, string fileName)
        {
            try
            {
                string full = themeCss + @"
body { width: 100%; height: 100%; background-color: #1e1e28; color: #ffffff; font-family: " + (family ?? "") + @"; }
#card1 { position: absolute; left: 10px; top: 10px; width: 200px; height: 100px; }
#btn1 { position: absolute; left: 10px; top: 122px; width: 110px; height: 36px; text-align: center; line-height: 36px; }
#chk { position: absolute; left: 12px; top: 176px; }
#rng { position: absolute; left: 10px; top: 208px; width: 240px; }
";
                using (var bmp = ControlsTest.RenderCss(Rml, full, fontPath, 420, 250))
                {
                    string outDir = Path.Combine(Path.GetTempPath(), "opencode");
                    Directory.CreateDirectory(outDir);
                    string pngPath = Path.Combine(outDir, fileName);
                    using (var img = SKImage.FromBitmap(bmp))
                    using (var data = img.Encode(SKEncodedImageFormat.Png, 100))
                        File.WriteAllBytes(pngPath, data.ToArray());
                    Console.WriteLine($"  PNG saved: {pngPath}");
                }
            }
            catch (Exception e) { Console.WriteLine("  PNG render skipped: " + e.Message); }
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

        private static int CheckTrue(bool ok, string name)
        {
            Console.WriteLine($"  [{(ok ? "PASS" : "FAIL")}] {name}");
            return ok ? 0 : 1;
        }

        private const string Rml = @"
<rml>
<head></head>
<body>
  <div class=""card"" id=""card1""></div>
  <div class=""lg-button"" id=""btn1"">Button</div>
  <input type=""checkbox"" checked="""" id=""chk""/>
  <input type=""range"" min=""0"" max=""100"" value=""60"" id=""rng""/>
</body>
</rml>";
    }
}
