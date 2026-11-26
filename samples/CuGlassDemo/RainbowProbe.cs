using System;
using System.IO;
using BepInEx.Logging;
using CuRmlGUI;
using UnityEngine;

namespace CuGlassDemo
{
    /// <summary>
    /// <b>着色器加载验证探针</b>：始终在屏幕中央画一个<b>彩虹三角形</b>（顶点色红/绿/蓝渐变），
    /// 用<b>Unity 预编译的 AssetBundle shader</b>（<c>CuRmlGUI/RainbowTriangle</c>）渲染，
    /// 并始终显示加载状态文字 —— 用来验证「游戏里能不能加载并渲染自编译 shader」
    /// （游戏运行时 <c>Shader.CreateShader</c> 不可用，只能预编译）。
    ///
    /// <para><b>不绑任何触发键</b>：始终显示，方便截图确认。启动即加载，状态写在屏幕左上角
    /// （LOADED / NOT FOUND / FAILED + 原因），并用 BepInEx Logger 落日志（BepInEx 不捕获
    /// Unity 的 <c>Debug.LogWarning</c>，所以这里必须用 <c>ManualLogSource</c>）。</para>
    ///
    /// <para>验证完删除本探针（含 shader 与 <see cref="RainbowProbe"/>）。</para>
    /// </summary>
    internal sealed class RainbowProbe : MonoBehaviour
    {
        private ManualLogSource _log;
        private Material _mat;
        private string _status = "shader loading...";

        public void Init(ManualLogSource log) => _log = log;

        private void Start()
        {
            try
            {
                // bundle 随 CuRmlGUI 插件部署（plugins/CuRmlGUI/assets/shaders/curaglglass）。
                string dir = Path.GetDirectoryName(typeof(WebGuiView).Assembly.Location);
                if (string.IsNullOrEmpty(dir))
                {
                    _status = "shader FAILED: CuRmlGUI assembly location empty";
                    _log?.LogWarning("[RainbowProbe] " + _status);
                    return;
                }

                string bundlePath = Path.Combine(dir, "assets", "shaders", "curaglglass");
                if (!File.Exists(bundlePath))
                {
                    _status = "shader FAILED: bundle not found at " + bundlePath;
                    _log?.LogWarning("[RainbowProbe] " + _status);
                    return;
                }

                var bundle = AssetBundle.LoadFromFile(bundlePath);
                if (bundle == null)
                {
                    _status = "shader FAILED: AssetBundle.LoadFromFile returned null";
                    _log?.LogWarning("[RainbowProbe] " + _status);
                    return;
                }

                // AssetBundle 按「资产路径」索引资产，不按 shader 内部名：文件在
                // Assets/CuRmlGUI/Shaders/RainbowTriangle.shader → 资产名 CuRmlGUI/Shaders/RainbowTriangle。
                string shaderName = "CuRmlGUI/Shaders/RainbowTriangle";
                var shader = bundle.LoadAsset<Shader>(shaderName);
                if (shader == null)
                {
                    // 回退：枚举实际资产名，按文件名匹配；并把实际资产名写日志便于排查。
                    string[] names = bundle.GetAllAssetNames();
                    _log?.LogInfo("[RainbowProbe] bundle asset names: " + string.Join(", ", names));
                    foreach (string n in names)
                    {
                        if (n.EndsWith("RainbowTriangle.shader") || n.EndsWith("/RainbowTriangle"))
                        {
                            shaderName = n;
                            shader = bundle.LoadAsset<Shader>(n);
                            break;
                        }
                    }
                    if (shader == null)
                    {
                        _status = "shader FAILED: " + shaderName + " not in bundle (names=" +
                                  string.Join(", ", names) + ")";
                        _log?.LogWarning("[RainbowProbe] " + _status);
                        return;
                    }
                }

                _mat = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
                _status = "shader LOADED: " + shader.name + " (asset=" + shaderName + ")";
                _log?.LogInfo("[RainbowProbe] " + _status);
            }
            catch (Exception e)
            {
                _status = "shader FAILED: " + e.Message;
                _log?.LogWarning("[RainbowProbe] " + e);
            }
        }

        private void OnGUI()
        {
            // 状态文字：始终显示（屏幕左上角），截图直接可见。
            GUI.Label(new Rect(20f, 20f, 1000f, 40f), _status);

            if (_mat == null) return;
            if (Event.current.type != EventType.Repaint) return;

            // 屏幕中央彩虹三角形：三个顶点红 / 绿 / 蓝，shader 顶点色插值成彩虹渐变。
            _mat.SetPass(0);
            GL.PushMatrix();
            GL.LoadPixelMatrix(0f, Screen.width, Screen.height, 0f);
            GL.Begin(GL.TRIANGLES);
            float cx = Screen.width * 0.5f, cy = Screen.height * 0.5f;
            GL.Color(new Color(1f, 0f, 0f, 1f)); GL.Vertex3(cx, cy - 140f, 0f);        // 红（上）
            GL.Color(new Color(0f, 1f, 0f, 1f)); GL.Vertex3(cx + 160f, cy + 100f, 0f); // 绿（右下）
            GL.Color(new Color(0f, 0f, 1f, 1f)); GL.Vertex3(cx - 160f, cy + 100f, 0f); // 蓝（左下）
            GL.End();
            GL.PopMatrix();
        }
    }
}
