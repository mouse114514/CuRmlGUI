using System;
using System.Collections.Generic;
using System.Text;
using BepInEx.Logging;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace CuRmlGUI.UiSkin
{
    /// <summary>
    /// 开发期诊断：按 <c>F9</c> 把当前所有 Canvas 的 UI 层级写进 BepInEx 日志。
    ///
    /// <para>
    /// 为什么需要它：UnityPy 能读 <c>level1</c> 里的 RectTransform（尺寸/锚点），但
    /// <c>Image</c>/<c>TextMeshProUGUI</c>/<c>Button</c> 这些 MonoBehaviour 在没有 type tree 的
    /// 场景文件里读不出来（会报 "Expected to read N bytes"）。要「布局逐像素一致 + 图标只抠中心图形」，
    /// 就必须知道每个节点用的是哪张 sprite、写的什么字、按钮绑的哪个方法 —— 这些只能在运行时读。
    /// </para>
    /// <para>
    /// 输出格式（每条一行，方便 grep）：
    /// <code>
    /// [CuRmlGUI/UI] canvas=Canvas#0 | path=MainView/Status1 | on=1 | rect=x,y,w,h |
    ///     img=paper#(255,255,255,255)#Sliced | tmp="HP 100"#22#Center | btn=TryQuit
    /// </code>
    /// </para>
    /// </summary>
    public sealed class UiProbe : MonoBehaviour
    {
        public ManualLogSource Log;

        private const KeyCode DumpKey = KeyCode.F9;
        private const int MaxLines = 4000;

        private bool _held;

        private void Update()
        {
            bool down = Input.GetKey(DumpKey);
            if (!down) { _held = false; return; }
            if (_held) return;
            _held = true;
            try { Dump(); }
            catch (Exception e) { Log?.LogError("[CuRmlGUI/UI] dump failed: " + e); }
        }

        private void Dump()
        {
            if (Log == null) return;
            var sb = new StringBuilder();
            int lines = 0;

            Canvas[] canvases = FindObjectsOfType<Canvas>(true);
            Array.Sort(canvases, (a, b) => a.sortingOrder.CompareTo(b.sortingOrder));

            sb.Append("[CuRmlGUI/UI] ===== dump begin (screen=")
              .Append(Screen.width).Append('x').Append(Screen.height).Append(", canvases=")
              .Append(canvases.Length).Append(") =====");

            foreach (var c in canvases)
            {
                if (c == null) continue;
                AppendLine(sb, "canvas", c.name, c, "(root)", ref lines);
                var rt = c.transform as RectTransform;
                if (rt != null) Walk(rt, c, "", sb, ref lines);
            }

            sb.Append("\n[CuRmlGUI/UI] ===== dump end (").Append(lines).Append(" nodes) =====");
            Log.LogInfo(sb.ToString());
        }

        private void Walk(RectTransform rt, Canvas canvas, string prefix, StringBuilder sb, ref int lines)
        {
            if (rt == null) return;
            if (lines > MaxLines) return;

            string name = rt.name;
            string path = string.IsNullOrEmpty(prefix) ? name : prefix + "/" + name;
            AppendLine(sb, canvas.name, path, rt, null, ref lines);

            int n = rt.childCount;
            for (int i = 0; i < n; i++)
            {
                var ch = rt.GetChild(i) as RectTransform;
                if (ch != null) Walk(ch, canvas, path, sb, ref lines);
            }
        }

        private void AppendLine(StringBuilder sb, string canvasName, string path, Component comp, string note, ref int lines)
        {
            var rt = comp as RectTransform ?? comp.GetComponent<RectTransform>();
            if (rt == null) return;
            lines++;

            var corners = new Vector3[4];
            rt.GetWorldCorners(corners);
            Vector2 bl = RectTransformUtility.WorldToScreenPoint(null, corners[0]);
            Vector2 tr = RectTransformUtility.WorldToScreenPoint(null, corners[2]);
            var rect = new Rect(bl.x, Screen.height - tr.y, Mathf.Abs(tr.x - bl.x), Mathf.Abs(tr.y - bl.y));

            sb.Append("\n[CuRmlGUI/UI] canvas=").Append(canvasName)
              .Append(" | path=").Append(path)
              .Append(" | on=").Append(rt.gameObject.activeInHierarchy ? 1 : 0)
              .Append(" | rect=").Append(rect.x.ToString("0.0")).Append(',')
              .Append(rect.y.ToString("0.0")).Append(',')
              .Append(rect.width.ToString("0.0")).Append('x')
              .Append(rect.height.ToString("0.0"))
              .Append(" | ap=(").Append(rt.anchoredPosition.x.ToString("0.0")).Append(',')
              .Append(rt.anchoredPosition.y.ToString("0.0")).Append(") sd=(")
              .Append(rt.sizeDelta.x.ToString("0.0")).Append('x')
              .Append(rt.sizeDelta.y.ToString("0.0")).Append(")");

            try
            {
                var img = comp.GetComponent<Image>();
                if (img != null && img.sprite != null)
                {
                    Color c = img.color;
                    sb.Append(" | img=").Append(img.sprite.name)
                      .Append("#(").Append(Mathf.RoundToInt(c.r * 255)).Append(',')
                      .Append(Mathf.RoundToInt(c.g * 255)).Append(',')
                      .Append(Mathf.RoundToInt(c.b * 255)).Append(',')
                      .Append(Mathf.RoundToInt(c.a * 255)).Append(")#").Append(img.type);
                }
                else if (img != null)
                {
                    Color c = img.color;
                    sb.Append(" | img=<none>#(").Append(Mathf.RoundToInt(c.r * 255)).Append(',')
                      .Append(Mathf.RoundToInt(c.g * 255)).Append(',')
                      .Append(Mathf.RoundToInt(c.b * 255)).Append(',')
                      .Append(Mathf.RoundToInt(c.a * 255)).Append(')');
                }

                var tmp = comp.GetComponent<TMP_Text>();
                if (tmp != null && !string.IsNullOrEmpty(tmp.text))
                {
                    string t = tmp.text.Replace("\n", "\\n");
                    if (t.Length > 80) t = t.Substring(0, 80) + "…";
                    Color c = tmp.color;
                    sb.Append(" | tmp=\"").Append(t)
                      .Append("\"#").Append(Mathf.RoundToInt(tmp.fontSize))
                      .Append("#").Append(tmp.alignment)
                      .Append("#(").Append(Mathf.RoundToInt(c.r * 255)).Append(',')
                      .Append(Mathf.RoundToInt(c.g * 255)).Append(',')
                      .Append(Mathf.RoundToInt(c.b * 255)).Append(')');
                }

                var btn = comp.GetComponent<Button>();
                if (btn != null)
                {
                    sb.Append(" | btn=");
                    int cnt = btn.onClick.GetPersistentEventCount();
                    for (int i = 0; i < cnt && i < 6; i++)
                    {
                        if (i > 0) sb.Append(';');
                        sb.Append(btn.onClick.GetPersistentMethodName(i));
                    }
                    if (cnt == 0) sb.Append("<dynamic>");
                    sb.Append(" interactable=").Append(btn.interactable ? 1 : 0);
                }

                var slider = comp.GetComponent<Slider>();
                if (slider != null) sb.Append(" | slider=").Append(slider.value.ToString("0.###"));

                var group = comp.GetComponent<CanvasGroup>();
                if (group != null) sb.Append(" | cg=").Append(group.alpha.ToString("0.##"));

                var sr = comp.GetComponent<SpriteRenderer>();
                if (sr != null && sr.sprite != null) sb.Append(" | sr=").Append(sr.sprite.name);
            }
            catch (Exception e)
            {
                sb.Append(" | err=").Append(e.GetType().Name);
            }

            if (!string.IsNullOrEmpty(note)) sb.Append(" | ").Append(note);
        }
    }
}
