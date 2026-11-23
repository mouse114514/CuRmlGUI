using System;
using System.IO;
using BepInEx;
using BepInEx.Logging;
using CuRmlGUI;
using UnityEngine;

namespace CuGlassCheck
{
    /// <summary>
    /// 磨砂玻璃验证模组：**只用 CuRmlGUI 的公开 API**，逻辑压到最少。
    ///
    /// 用途：判断「磨砂失效」是库的问题还是某个模组用法的问题。
    ///   - 按 <b>F2</b> 显示/隐藏；
    ///   - 屏幕正中一块 640×360 的圆角玻璃，背后是游戏画面（世界应该透出来且被模糊）；
    ///   - 每 2 秒在日志打一行 RT 亮度诊断（screen / glass），全 0 就是抓到了黑图。
    ///
    /// 用法：把这个 DLL 丢进 BepInEx\plugins\ 即可（依赖已装的 CuRmlGUI）。
    /// </summary>
    [BepInPlugin(Guid, "CuGlassCheck", "1.0.0")]
    public sealed class GlassCheckPlugin : BaseUnityPlugin
    {
        public const string Guid = "com.cu.glasscheck";

        private GlassOverlay _overlay;

        private void Awake()
        {
            // 不进场景的新 GameObject 会被首个场景加载销毁：挂在插件自己的对象上。
            _overlay = gameObject.AddComponent<GlassOverlay>();
            _overlay.Init(Logger);
            Logger.LogInfo("CuGlassCheck ready: press F2 to toggle the glass card.");
        }
    }

    internal sealed class GlassOverlay : MonoBehaviour
    {
        private const KeyCode ToggleKey = KeyCode.F2;

        private ManualLogSource _log;
        private WebGuiView _view;
        private bool _visible;
        private bool _failed;
        private int _w, _h;
        private float _nextLog;
        private string _family = "Liberation Sans";

        public void Init(ManualLogSource log) => _log = log;

        private void Update()
        {
            if (_failed) return;

            if (Input.GetKeyDown(ToggleKey)) SetVisible(!_visible);
            if (!_visible || _view == null) return;

            int w = Mathf.Max(1, Screen.width), h = Mathf.Max(1, Screen.height);
            if (w != _w || h != _h)
            {
                _w = w;
                _h = h;
                _view.SetSize(w, h, 1f);
                if (_view.GpuGlass != null) _view.GpuGlass.MarkSourceDirty();
            }

            try { _view.Update(); }
            catch (Exception e) { _failed = true; _log?.LogError("update failed: " + e); return; }

            if (Time.time >= _nextLog)
            {
                _nextLog = Time.time + 2f;
                var g = _view.GpuGlass;
                _log?.LogInfo("[CuGlassCheck] " + (g != null ? g.DescribeSource() : "glass=null"));
            }
        }

        private void OnGUI()
        {
            if (_failed || _view == null || !_visible) return;
            // 库的标准呈现：alpha=0 合帧 → 抓屏 → 画玻璃网格 → 画 UI。
            _view.PresentOnGui();
        }

        private void SetVisible(bool visible)
        {
            _visible = visible;
            if (visible)
            {
                try { EnsureView(); }
                catch (Exception e)
                {
                    _failed = true;
                    _log?.LogError("init failed: " + e);
                    return;
                }
                if (_view.GpuGlass != null)
                {
                    _view.GpuGlass.Visible = true;
                    _view.GpuGlass.MarkSourceDirty();
                }
                _log?.LogInfo("[CuGlassCheck] shown");
            }
            else if (_view?.GpuGlass != null)
            {
                _view.GpuGlass.Visible = false;
                _log?.LogInfo("[CuGlassCheck] hidden");
            }
        }

        private void EnsureView()
        {
            if (_view != null) return;

            _w = Mathf.Max(1, Screen.width);
            _h = Mathf.Max(1, Screen.height);
            _view = new WebGuiView(_w, _h, 1f);

            string dir = Path.GetDirectoryName(typeof(GlassCheckPlugin).Assembly.Location);
            // 字体复用 CuRmlGUI 发布包里那份，避免本模组自带资源。
            string baseDir = @"C:\Program Files (x86)\Steam\steamapps\common\Casualties Unknown\BepInEx\plugins\CuRmlGUI";
            string latin = Path.Combine(baseDir, "assets", "fonts", "curmlgui-latin.ttf");
            if (File.Exists(latin) && _view.LoadFont(latin)) _family = "Liberation Sans";

            if (!_view.LoadDocument(Rml, Css.Replace("__FAMILY__", _family)))
            {
                _log?.LogError("[CuGlassCheck] document failed to load");
                return;
            }

            // 公开 API：一块玻璃。
            var glass = _view.EnableGpuGlass(new[] { "card" });
            glass.CornerRadius = 32;
            glass.BlurStepPixels = 2f;
            glass.RefractionPixels = 8f;
            glass.MarkSourceDirty();
            _log?.LogInfo("[CuGlassCheck] view ready " + _w + "x" + _h);
        }

        private const string Rml = @"
<rml>
<head></head>
<body>
  <div id=""card"">
    <div id=""title"">FROSTED GLASS / BLURRED BACKDROP</div>
    <div id=""hint"">If the world behind this card is visible but blurry, the library works.</div>
  </div>
</body>
</rml>";

        private const string Css = @"
body { width: 100%; height: 100%; font-family: __FAMILY__; color: #ffffff; pointer-events: none; }
#card { position: absolute; left: 50%; top: 50%; width: 640px; height: 360px;
  margin-left: -320px; margin-top: -180px; border-radius: 32px;
  background-color: rgba(255,255,255,0.02);
  border-width: 1px; border-color: rgba(255,255,255,0.26);
  decorator: linear-gradient(180deg, rgba(255,255,255,0.14) 0%, rgba(255,255,255,0.03) 14%, rgba(255,255,255,0.00) 32%);
  box-shadow: inset 2px 2px 1px -1px rgba(255,255,255,0.70),
              inset -1px -1px 1px -1px rgba(255,255,255,0.35),
              0 24px 48px rgba(0,0,0,0.35); }
#title { position: absolute; left: 0; top: 24px; width: 100%; text-align: center; font-size: 20px; }
#hint  { position: absolute; left: 0; top: 56px; width: 100%; text-align: center; font-size: 14px;
         color: rgba(255,255,255,0.7); }
";
    }
}
