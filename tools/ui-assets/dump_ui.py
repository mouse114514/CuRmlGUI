"""
用 UnityPy 把游戏里的 UI 层级 / Sprite 扒出来。

用法：
    py tools/ui-assets/dump_ui.py list                     # 列出所有 Canvas（含 sorting order）
    py tools/ui-assets/dump_ui.py canvastree <序号>         # 打印该 Canvas 的完整层级
    py tools/ui-assets/dump_ui.py tree <名字关键字>          # 打印名字含关键字的 GameObject 层级（prefab）
    py tools/ui-assets/dump_ui.py sprites <名字关键字>       # 导出该层级里所有 Image 用到的 Sprite（PNG）
    py tools/ui-assets/dump_ui.py allsprites <名字关键字>    # 同上，但按名字过滤所有 Sprite

输出目录：%TEMP%\\opencode\\unityui\\
层级输出可用环境变量 UI_MAXLINES 控制行数（默认 800）。
"""
import os
import sys

import UnityPy

GAME = r"C:\Program Files (x86)\Steam\steamapps\common\Casualties Unknown\CasualtiesUnknown_Data"
FILES = ["level1", "level0", "resources.assets", "sharedassets0.assets", "sharedassets1.assets", "globalgamemanagers.assets"]
OUT = os.path.join(os.environ.get("TEMP", "."), "opencode", "unityui")

_n = 0


def load_all():
    global _n
    envs = []
    for name in FILES:
        p = os.path.join(GAME, name)
        if os.path.exists(p):
            envs.append(UnityPy.load(p))
    _n = sum(len(e.objects) for e in envs)
    return envs


def deref(ptr):
    try:
        if ptr is None or getattr(ptr, "m_PathID", 0) == 0:
            return None
        return ptr.read()
    except Exception:
        return None


def comp_ptr(pair):
    for attr in ("component", "second", "first"):
        v = getattr(pair, attr, None)
        if v is not None:
            return v
    return None


def go_components(go):
    out = []
    for pair in getattr(go, "m_Component", []) or []:
        c = deref(comp_ptr(pair))
        if c is not None:
            out.append(c)
    return out


def transform_of(go):
    for c in go_components(go):
        if type(c).__name__ in ("Transform", "RectTransform"):
            return c
    return None


def comp_label(c):
    tn = type(c).__name__
    if tn == "Canvas":
        return "Canvas(order=%s)" % getattr(c, "m_SortingOrder", "?")
    if tn in ("Transform", "RectTransform"):
        return tn
    if tn != "MonoBehaviour":
        return tn
    script = ""
    try:
        ms = deref(getattr(c, "m_Script", None))
        if ms is not None:
            script = getattr(ms, "m_ClassName", "") or ""
    except Exception:
        pass
    try:
        t = c.read_typetree()
    except Exception:
        t = {}
    keys = set(t.keys())
    extra = ""
    if "m_Sprite" in keys:
        sp = deref(t.get("m_Sprite"))
        extra = "Image(%s)" % (getattr(sp, "m_Name", "?") if sp is not None else "-")
    elif "m_Text" in keys:
        extra = "Text(%r)" % (str(t.get("m_Text") or "")[:32])
    elif "m_text" in keys:
        extra = "TMP(%r)" % (str(t.get("m_text") or "")[:32])
    elif "m_Color" in keys:
        extra = "Graphic"
    if script:
        return (script + ("/" + extra if extra else ""))
    return extra or "MonoBehaviour"


def walk_tr(tr, depth, visit, maxdepth=99):
    if tr is None or depth > maxdepth:
        return
    go = deref(getattr(tr, "m_GameObject", None))
    if go is None:
        return
    name = getattr(go, "m_Name", "?")
    comps = [comp_label(c) for c in go_components(go)]
    size = ""
    sd = getattr(tr, "m_SizeDelta", None)
    if sd is not None:
        try:
            size = " %.0fx%.0f" % (sd.x, sd.y)
        except Exception:
            pass
    try:
        ap = tr.m_AnchoredPosition
        am = tr.m_AnchorMin
        ax = tr.m_AnchorMax
        pv = tr.m_Pivot
        size += "  pos=(%.1f,%.1f) anc=(%.2f,%.2f)-(%.2f,%.2f) piv=(%.2f,%.2f)" % (
            ap.x, ap.y, am.x, am.y, ax.x, ax.y, pv.x, pv.y)
    except Exception:
        pass
    visit(depth, name, size, comps)
    for ch in getattr(tr, "m_Children", []) or []:
        walk_tr(deref(ch), depth + 1, visit, maxdepth)


