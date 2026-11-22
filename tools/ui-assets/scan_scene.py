"""
离线扒 UI：不依赖 type tree，直接读 MonoBehaviour 的**原始字节**。

背景：这个游戏把 MonoBehaviour 的 type tree 剥了，UnityPy 的 `read_typetree()` 只能读出
32 字节头（`Expected to read N bytes, but only read 32 bytes`）。但原始字节本身是完整的：
  * `Image.m_Sprite` / `m_Material` 是 PPtr（fileID:int32 + pathID:int64），可以按 4 字节对齐扫出来；
  * Unity 字符串是 int32 长度 + UTF-8 字节，也能扫出来 ——
    这正好给出 `UILocalizer` 的本地化 key、`Button.onClick` 的方法名、TMP 的默认文本。

用法：
    py tools/ui-assets/scan_scene.py <Canvas/GameObject 名字关键字> [文件名]
    py tools/ui-assets/scan_scene.py MainView level1
    py tools/ui-assets/scan_scene.py "" level0          # 空关键字 = 整个 Canvas 根
"""
import os
import struct
import sys

import UnityPy

GAME = r"C:\Program Files (x86)\Steam\steamapps\common\Casualties Unknown\CasualtiesUnknown_Data"
FILES = ["level1", "level0", "resources.assets", "sharedassets0.assets", "sharedassets1.assets",
         "globalgamemanagers.assets"]

_envs = {}
_by_file = {}       # basename -> {path_id: ObjectReader}
_by_id_any = {}     # path_id -> ObjectReader（跨文件兜底）


def load():
    for name in FILES:
        p = os.path.join(GAME, name)
        if not os.path.exists(p):
            continue
        env = UnityPy.load(p)
        _envs[name] = env
        _by_file[name] = {o.path_id: o for o in env.objects}
        for o in env.objects:
            _by_id_any.setdefault(o.path_id, o)


def deref(ptr):
    if ptr is None or getattr(ptr, "m_PathID", 0) == 0:
        return None
    try:
        return ptr.read()
    except Exception:
        return None


def reader_of(ptr):
    """PPtr -> 原始 ObjectReader（不解析）。"""
    try:
        f = ptr.assets_file
        name = os.path.basename(getattr(f, "name", "") or "")
        d = _by_file.get(name)
        if d and ptr.m_PathID in d:
            return d[ptr.m_PathID]
    except Exception:
        pass
    return _by_id_any.get(getattr(ptr, "m_PathID", 0))


def externals_table(env):
    out = {}
    try:
        for i, ext in enumerate(env.file.externals):
            out[i + 1] = os.path.basename(str(getattr(ext, "path", "") or "").replace("\\", "/"))
    except Exception:
        pass
    return out


def resolve_pptr(file_name, ext, raw, off):
    fid = struct.unpack_from("<i", raw, off)[0]
    pid = struct.unpack_from("<q", raw, off + 4)[0]
    if pid == 0:
        return None
    target_file = file_name if fid == 0 else ext.get(fid)
    if not target_file:
        return None
    return _by_file.get(target_file, {}).get(pid)


def scan_strings(raw):
    out = []
    for off in range(0, max(0, len(raw) - 4), 4):
        n = struct.unpack_from("<i", raw, off)[0]
        if n <= 0 or n > 48 or off + 4 + n > len(raw):
            continue
        b = raw[off + 4: off + 4 + n]
        try:
            s = b.decode("utf-8")
        except Exception:
            continue
        if not s or not s.isprintable():
            continue
        # 至少一半是字母/空格，排除二进制垃圾
        letters = sum(ch.isalnum() or ch in " _-.:'" for ch in s)
        if letters < max(2, len(s) * 0.6):
            continue
        if s not in out:
            out.append(s)
    return out


def scan_sprites(file_name, ext, raw):
    out = []
    for off in range(0, max(0, len(raw) - 12), 4):
        o = resolve_pptr(file_name, ext, raw, off)
        if o is not None and o.type.name == "Sprite":
            sp = deref(o)
            name = getattr(sp, "m_Name", "?") if sp is not None else "?"
            if name not in out:
                out.append(name)
    return out


def walk(tr, file_name, ext, path, depth, maxdepth):
    if tr is None or depth > maxdepth:
        return
    go = deref(getattr(tr, "m_GameObject", None))
    if go is None:
        return
    name = getattr(go, "m_Name", "?")
    p = name if not path else path + "/" + name

    sprites, strings = [], []
    for pair in getattr(go, "m_Component", []) or []:
        ptr = getattr(pair, "component", None) or getattr(pair, "second", None)
        r = reader_of(ptr)
        if r is None or r.type.name != "MonoBehaviour":
            continue
        try:
            raw = r.get_raw_data()
        except Exception:
            continue
        for s in scan_sprites(file_name, ext, raw):
            if s not in sprites:
                sprites.append(s)
        for s in scan_strings(raw):
            if s not in strings:
                strings.append(s)

    sd = getattr(tr, "m_SizeDelta", None)
    ap = getattr(tr, "m_AnchoredPosition", None)
    size = ""
    if sd is not None and ap is not None:
        size = "  %.0fx%.0f @(%.1f,%.1f)" % (sd.x, sd.y, ap.x, ap.y)
    extra = ""
    if sprites:
        extra += "  sprite=" + ",".join(sprites)
    if strings:
        extra += "  str=" + ",".join(strings)
    print("  " * depth + p + size + extra)

    for ch in getattr(tr, "m_Children", []) or []:
        walk(deref(ch), file_name, ext, p, depth + 1, maxdepth)


def find_go(name):
    for fname, objs in _by_file.items():
        for o in objs.values():
            if o.type.name != "GameObject":
                continue
            g = deref(o)
            if g is None:
                continue
            if (g.m_Name or "") == name:
                yield fname, g


def main():
    load()
    keyword = sys.argv[1] if len(sys.argv) > 1 else ""
    only = sys.argv[2] if len(sys.argv) > 2 else None
    maxdepth = int(os.environ.get("UI_MAXDEPTH", "99"))

    if not keyword:
        # 只打印 Canvas 根
        for fname, env in _envs.items():
            if only and fname != only:
                continue
            ext = externals_table(env)
            for o in env.objects:
                if o.type.name != "Canvas":
                    continue
                c = deref(o)
                go = deref(getattr(c, "m_GameObject", None))
                tr = None
                for pair in getattr(go, "m_Component", []) or []:
                    p = getattr(pair, "component", None)
                    d = deref(p)
                    if type(d).__name__ in ("Transform", "RectTransform"):
                        tr = d
                        break
                print("\n===== %s / %s =====" % (fname, go.m_Name))
                walk(tr, fname, ext, "", 0, maxdepth)
        return

    for fname, g in find_go(keyword):
        if only and fname != only:
            continue
        ext = externals_table(_envs[fname])
        tr = None
        for pair in getattr(g, "m_Component", []) or []:
            d = deref(getattr(pair, "component", None))
            if type(d).__name__ in ("Transform", "RectTransform"):
                tr = d
                break
        print("\n===== %s / %s =====" % (fname, g.m_Name))
        walk(tr, fname, ext, "", 0, maxdepth)


if __name__ == "__main__":
    main()
