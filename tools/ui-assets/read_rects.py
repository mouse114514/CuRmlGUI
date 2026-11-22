"""读指定 UI 层级里每个 RectTransform 的完整属性（anchor/pivot/sizeDelta/anchoredPosition）。
用法: py tools/ui-assets/read_rects.py <GameObject 名> [文件名]
"""
import os
import sys
import UnityPy

GAME = r"C:\Program Files (x86)\Steam\steamapps\common\Casualties Unknown\CasualtiesUnknown_Data"
FILES = ["level1", "level0"]


def deref(ptr):
    if ptr is None or getattr(ptr, "m_PathID", 0) == 0:
        return None
    try:
        return ptr.read()
    except Exception:
        return None


def load():
    envs = {}
    for name in FILES:
        p = os.path.join(GAME, name)
        if os.path.exists(p):
            envs[name] = UnityPy.load(p)
    return envs


def rect_info(tr):
    def v(x):
        try:
            return "%.2f" % x
        except Exception:
            return "?"

    def c2(v2):
        try:
            return v2.x, v2.y
        except Exception:
            try:
                return v2[0], v2[1]
            except Exception:
                return 0, 0

    ax, ay = c2(tr.m_AnchorMin)
    bx, by = c2(tr.m_AnchorMax)
    px, py = c2(tr.m_Pivot)
    sx, sy = c2(tr.m_SizeDelta)
    axp, ayp = c2(tr.m_AnchoredPosition)
    return ("anchorMin=(%s,%s) anchorMax=(%s,%s) pivot=(%s,%s) size=(%s,%s) ap=(%s,%s)"
            % (v(ax), v(ay), v(bx), v(by), v(px), v(py), v(sx), v(sy), v(axp), v(ayp)))


def walk(tr, depth, maxdepth):
    if tr is None or depth > maxdepth:
        return
    go = deref(getattr(tr, "m_GameObject", None))
    name = getattr(go, "m_Name", "?")
    print("  " * depth + name + "   " + rect_info(tr))
    for ch in getattr(tr, "m_Children", []) or []:
        walk(deref(ch), depth + 1, maxdepth)


def find_go(envs, name):
    for fname, env in envs.items():
        for o in env.objects:
            if o.type.name != "GameObject":
                continue
            g = deref(o)
            if g is None:
                continue
            if (g.m_Name or "") == name:
                yield fname, g


def main():
    envs = load()
    name = sys.argv[1]
    only = sys.argv[2] if len(sys.argv) > 2 else None
    maxdepth = int(os.environ.get("UI_MAXDEPTH", "99"))
    for fname, g in find_go(envs, name):
        if only and fname != only:
            continue
        tr = None
        for pair in getattr(g, "m_Component", []) or []:
            d = deref(getattr(pair, "component", None))
            if type(d).__name__ == "RectTransform":
                tr = d
                break
        if tr is None:
            continue
        print("\n===== %s / %s =====" % (fname, g.m_Name))
        walk(tr, 0, maxdepth)


if __name__ == "__main__":
    main()
