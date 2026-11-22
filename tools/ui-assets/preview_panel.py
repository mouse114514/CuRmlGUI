"""
离线预览一个面板文档：把 UI 文档渲染图叠在「背景 + 模拟磨砂」上。

GPU 磨砂没法离屏跑，这里用「背景高斯模糊 + 圆角裁剪」近似：
  1. 生成/读取一张背景（默认合成一个暗色洞穴样的场景，方便看清模糊）；
  2. 全图做一次高斯模糊，作为「玻璃后面看到的内容」；
  3. 把模糊图裁剪进每个玻璃面板的圆角矩形里（就是磨砂网格的效果）；
  4. 最后把文档渲染图（透明背景）叠上去。

用法：
    py tools/ui-assets/preview_panel.py <doc.png> <out.png> [x,y,w,h;x,y,w,h ...]
    例：py tools/ui-assets/preview_panel.py savemenu.png savemenu-preview.png "682,27,256,256;982,27,256,256"
"""
import math
import os
import random
import sys

from PIL import Image, ImageDraw, ImageFilter

W, H = 1920, 1080


def make_backdrop():
    """合成一个暗色洞穴：深蓝渐变 + 几块岩石 + 一个亮月，便于观察模糊。"""
    rnd = random.Random(7)
    img = Image.new("RGBA", (W, H), (10, 14, 26, 255))
    d = ImageDraw.Draw(img)
    for y in range(H):
        t = y / H
        d.line([(0, y), (W, y)], fill=(int(10 + 18 * t), int(14 + 22 * t), int(26 + 34 * t), 255))

    # 岩石块
    for _ in range(26):
        cx, cy = rnd.uniform(0, W), rnd.uniform(0, H)
        rw, rh = rnd.uniform(120, 380), rnd.uniform(90, 260)
        shade = rnd.randint(34, 78)
        d.ellipse([cx - rw / 2, cy - rh / 2, cx + rw / 2, cy + rh / 2],
                  fill=(shade, shade + 6, shade + 16, 255))

    # 月亮
    d.ellipse([W * 0.72, H * 0.12, W * 0.72 + 190, H * 0.12 + 190], fill=(226, 220, 240, 255))
    img = img.filter(ImageFilter.GaussianBlur(2))

    # 一点噪点，接近像素画场景
    px = img.load()
    for _ in range(60000):
        x, y = rnd.randrange(W), rnd.randrange(H)
        r, g, b, a = px[x, y]
        k = rnd.randint(-12, 12)
        px[x, y] = (max(0, min(255, r + k)), max(0, min(255, g + k)), max(0, min(255, b + k)), a)
    return img


def rounded_mask(size, radius):
    m = Image.new("L", size, 0)
    ImageDraw.Draw(m).rounded_rectangle([0, 0, size[0] - 1, size[1] - 1], radius=radius, fill=255)
    return m


def apply_native_gradient(img):
    """模拟原版 blackGradient（UGUI，位于玻璃之下）：612×545 @ 顶部居中，顶部 alpha 1 → 底部 0。
    它会被一起抓进磨砂源，所以先作用在背景上，再做模糊。"""
    layer = Image.new("RGBA", (W, H), (0, 0, 0, 0))
    d = ImageDraw.Draw(layer)
    x0, x1 = W // 2 - 306, W // 2 + 306
    y0, y1 = 0, 545
    for y in range(y0, y1):
        t = (y - y0) / (y1 - y0)
        if t < 0.45:
            a = 255 + (140 - 255) * (t / 0.45)
        else:
            a = 140 * (1 - (t - 0.45) / 0.55)
        d.line([(x0, y), (x1, y)], fill=(0, 0, 0, int(max(0, min(255, a)))))
    out = img.copy()
    out.alpha_composite(layer)
    return out


def main():
    doc_path = sys.argv[1]
    out_path = sys.argv[2]
    rects = sys.argv[3] if len(sys.argv) > 3 else ""
    radius = int(sys.argv[4]) if len(sys.argv) > 4 else 28

    bg = make_backdrop()
    bg = apply_native_gradient(bg)          # 原版黑渐变（在玻璃之下）
    blurred = bg.filter(ImageFilter.GaussianBlur(18))

    canvas = bg.copy()
    for part in [r for r in rects.split(";") if r.strip()]:
        x, y, w, h = (int(float(v)) for v in part.split(","))
        patch = blurred.crop((x, y, x + w, y + h))
        canvas.paste(patch, (x, y), rounded_mask((w, h), radius))

    doc = Image.open(doc_path).convert("RGBA")
    if doc.size != (W, H):
        doc = doc.resize((W, H), Image.NEAREST)
    canvas.alpha_composite(doc)

    canvas.convert("RGB").save(out_path, quality=95)
    print("saved", out_path)


if __name__ == "__main__":
    main()
