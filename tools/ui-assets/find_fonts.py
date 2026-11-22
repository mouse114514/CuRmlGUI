"""找游戏里的 Font 对象（.ttf 内嵌在 Font.dynamicFontData 里，不落成文件）。
用法: py tools/ui-assets/find_fonts.py [输出目录]
"""
import os
import sys

import UnityPy

GAME = r"C:\Program Files (x86)\Steam\steamapps\common\Casualties Unknown\CasualtiesUnknown_Data"
FILES = ["sharedassets0.assets", "sharedassets1.assets", "resources.assets", "level1"]


def main():
    out = sys.argv[1] if len(sys.argv) > 1 else os.path.join(os.environ["TEMP"], "opencode", "fonts")
    os.makedirs(out, exist_ok=True)
    n = 0
    for f in FILES:
        p = os.path.join(GAME, f)
        if not os.path.exists(p):
            continue
        env = UnityPy.load(p)
        for o in env.objects:
            if o.type.name != "Font":
                continue
            try:
                d = o.read()
            except Exception:
                continue
            name = getattr(d, "m_Name", "?") or "?"
            data = getattr(d, "dynamicFontData", None)
            size = len(data) if data else 0
            print("%-28s %-22s %8d bytes" % (f, name, size))
            if not data:
                continue
            safe = "".join(c if c.isalnum() or c in "-_." else "_" for c in name)[:40]
            dest = os.path.join(out, safe + ".ttf")
            if os.path.exists(dest) and os.path.getsize(dest) == size:
                continue
            with open(dest, "wb") as fh:
                fh.write(bytes(data))
            n += 1
    print("saved", n, "->", out)


if __name__ == "__main__":
    main()