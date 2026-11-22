"""列出 level1/level0 里所有「顶层」RectTransform（没有 RectTransform 父的），即 UI 根面板。
用法: py tools/ui-assets/list_roots.py [level1|level0]
"""
import os
import sys
import UnityPy

GAME = r"C:\Program Files (x86)\Steam\steamapps\common\Casualties Unknown\CasualtiesUnknown_Data"


def deref(ptr):
    if ptr is None or getattr(ptr, "m_PathID", 0) == 0:
        return None
    try:
        return ptr.read()
    except Exception:
        return None


def main():
    fname = sys.argv[1] if len(sys.argv) > 1 else "level1"
    env = UnityPy.load(os.path.join(GAME, fname))

    roots = []
    seen = set()
    for o in env.objects:
        if o.type.name != "RectTransform":
            continue
        try:
            tr = o.read()
        except Exception:
            continue
        go = deref(getattr(tr, "m_GameObject", None))
        name = getattr(go, "m_Name", "?")
        try:
            parent = getattr(tr, "m_Father", None)
            pid = getattr(parent, "m_PathID", 0) if parent is not None else 0
        except Exception:
            pid = 0
        if pid == 0 and name not in seen:
            seen.add(name)
            roots.append(name)

    for n in sorted(roots):
        print(n)


if __name__ == "__main__":
    main()
