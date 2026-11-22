"""
用**原始贴图**拼一张「原版 SaveMenu」的对照图（离线近似），用来和我们的玻璃版对比。

原版构成（来自 Prefab / UnityPy）：
  - blackGradient 64×64 拉伸到 612×545 @ 顶部居中；
  - 两个 uiBlockSmall 32×32 **九宫格**拉伸到 256×256 @ (682,27) / (982,27)；
  - 图标 saveicon 32×32 / playicon 21×32 双线性放大到 96×96 居中。
"""
import os
import sys

from PIL import Image, ImageDraw

W, H = 1920, 1080
SRC = os.path.join(os.environ.get("TEMP", "."), "opencode", "unityui")
OUT = os.path.join(os.environ.get("TEMP", "."), "opencode")


def nine_slice(img, size, border):
    w, h = img.size
    tw, th = size
    out = Image.new("RGBA", (tw, th), (0, 0, 0, 0))
    b = border
    # 四角
    out.paste(img.crop((0, 0, b, b)), (0, 0))
    out.paste(img.crop((w - b, 0, w, b)), (tw - b, 0))
    out.paste(img.crop((0, h - b, b, h)), (0, th - b))
    out.paste(img.crop((w - b, h - b, w, h)), (tw - b, th - b))
    # 四边
    out.paste(img.crop((b, 0, w - b, b)).resize((tw - 2 * b, b), Image.NEAREST), (b, 0))
    out.paste(img.crop((b, h - b, w - b, h)).resize((tw - 2 * b, b), Image.NEAREST), (b, th - b))
    out.paste(img.crop((0, b, b, h - b)).resize((b, th - 2 * b), Image.NEAREST), (0, b))
    out.paste(img.crop((w - b, b, w, h - b)).resize((b, th - 2 * b), Image.NEAREST), (tw - b, b))
    # 中心
    out.paste(img.crop((b, b, w - b, h - b)).resize((tw - 2 * b, th - 2 * b), Image.NEAREST), (b, b))
    return out


def load(name):
    p = os.path.join(SRC, name + ".png")
    return Image.open(p).convert("RGBA") if os.path.exists(p) else None


def main():
    backdrop = sys.argv[1] if len(sys.argv) > 1 else None
    if backdrop and os.path.exists(backdrop):
        canvas = Image.open(backdrop).convert("RGBA").resize((W, H))
    else:
        canvas = Image.new("RGBA", (W, H), (12, 14, 24, 255))

    # 原版 blackGradient（64×64 拉伸到 612×545，顶部居中）
    g = load("blackGradient")
    if g:
        grad = g.resize((612, 545), Image.BILINEAR)
        canvas.alpha_composite(grad, (W // 2 - 306, 0))

    # 两个 256×256 按钮（九宫格）
    block = load("uiBlockSmall")
    icons = [load("saveicon"), load("playicon")]
    rects = [(W // 2 - 278, 27), (W // 2 + 22, 27)]
    for i, (x, y) in enumerate(rects):
        if block:
            canvas.alpha_composite(nine_slice(block, (256, 256), 12), (x, y))
        ic = icons[i]
        if ic:
            k = 96 / max(ic.width, ic.height)
            ic = ic.resize((max(1, int(ic.width * k)), max(1, int(ic.height * k))), Image.BILINEAR)
            canvas.alpha_composite(ic, (x + (256 - ic.width) // 2, y + (256 - ic.height) // 2))

    out = os.path.join(OUT, "save-original-mock.png")
    canvas.convert("RGB").save(out, quality=95)
    print("saved", out)


if __name__ == "__main__":
    main()
