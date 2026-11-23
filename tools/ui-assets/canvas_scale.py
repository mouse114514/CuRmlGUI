r"""打印 Canvas 的本地缩放 + CanvasScaler 参数，用来确认「uiScale 到底是多少」。

uiScale = mainCanvas.transform.localScale.y，而 CanvasScaler 会每帧改写它，
所以 Prefab 里读到的就是参考分辨率下的基准值。

用法: py tools/ui-assets/canvas_scale.py <level> [canvasName]
"""
import sys
import UnityPy

LEVEL = sys.argv[1]
CANVAS = sys.argv[2] if len(sys.argv) > 2 else "Canvas"
GAME = r"C:\Program Files (x86)\Steam\steamapps\common\Casualties Unknown\CasualtiesUnknown_Data"

env = UnityPy.load(GAME + "/" + LEVEL)
found = 0
for obj in env.objects:
    if obj.type.name != "GameObject":
        continue
    go = obj.read()
    if getattr(go, "m_Name", None) != CANVAS:
        continue
    found += 1
    comp = {}
    for c in go.m_Component:
        raw = c.component
        try:
            d = raw.object if hasattr(raw, "object") else raw.read()
        except Exception as e:  # 类型树被剥的组件读不出
            d = "<unreadable: %s>" % e
        name = type(d).__name__ if not isinstance(d, str) else "Component"
        comp[name] = d

    print("=== %s (第 %d 个) ===" % (CANVAS, found))
    for name, d in comp.items():
        if isinstance(d, str):
            print("  %-16s %s" % (name, d))
            continue
        if name == "RectTransform":
            print("  %-16s localScale=%s sizeDelta=%s anchors=(%s,%s)"
                  % (name, d.m_LocalScale, d.m_SizeDelta, d.m_AnchorMin, d.m_AnchorMax))
        elif name == "Canvas":
            print("  %-16s renderMode=%s pixelPerfect=%s" % (name, d.m_RenderMode, d.m_PixelPerfect))
        elif name == "CanvasScaler":
            print("  %-16s uiScaleMode=%s refRes=%s matchWH=%s refDPI=%s"
                  % (name, d.m_UiScaleMode, d.m_ReferenceResolution, d.m_MatchWidthOrHeight, d.m_ReferencePixelsPerUnit))
        else:
            print("  %-16s %s" % (name, type(d).__name__))
    if found >= 3:
        break
if not found:
    print("没有找到名为 %s 的 GameObject" % CANVAS)