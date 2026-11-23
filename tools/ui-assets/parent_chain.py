r"""打印指定 GO 在场景中的完整父链，用于确认它在 Canvas 下挂在哪一层。

用法: py tools/ui-assets/parent_chain.py <level> <name> [<name2> ...]
"""
import sys
import UnityPy

LEVEL = sys.argv[1]
WANT = set(sys.argv[2:])
GAME = r"C:\Program Files (x86)\Steam\steamapps\common\Casualties Unknown\CasualtiesUnknown_Data"


def _is_null_pptr(x):
    """PPtr 指向空（m_PathID == 0）时不能 read，否则抛异常。"""
    pid = getattr(x, "path_id", None)
    return pid is None or pid == 0


def as_transform(x):
    """属性可能是已读对象，也可能是 PPtr（外部对象读取器）。"""
    if x is None:
        return None
    if hasattr(x, "m_Father"):
        return x
    if _is_null_pptr(x):
        return None
    return x.read()


def as_gameobject(x):
    if x is None:
        return None
    if hasattr(x, "m_Name"):
        return x
    if _is_null_pptr(x):
        return None
    return x.read()


def go_name(t):
    go = as_gameobject(getattr(t, "m_GameObject", None))
    return getattr(go, "m_Name", None) if go is not None else None


env = UnityPy.load(GAME + "/" + LEVEL)
hits = set()
for obj in env.objects:
    if obj.type.name not in ("Transform", "RectTransform"):
        continue
    t = obj.read()
    if go_name(t) not in WANT:
        continue
    chain = []
    p = as_transform(t.m_Father)
    while p is not None and len(chain) < 40:
        n = go_name(p)
        if n is None:
            break
        chain.append(n)
        p = as_transform(p.m_Father)
    key = (go_name(t),) + tuple(reversed(chain))
    if key in hits:
        continue
    hits.add(key)
    print("%s  <=  %s" % (go_name(t), " >> ".join(reversed(chain))))