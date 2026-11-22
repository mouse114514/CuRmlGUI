"""列出 level1/level0 里所有 GameObject 名（可选关键字过滤）。
用法: py tools/ui-assets/list_gos.py [level1|level0] [关键字]
"""
import os
import sys
import UnityPy

GAME = r"C:\Program Files (x86)\Steam\steamapps\common\Casualties Unknown\CasualtiesUnknown_Data"


def main():
    fname = sys.argv[1] if len(sys.argv) > 1 else "level1"
    kw = sys.argv[2].lower() if len(sys.argv) > 2 else ""
    env = UnityPy.load(os.path.join(GAME, fname))
    names = set()
    for o in env.objects:
        if o.type.name != "GameObject":
            continue
        try:
            n = o.read().m_Name or ""
        except Exception:
            continue
        if kw and kw not in n.lower():
            continue
        names.add(n)
    for n in sorted(names):
        print(n)


if __name__ == "__main__":
    main()
