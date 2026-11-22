"""
用 UnityPy 盘点游戏里的 UI 资源。

用法：
    py tools/ui-assets/inspect_assets.py types            # 各 .assets 文件里的对象类型直方图
    py tools/ui-assets/inspect_assets.py sprites          # 列出所有 Sprite/Texture2D 的名称与尺寸
    py tools/ui-assets/inspect_assets.py dump <关键字>     # 把名字里含关键字的 Sprite 导出成 PNG

导出目录：%TEMP%\\opencode\\unityui\\
"""
import os
import sys
from collections import Counter

import UnityPy

GAME = r"C:\Program Files (x86)\Steam\steamapps\common\Casualties Unknown\CasualtiesUnknown_Data"
FILES = ["resources.assets", "sharedassets0.assets", "sharedassets1.assets",
         "globalgamemanagers.assets", "level0", "level1"]
OUT = os.path.join(os.environ.get("TEMP", "."), "opencode", "unityui")


def each_obj():
    for name in FILES:
        path = os.path.join(GAME, name)
        if not os.path.exists(path):
            continue
        env = UnityPy.load(path)
        for obj in env.objects:
            yield name, obj


def cmd_types():
    per_file = {}
    for name, obj in each_obj():
        per_file.setdefault(name, Counter())[obj.type.name] += 1
    for name, c in per_file.items():
        print("==", name)
        for t, n in c.most_common():
            print(f"   {t:24s} {n}")


def cmd_sprites():
    rows = []
    for name, obj in each_obj():
        if obj.type.name not in ("Sprite", "Texture2D"):
            continue
        try:
            d = obj.read()
        except Exception as e:
            continue
        w = getattr(d, "m_Width", None) or getattr(d, "m_Rect", None) and int(d.m_Rect.width)
        h = getattr(d, "m_Height", None) or getattr(d, "m_Rect", None) and int(d.m_Rect.height)
        rows.append((name, obj.type.name, d.m_Name, w, h))
    rows.sort(key=lambda r: (r[1], r[2].lower()))
    for r in rows:
        print(f"{r[0]:22s} {r[1]:10s} {r[2][:60]:60s} {r[3]}x{r[4]}")
    print("total:", len(rows))


def cmd_dump(keyword):
    os.makedirs(OUT, exist_ok=True)
    n = 0
    for name, obj in each_obj():
        if obj.type.name != "Sprite":
            continue
        try:
            d = obj.read()
        except Exception:
            continue
        if keyword.lower() not in d.m_Name.lower():
            continue
        try:
            img = d.image
        except Exception as e:
            print("!! image failed:", d.m_Name, e)
            continue
        if img is None:
            continue
        safe = "".join(ch if ch.isalnum() or ch in "-_." else "_" for ch in d.m_Name)
        path = os.path.join(OUT, f"{safe}.png")
        img.save(path)
        print(f"{d.m_Name:50s} {img.width}x{img.height} -> {path}")
        n += 1
    print("dumped:", n, "->", OUT)


if __name__ == "__main__":
    cmd = sys.argv[1] if len(sys.argv) > 1 else "types"
    if cmd == "types":
        cmd_types()
    elif cmd == "sprites":
        cmd_sprites()
    elif cmd == "dump":
        cmd_dump(sys.argv[2] if len(sys.argv) > 2 else "")
    else:
        print(__doc__)
