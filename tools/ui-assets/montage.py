"""把 dump 出来的 UI 贴图拼成一张对照表（带文件名标签），方便一次看完。

用法： py tools/ui-assets/montage.py <目录> <输出png> [每行个数] [单格最大边长]
"""
import os
import sys

from PIL import Image, ImageDraw

src = sys.argv[1] if len(sys.argv) > 1 else os.path.join(os.environ["TEMP"], "opencode", "unityui")
out = sys.argv[2] if len(sys.argv) > 2 else os.path.join(src, "sheet.png")
cols = int(sys.argv[3]) if len(sys.argv) > 3 else 4
cell = int(sys.argv[4]) if len(sys.argv) > 4 else 180

files = sorted(f for f in os.listdir(src) if f.lower().endswith(".png"))
if not files:
    print("no png in", src)
    raise SystemExit(1)

rows = (len(files) + cols - 1) // cols
sheet = Image.new("RGBA", (cols * cell, rows * (cell + 14)), (28, 28, 34, 255))
draw = ImageDraw.Draw(sheet)

for i, f in enumerate(files):
    im = Image.open(os.path.join(src, f)).convert("RGBA")
    w, h = im.size
    k = min((cell - 8) / max(1, w), (cell - 8) / max(1, h))
    if k > 1:
        k = max(1, int(k))          # 像素风：整数倍最近邻
    im = im.resize((max(1, int(w * k)), max(1, int(h * k))), Image.NEAREST)
    x = (i % cols) * cell + (cell - im.width) // 2
    y = (i // cols) * (cell + 14) + (cell - im.height) // 2
    # 棋盘底，方便看透明度
    for by in range(0, im.height, 8):
        for bx in range(0, im.width, 8):
            c = (58, 58, 66, 255) if ((bx // 8 + by // 8) % 2 == 0) else (72, 72, 82, 255)
            draw.rectangle([x + bx, y + by, x + bx + 7, y + by + 7], fill=c)
    sheet.alpha_composite(im, (x, y))
    draw.text(((i % cols) * cell + 4, (i // cols) * (cell + 14) + cell - 1), f[:26], fill=(200, 200, 210, 255))

sheet.save(out)
print("saved", out, len(files), "images")
