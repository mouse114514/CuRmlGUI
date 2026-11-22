"""列出 resources.assets 里所有 Font 对象的候选字段与内嵌字节数。
用法: py tools/ui-assets/font_probe.py
"""
import os

import UnityPy

GAME = r"C:\Program Files (x86)\Steam\steamapps\common\Casualties Unknown\CasualtiesUnknown_Data"
path = os.path.join(GAME, "resources.assets")
env = UnityPy.load(path)

for o in env.objects:
    if o.type.name != "Font":
        continue
    try:
        d = o.read()
    except Exception as e:
        print("read fail", e)
        continue
    name = getattr(d, "m_Name", "?")
    keys = dir(d)
    interesting = [k for k in keys if any(s in k.lower() for s in ("font", "data", "name"))]
    print("\n[%s] path_id=%d size=%s fontNames=%s" % (
        name, o.path_id, getattr(d, "m_FontSize", "?"), getattr(d, "m_FontNames", None)))
    for k in interesting:
        try:
            v = getattr(d, k, None)
        except Exception:
            continue
        n = len(v) if hasattr(v, "__len__") else "?"
        print("   %-28s = %s" % (k, n if isinstance(n, int) and n != "?" else v))