def all_objects(envs):
    for env in envs:
        for o in env.objects:
            yield o


def canvas_list(envs):
    out = []
    for o in all_objects(envs):
        if type(o).__name__ != "ObjectReader" or o.type.name != "Canvas":
            continue
        c = deref(o)
        if c is None:
            continue
        go = deref(c.m_GameObject)
        out.append((go, c))
    return out


def find_roots(envs, keyword):
    out = []
    for o in all_objects(envs):
        if o.type.name != "GameObject":
            continue
        g = deref(o)
        if g is None:
            continue
        name = getattr(g, "m_Name", "") or ""
        if keyword.lower() in name.lower():
            out.append(g)
    return out


def dump_tree(root_go, header):
    tr = transform_of(root_go)
    print("\n===== %s =====" % header)
    lines = []
    maxdepth = int(os.environ.get("UI_MAXDEPTH", "99"))
    walk_tr(tr, 0, lambda d, n, s, c: lines.append(
        "  " * d + n + s + ("   [" + ", ".join(c) + "]" if c else "")), maxdepth)
    print("nodes:", len(lines))
    lim = int(os.environ.get("UI_MAXLINES", "800"))
    for ln in lines[:lim]:
        print(ln)
    if len(lines) > lim:
        print("... (%d more)" % (len(lines) - lim))
    return lines


def save_sprite(sp):
    try:
        img = sp.image
    except Exception as e:
        print("!! image failed:", getattr(sp, "m_Name", "?"), e)
        return False
    if img is None:
        return False
    os.makedirs(OUT, exist_ok=True)
    safe = "".join(ch if ch.isalnum() or ch in "-_." else "_" for ch in sp.m_Name)
    p = os.path.join(OUT, safe + ".png")
    img.save(p)
    print("%-44s %4dx%-4d -> %s" % (sp.m_Name, img.width, img.height, p))
    return True


def cmd_allsprites(envs, keyword):
    os.makedirs(OUT, exist_ok=True)
    n = 0
    for o in all_objects(envs):
        if o.type.name != "Sprite":
            continue
        sp = deref(o)
        if sp is None:
            continue
        name = getattr(sp, "m_Name", "") or ""
        if keyword and keyword.lower() not in name.lower():
            continue
        if save_sprite(sp):
            n += 1
    print("dumped:", n, "->", OUT)


def cmd_roots(envs, keyword):
    """列出「没有父节点」的 GameObject（= prefab 根 / 场景根），带子节点数。"""
    rows = []
    for o in all_objects(envs):
        if o.type.name != "GameObject":
            continue
        g = deref(o)
        if g is None:
            continue
        tr = transform_of(g)
        if tr is None:
            continue
        if getattr(tr, "m_Father", None) is not None and getattr(tr.m_Father, "m_PathID", 0) != 0:
            continue
        name = getattr(g, "m_Name", "") or ""
        if keyword and keyword.lower() not in name.lower():
            continue
        kids = len(getattr(tr, "m_Children", []) or [])
        rows.append((name, kids, [comp_label(c) for c in go_components(g)]))
    rows.sort(key=lambda r: -r[1])
    for name, kids, comps in rows:
        print("%-40s kids=%-4d %s" % (name, kids, ",".join(comps)[:80]))
    print("total:", len(rows))


def main():
    cmd = sys.argv[1] if len(sys.argv) > 1 else "list"
    kw = sys.argv[2] if len(sys.argv) > 2 else ""
    envs = load_all()
    print("objects:", _n)

    if cmd == "list":
        for i, (go, c) in enumerate(canvas_list(envs)):
            print("[%d] %-28s order=%-6s" % (i, getattr(go, "m_Name", "?"), getattr(c, "m_SortingOrder", "?")))
    elif cmd == "canvastree":
        items = canvas_list(envs)
        idx = int(kw) if kw else None
        for i, (go, c) in enumerate(items):
            if idx is not None and i != idx:
                continue
            dump_tree(go, "[%d] %s order=%s" % (i, go.m_Name, c.m_SortingOrder))
    elif cmd == "tree":
        roots = find_roots(envs, kw)
        print("matches:", len(roots))
        for i, g in enumerate(roots[:8]):
            dump_tree(g, "%s (#%d)" % (g.m_Name, i))
    elif cmd == "roots":
        cmd_roots(envs, kw)
    elif cmd == "sprites":
        cmd_allsprites(envs, kw)
    else:
        print(__doc__)


if __name__ == "__main__":
    main()
