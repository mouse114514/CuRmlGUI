"""
把 UnityPy 导出的像素图标处理成插件内嵌用的 <name>.rgba（直通 RGBA、非预乘）。

游戏 UI 图标是「不透明黑圆 + 纯白（或带红）图形」，外面还有一圈白描边（40×40 下半径 18~20）。
管线（和暂停菜单那批一致）：
  1. **亮度转 alpha**：黑→透明，白/彩色→不透明（保留原色，红色强调不会丢）；
  2. **半径过滤**：丢掉外圈白描边，只留中心图形；
  3. 裁到内容包围盒；
  4. **最近邻整数倍放大**到目标尺寸（像素风，绝不插值）；
  5. 透明像素 RGB 归零（避免 premul 时渗色）。

用法：
    py tools/ui-assets/cut_icons.py <输入png> <输出前缀> [--radius 0.40] [--size 120]
"""
import os
import sys

from PIL import Image


def main():
    src = sys.argv[1]
    out = sys.argv[2]
    radius_ratio = float(sys.argv[3]) if len(sys.argv) > 3 else 0.40
    size = int(sys.argv[4]) if len(sys.argv) > 4 else 120

    im = Image.open(src).convert("RGBA")
    w, h = im.size
    cx, cy = (w - 1) / 2.0, (h - 1) / 2.0
    r = min(w, h) * radius_ratio
    r2 = r * r

    px = im.load()
    kept = 0
    for y in range(h):
        for x in range(w):
            cr, cg, cb, ca = px[x, y]
            if ca == 0:
                px[x, y] = (0, 0, 0, 0)
                continue
            lum = max(cr, cg, cb)
            a = ca * lum // 255
            dx, dy = x - cx, y - cy
            if dx * dx + dy * dy > r2:
                a = 0
            if a == 0:
                px[x, y] = (0, 0, 0, 0)
            else:
                px[x, y] = (cr, cg, cb, a)
                kept += 1

    bbox = im.getbbox()
    if bbox:
        mx = (bbox[0] + bbox[2]) // 2
        my = (bbox[1] + bbox[3]) // 2
        half = max(bbox[2] - bbox[0], bbox[3] - bbox[1]) // 2 + 1
        im = im.crop((max(0, mx - half), max(0, my - half),
                      min(w, mx + half), min(h, my + half)))

    k = max(1, size // max(1, im.width))
    im = im.resize((im.width * k, im.height * k), Image.NEAREST)

    data = bytearray(im.tobytes())
    for i in range(0, len(data), 4):
        if data[i + 3] == 0:
            data[i] = data[i + 1] = data[i + 2] = 0

    os.makedirs(os.path.dirname(out) or ".", exist_ok=True)
    with open(out + ".rgba", "wb") as f:
        f.write(bytes(data))

    print("%s -> %s.rgba  %dx%d  (kept %d px, radius %.1f)"
          % (os.path.basename(src), out, im.width, im.height, kept, r))

    prev = Image.new("RGBA", (im.width * 4, im.height * 4), (30, 30, 38, 255))
    prev.alpha_composite(im.resize((im.width * 4, im.height * 4), Image.NEAREST))
    prev.save(out + "-preview.png")


if __name__ == "__main__":
    main()
