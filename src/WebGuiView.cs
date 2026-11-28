using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using CuRmlGUI.Native;
using CuRmlGUI.Render;
using SkiaSharp;
using UnityEngine;

namespace CuRmlGUI
{
    /// <summary>
    /// 一个 RmlUi 上下文（= 一个 UI 视图）的托管封装。
    ///
    /// 典型生命周期：
    ///   var view = new WebGuiView(1280, 720);   // 创建上下文 + 离屏位图
    ///   view.LoadFont(pathToTtf);               // 加载字体（含 CJK）
    ///   view.LoadDocument(rml, rcss);           // 载入文档
    ///   view.EnableGpuGlass(new[] { "card-a", "card-b" }); // 可选：GPU 玻璃（磨砂/液态）
    ///   每帧: view.Update();                    // 有变化才重绘并上传纹理（并驱动玻璃合成）
    ///   呈现: view.PresentOnGui();              // 在 OnGUI 里画（含玻璃合成）
    ///
    /// 线程：所有方法必须在主线程调用（RmlUi 非线程安全，纹理上传也只能主线程）。
    /// </summary>
    public sealed class WebGuiView : IDisposable, IGlassRectSource
    {
        private IntPtr _ctx;
        private readonly SkiaCompositor _compositor;
        private Texture2D _texture;
        private byte[] _uploadBuffer;
        private float _dpiScale = 1f;
        private bool _disposed;

        // GPU 玻璃层（磨砂 / 液态两种材质）。null = 未启用。
        private GpuGlassLayer _glass;

        // 按需渲染：还要在接下来多少帧重绘。
        // RmlUi 6.3 的 Context::Update() 无条件返回 true（不再报告脏状态），
        // 因此脏状态由本类自行维护：输入、文档变更、backdrop 更新、动画计时器。
        private int _renderLinger;

        // 动画驱动的重绘限速：连续动画（旋转/脉冲/波形）会让 wg_update_delay 恒为 0，
        // 若每帧都全量重绘（Skia 合成 + 8MB 纹理上传），会明显拖低帧率。默认上限 30fps，
        // 既保持动画流畅，又把重绘成本减半；输入/文档/backdrop 触发的立即重绘不受此限速影响。
        // 这是给**模组开发者**的代码级 API（在自己的代码里设 view.MaxRenderFps = ...），
        // 不是 BepInEx 配置项——配置项是面向最终用户的，开发者无法更改用户机器上的配置。
        private float _lastRenderTime = -1f;

        /// <summary>
        /// 连续动画/输入驱动的最大重绘帧率（fps）。默认 20。
        /// 设为 0 或负值表示不限速（每帧重绘，CPU 占用更高）；正数则限制为对应帧率。
        /// 注意：它同时约束「输入/hover」触发的重绘（这些重绘每次成本 10~20ms，
        /// 不限制的话鼠标划过 UI 就会逼着每帧全量重绘，把游戏帧率拖下去）。
        /// 供模组开发者在代码中按需调整。
        /// </summary>
        public float MaxRenderFps { get; set; } = 20f;

        // 上一次转发的鼠标位置（去重，避免调用方每帧转发导致每帧重绘）。
        private float _lastMouseX = float.NaN, _lastMouseY = float.NaN;

        // 委托必须作为字段长期持有：否则 GC 回收后原生层持有的是悬空函数指针。
        private readonly NativeMethods.DrawGeometryFn _drawFn;
        private readonly NativeMethods.CreateTextureFn _createTexFn;
        private readonly NativeMethods.DestroyTextureFn _destroyTexFn;
        private readonly NativeMethods.GenerateTextureFn _genTexFn;
        private readonly NativeMethods.SetScissorFn _scissorFn;
        private readonly NativeMethods.EventFn _eventFn;
        private readonly NativeMethods.CompileFilterFn _compileFilterFn;
        private readonly NativeMethods.ReleaseFilterFn _releaseFilterFn;
        private readonly NativeMethods.PushLayerFn _pushLayerFn;
        private readonly NativeMethods.PopLayerFn _popLayerFn;
        private readonly NativeMethods.CompositeLayersFn _compositeLayersFn;
        private readonly NativeMethods.SaveLayerAsMaskImageFn _saveMaskFn;
        private readonly NativeMethods.SaveLayerAsTextureFn _saveTextureFn;
        private readonly NativeMethods.ReleaseGeometryFn _releaseGeometryFn;
        private readonly NativeMethods.EnableClipMaskFn _enableClipMaskFn;
        private readonly NativeMethods.RenderToClipMaskFn _renderToClipMaskFn;
        private readonly NativeMethods.SetTransformFn _setTransformFn;
        private readonly NativeMethods.LoadTextureFn _loadTextureFn;
        private readonly NativeMethods.CompileShaderFn _compileShaderFn;
        private readonly NativeMethods.RenderShaderFn _renderShaderFn;
        private readonly NativeMethods.ReleaseShaderFn _releaseShaderFn;

        /// <summary>内存注册的纹理（不读文件、不解码），键为 CSS 里引用的源名。</summary>
        private sealed class RegisteredTexture
        {
            public ulong Handle;
            public int Width;
            public int Height;
        }

        private readonly Dictionary<string, RegisteredTexture> _registeredTextures =
            new Dictionary<string, RegisteredTexture>();
        private int _nextRegisteredTextureId = 3000000;

        /// <summary>元素事件（点击/悬停/焦点/change 等）。参数：(eventType, elementId)。</summary>
        public event Action<string, string> ElementEvent;

        public float DpiScale => _dpiScale > 0f ? _dpiScale : 1f;

        public int Width => _compositor.Width;
        public int Height => _compositor.Height;

        /// <summary>可供呈现层绘制的纹理；无变化时内容保持不变。</summary>
        public Texture2D Texture => _texture;

        /// <summary>
        /// 诊断：把当前视图纹理与 GPU 玻璃层（抓屏源 / 折射结果）导出成 PNG，并返回一行
        /// 玻璃矩形描述。用于「合成按钮铺满整屏」这类只在真机出现的渲染问题 ——
        /// 几何诊断（元素盒/玻璃 rect）都正常时，靠这张图看出到底是哪一层在铺。
        /// <paramref name="prefix"/> 非空时作为文件名前缀（供连拍帧不互相覆盖）。
        /// </summary>
        public string DumpDiagnostics(string dir, string prefix = "")
        {
            try
            {
                System.IO.Directory.CreateDirectory(dir);
                string view = System.IO.Path.Combine(dir, prefix + "view.png");
                if (_texture != null)
                {
                    try
                    {
                        var rt = RenderTexture.GetTemporary(_texture.width, _texture.height);
                        var prev = RenderTexture.active;
                        RenderTexture.active = rt;
                        Graphics.Blit(_texture, rt);
                        var tex = new Texture2D(_texture.width, _texture.height, TextureFormat.RGBA32, false);
                        tex.ReadPixels(new Rect(0, 0, _texture.width, _texture.height), 0, 0);
                        tex.Apply();
                        System.IO.File.WriteAllBytes(view, tex.EncodeToPNG());
                        RenderTexture.active = prev;
                        UnityEngine.Object.Destroy(tex);
                        RenderTexture.ReleaseTemporary(rt);
                    }
                    catch (Exception e) { Debug.LogWarning("[CuRmlGUI] DumpDiagnostics view: " + e.Message); }
                }
                if (_glass != null) _glass.DumpSource(System.IO.Path.Combine(dir, prefix + "glass"));
                return _glass != null ? _glass.DescribeRects() : "glass=null";
            }
            catch (Exception e)
            {
                Debug.LogWarning("[CuRmlGUI] DumpDiagnostics: " + e.Message);
                return "dump failed: " + e.Message;
            }
        }

        /// <summary>
        /// 上一帧合成结果的像素指针（RGBA8888，**bottom-up** 行序）。
        /// 供调用方读取自己绘制的区域（alpha 蒙版）——例如把「自己画的 UI」从抓屏里排除。
        /// </summary>
        public IntPtr Pixels => _compositor.Pixels;

        /// <summary>像素缓冲字节数（<c>Width * Height * 4</c>）。</summary>
        public int ByteSize => _compositor.ByteSize;

        /// <summary>取一份渲染分项耗时统计（诊断用），读取后清零。</summary>
        public string TakeRenderStats() => _compositor.TakeStats();

        public bool IsValid => !_disposed && _ctx != IntPtr.Zero;

        /// <summary>
        /// 创建视图。
        /// </summary>
        /// <param name="width">逻辑宽度（像素）。</param>
        /// <param name="height">逻辑高度（像素）。</param>
        /// <param name="dpiScale">dp→px 比例。高分屏可传 1.5/2；1 表示 1dp == 1px。</param>
        public WebGuiView(int width, int height, float dpiScale = 1f)
        {
            NativeLoader.EnsureLoaded();

            // flipY: RmlUi/Skia 都是左上原点、top-down 输出；Unity 纹理行序为 bottom-up。
            _compositor = new SkiaCompositor(width, height, flipY: true);

            _drawFn = OnDrawGeometry;
            _createTexFn = OnCreateTexture;
            _destroyTexFn = OnDestroyTexture;
            _genTexFn = OnGenerateTexture;
            _scissorFn = OnSetScissor;
            _eventFn = OnElementEvent;
            _compileFilterFn = OnCompileFilter;
            _releaseFilterFn = OnReleaseFilter;
            _pushLayerFn = OnPushLayer;
            _popLayerFn = OnPopLayer;
            _compositeLayersFn = OnCompositeLayers;
            _saveMaskFn = OnSaveLayerAsMaskImage;
            _saveTextureFn = OnSaveLayerAsTexture;
            _releaseGeometryFn = OnReleaseGeometry;
            _enableClipMaskFn = OnEnableClipMask;
            _renderToClipMaskFn = OnRenderToClipMask;
            _setTransformFn = OnSetTransform;
            _loadTextureFn = OnLoadTexture;
            _compileShaderFn = OnCompileShader;
            _renderShaderFn = OnRenderShader;
            _releaseShaderFn = OnReleaseShader;

            _ctx = NativeMethods.wg_context_create(width, height, dpiScale <= 0f ? 1f : dpiScale);
            if (_ctx == IntPtr.Zero)
            {
                _compositor?.Dispose();
                throw new InvalidOperationException("wg_context_create failed (see native log).");
            }
            _dpiScale = dpiScale <= 0f ? 1f : dpiScale;
            // 本后端的合成器是 flipY（Unity bottom-up），告诉核心：box-shadow 的 y 偏移要取反。
            NativeMethods.wg_set_flip_y(_ctx, 1);

            NativeMethods.wg_set_render_callbacks(
                _ctx, IntPtr.Zero,
                _drawFn, _createTexFn, _destroyTexFn, _genTexFn, _scissorFn);

            NativeMethods.wg_set_layer_callbacks(
                _ctx, IntPtr.Zero,
                _compileFilterFn, _releaseFilterFn, _pushLayerFn, _popLayerFn,
                _compositeLayersFn, _saveMaskFn, _saveTextureFn);

            NativeMethods.wg_set_event_callback(_ctx, IntPtr.Zero, _eventFn);
            NativeMethods.wg_set_geometry_callbacks(_ctx, IntPtr.Zero, _releaseGeometryFn);

            NativeMethods.wg_set_clip_mask_callbacks(
                _ctx, IntPtr.Zero, _enableClipMaskFn, _renderToClipMaskFn);
            NativeMethods.wg_set_transform_callback(_ctx, IntPtr.Zero, _setTransformFn);
            NativeMethods.wg_set_load_texture_callback(_ctx, IntPtr.Zero, _loadTextureFn);
            NativeMethods.wg_set_shader_callbacks(
                _ctx, IntPtr.Zero, _compileShaderFn, _renderShaderFn, _releaseShaderFn);
        }

        // ------------------------------------------------------------------ 文档 / 字体

        /// <summary>
        /// 表单控件默认外观样式（前置到用户 RCSS，用户样式可覆盖）。
        ///
        /// RmlUi 不内置任何控件外观，只给布局。这里参考 Zelda64Recomp 的 recomp.rcss 与官方
        /// effects_style.rcss 的纯 CSS 写法，给出一套开箱即用的默认外观。range 滑块由三个
        /// 子元素构成：slidertrack（槽）/ sliderprogress（已填充段，track 的子元素）/ sliderbar（滑块）。
        /// 关键约束：这些子元素只能用尺寸 + margin 定位，**不能加 display/position**——否则
        /// SetOffset 只挪动绘制位置、命中盒仍停在流式位置，导致滑块「看得见但拖不动」。
        /// 几何按输入高度 18px 居中：track 2px（margin-top 8）、thumb 16px（margin-top 1），
        /// 圆心与轨道中线都在 y9。
        /// </summary>
        private const string DefaultControlsCss = @"
/* ===== CuRmlGUI 表单控件默认外观 ===== */
input[type=checkbox], input[type=radio] {
    width: 15px;
    height: 15px;
    background: #10142a;
    border-width: 2px;
    border-color: #56618c;
    border-radius: 3px;
}
input[type=radio] { border-radius: 8px; }
input[type=checkbox]:hover, input[type=radio]:hover { border-color: #8fb0ff; }
input[type=checkbox]:checked, input[type=radio]:checked {
    background: #6ea8ff;
    border-color: #6ea8ff;
}
input[type=range] {
    height: 18px;
    vertical-align: -4px;
}
input[type=range] slidertrack {
    height: 2px;
    margin-top: 8px;
    background: rgba(255, 255, 255, 0.18);
    border-radius: 1px;
}
input[type=range] sliderprogress {
    height: 2px;
    margin-top: 0px;
    background: #6ea8ff;
    border-radius: 1px;
}
input[type=range] sliderbar {
    width: 16px;
    height: 16px;
    margin-top: 1px;
    margin-left: -8px;
    margin-right: -8px;
    border-radius: 8px;
    background: #ffffff;
}
input[type=range] sliderbar:hover { background: #e9f0ff; }
input[type=range] sliderbar:active { background: #6ea8ff; }
input[type=range] sliderarrowdec,
input[type=range] sliderarrowinc {
    display: none;
}
select selectvalue {
    height: 100%;
    padding: 0px 8px;
    line-height: 26px;
}
select selectarrow {
    width: 22px;
    height: 100%;
    background: #1a2140;
    border-left-width: 1px;
    border-left-color: #3a4166;
}
select selectbox {
    background: #10142a;
    border-width: 1px;
    border-color: #3a4166;
    border-radius: 5px;
}
select selectbox option {
    padding: 4px 8px;
}
select selectbox option:checked,
select selectbox option:hover {
    background: #2a3150;
}
";

        /// <summary>
        /// 注册一个自定义滤镜：CSS 写 <c>filter: name(p0 p1 ... p_arity-1)</c>，
        /// 数值原样传给 <paramref name="builder"/> 构建 Skia 图像滤镜。
        /// 必须在 <see cref="LoadDocument"/> 之前调用（样式解析时需能查到 instancer）。
        /// </summary>
        public void RegisterFilter(string name, int arity, CustomFilterBuilder builder)
        {
            ThrowIfDisposed();
            if (string.IsNullOrEmpty(name) || builder == null) return;
            NativeMethods.wg_register_filter(_ctx, Utf8.ToNullTerminated(name), arity);
            _compositor.RegisterFilter(name, builder);
        }

        /// <summary>
        /// 浏览器 CSS 兼容层（默认开启）。开启后 <see cref="LoadDocument"/> 会在送进原生之前，
        /// 把 RmlUi 6.3 未注册的 <c>text-shadow</c>、<c>outline</c>、单渐变 <c>background</c>
        /// 重写为等价的 <c>font-effect</c> / <c>box-shadow</c> / <c>decorator</c>。
        /// 无法安全转换的写法原样保留并告警，绝不静默改变语义。排查渲染问题时设为 false。
        /// </summary>
        public bool CssCompatEnabled { get; set; } = true;

        public bool LoadDocument(string rml, string rcss = null)
        {
            ThrowIfDisposed();
            string css = DefaultControlsCss + (rcss ?? string.Empty);
            css = CssCompat.Rewrite(css, CssCompatEnabled,
                msg => Debug.LogWarning("[CuRmlGUI] CSS compat: " + msg));
            bool ok = NativeMethods.wg_load_document(
                _ctx,
                Utf8.ToNullTerminated(rml ?? string.Empty),
                Utf8.ToNullTerminated(css)) != 0;
            RequestRender();
            return ok;
        }

        public void UnloadDocument()
        {
            if (_disposed) return;
            NativeMethods.wg_unload_document(_ctx);
            RequestRender();
        }

        /// <summary>加载字体文件（ttf/otf）。路径可为绝对路径。失败返回 false。</summary>
        public bool LoadFont(string path)
        {
            ThrowIfDisposed();
            if (string.IsNullOrEmpty(path)) return false;
            return NativeMethods.wg_load_font(_ctx, Utf8.ToNullTerminated(path)) != 0;
        }

        /// <summary>
        /// 按元素 id 设置其文本内容（替换原内容，HTML 自动转义）。
        /// 返回 false 表示元素不存在或上下文已释放。
        /// </summary>
        public bool SetElementText(string id, string text)
        {
            ThrowIfDisposed();
            if (string.IsNullOrEmpty(id)) return false;
            bool ok = NativeMethods.wg_set_element_text(
                _ctx, Utf8.ToNullTerminated(id), Utf8.ToNullTerminated(text ?? string.Empty)) != 0;
            RequestRender();
            return ok;
        }

        /// <summary>
        /// 按 id 设置一个 RCSS 属性（动效用：宽高/圆角/字体大小…）。value 为空则移除该属性。
        /// 注意：每次调用都会触发样式重算，只在需要逐帧驱动时用。
        /// </summary>
        public bool SetElementProperty(string id, string property, string value)
        {
            if (_disposed || _ctx == IntPtr.Zero) return false;
            if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(property)) return false;
            bool ok = NativeMethods.wg_set_element_property(
                _ctx, Utf8.ToNullTerminated(id), Utf8.ToNullTerminated(property),
                Utf8.ToNullTerminated(value ?? string.Empty)) != 0;
            if (ok) RequestRender();
            return ok;
        }

        // ------------------------------------------------------------------ 结构动态（运行时增删节点）
        //
        // 与 SetElementText / SetElementProperty 只改既有节点不同，这一组能在运行时
        // 创建 / 删除 DOM 元素，从而做真正的动态结构：列表行数、可变嵌套、按需生成的行。
        // 调用方无需管理节点生命周期 —— 原生侧由 RmlUi 的 ElementPtr 持有，删除由 RmlUi 负责。

        /// <summary>
        /// 在 <paramref name="parentId"/> 指定的元素下新建一个元素并挂载。
        /// <paramref name="parentId"/> 为空则挂到文档根（<c>&lt;body&gt;</c>）。
        /// 返回 false 表示父元素不存在或创建失败。
        /// </summary>
        /// <param name="tag">标签名，如 "div" / "input" / "span"。</param>
        /// <param name="id">新元素的 id（供后续按 id 定位），可空。</param>
        /// <param name="cssClass">套用的样式表类，可空。</param>
        public bool CreateElement(string parentId, string tag, string id = null, string cssClass = null)
        {
            if (_disposed || _ctx == IntPtr.Zero) return false;
            if (string.IsNullOrEmpty(tag)) return false;
            bool ok = NativeMethods.wg_create_element(
                _ctx,
                Utf8.ToNullTerminated(parentId ?? string.Empty),
                Utf8.ToNullTerminated(tag),
                Utf8.ToNullTerminated(id ?? string.Empty),
                Utf8.ToNullTerminated(cssClass ?? string.Empty)) != 0;
            if (ok) RequestRender();
            return ok;
        }

        /// <summary>删除按 id 找到的元素（连同其子节点）。返回 false 表示元素不存在。</summary>
        public bool RemoveElement(string id)
        {
            if (_disposed || _ctx == IntPtr.Zero) return false;
            if (string.IsNullOrEmpty(id)) return false;
            bool ok = NativeMethods.wg_remove_element(_ctx, Utf8.ToNullTerminated(id)) != 0;
            if (ok) RequestRender();
            return ok;
        }

        /// <summary>元素是否存在。用于清理动态节点时避免重复创建。</summary>
        public bool HasElement(string id)
        {
            if (_disposed || _ctx == IntPtr.Zero || string.IsNullOrEmpty(id)) return false;
            return NativeMethods.wg_has_element(_ctx, Utf8.ToNullTerminated(id)) != 0;
        }

        /// <summary>
        /// 读元素的当前文本 / 值：表单控件（input / select / textarea）取其 value，
        /// 其余元素取其内部 RML。元素不存在时返回 false。
        /// </summary>
        public bool TryGetElementText(string id, out string text)
        {
            if (_disposed || _ctx == IntPtr.Zero || string.IsNullOrEmpty(id))
            {
                text = null;
                return false;
            }
            IntPtr p = NativeMethods.wg_get_element_text(_ctx, Utf8.ToNullTerminated(id));
            if (p == IntPtr.Zero)
            {
                text = null;
                return false;
            }
            text = Utf8.FromPtr(p);
            NativeMethods.wg_free_string(p);
            return true;
        }

        /// <summary>
        /// 设置元素的 RML **属性**（不是样式属性）：表单控件的 <c>value</c> / <c>type</c> /
        /// <c>placeholder</c> / <c>name</c> 都走这里。这是输入框双向同步的关键 ——
        /// 用 <see cref="TryGetElementText"/> 读值、用本方法写值。
        /// 返回 false 表示元素不存在。
        /// </summary>
        public bool SetElementAttribute(string id, string name, string value)
        {
            if (_disposed || _ctx == IntPtr.Zero) return false;
            if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(name)) return false;
            bool ok = NativeMethods.wg_set_element_attribute(
                _ctx, Utf8.ToNullTerminated(id), Utf8.ToNullTerminated(name),
                Utf8.ToNullTerminated(value ?? string.Empty)) != 0;
            if (ok) RequestRender();
            return ok;
        }

        /// <summary>
        /// 注册一张「内存里的纹理」，供 CSS 里 <c>decorator: image("&lt;source&gt;")</c> 直接引用。
        /// 走这条路就**不读文件、不解码 PNG**，避免游戏内解码器差异（实测某些 PNG 在 Unity 里解码返回 null）。
        ///
        /// <para><b>重载文档后需重新注册</b>：文档重载（<see cref="LoadDocument"/>）会触发 RmlUi
        /// <c>UnloadAllDocuments</c>，对每个已加载的纹理调用 ReleaseTexture（本类在
        /// <see cref="OnDestroyTexture"/> 里把它从登记表清掉）—— 登记过的句柄随之失效。
        /// 所以「重载文档 + 内嵌图标」的消费端必须在重载后重新调用本方法。同一
        /// <paramref name="source"/> 重复注册时，旧的纹理会被销毁（不泄漏）。</para>
        /// </summary>
        /// <param name="source">元素引用的源名（例如 <c>icon:return</c>，不含空格即可不加引号）。</param>
        /// <param name="width">宽（像素）。</param>
        /// <param name="height">高（像素）。</param>
        /// <param name="rgbaStraight">直通（非预乘）RGBA8888 字节，长度 ≥ width*height*4。</param>
        public bool RegisterTexture(string source, int width, int height, byte[] rgbaStraight)
        {
            ThrowIfDisposed();
            if (string.IsNullOrEmpty(source) || rgbaStraight == null) return false;

            // 同一 source 重复注册：先销毁旧纹理，避免每次重注册都漏一张。
            if (_registeredTextures.TryGetValue(source, out var old))
            {
                _compositor.DestroyTexture(old.Handle);
                _registeredTextures.Remove(source);
            }

            ulong handle = _compositor.CreateTextureFromBytes(
                (ulong)_nextRegisteredTextureId++, rgbaStraight, width, height);
            if (handle == 0) return false;

            _registeredTextures[source] = new RegisteredTexture { Handle = handle, Width = width, Height = height };
            return true;
        }

        public void SetSize(int width, int height, float dpiScale = 1f)
        {
            ThrowIfDisposed();
            _compositor.Resize(width, height);
            NativeMethods.wg_set_size(_ctx, width, height, dpiScale <= 0f ? 1f : dpiScale);
            _dpiScale = dpiScale <= 0f ? 1f : dpiScale;
            RequestRender();
        }

        // ------------------------------------------------------------------ backdrop（磨砂玻璃源）

        /// <summary>是否有 backdrop（游戏像素）注入。</summary>
        public bool HasBackdrop => _compositor.HasBackdrop;

        /// <summary>
        /// backdrop 模糊的实现方式（库默认 <see cref="Render.BackdropBlurMode.Fake"/>）。
        ///
        /// <para>这是给**模组开发者**的代码级 API：任何使用 WebGuiView 的模组默认就是低成本伪模糊，
        /// 不需要改我们的插件配置；想要更真实的观感再自行设为 <see cref="Render.BackdropBlurMode.Real"/>。</para>
        ///
        /// <para><see cref="Render.BackdropBlurMode.Fake"/>：backdrop 链上的 <c>blur()</c> 不再执行，
        /// 模糊观感改由「超低分辨率 backdrop + 双线性放大」提供（成本≈0）。调用方应把抓屏降采样
        /// 除数调大（例如 8~16），否则放大不足、观感接近真实像素。</para>
        /// </summary>
        public BackdropBlurMode BackdropBlurMode
        {
            get => _compositor.BackdropBlurMode;
            set
            {
                if (_compositor.BackdropBlurMode == value) return;
                _compositor.BackdropBlurMode = value;
                RequestRender();
            }
        }

        /// <summary>
        /// 注入 backdrop 像素（绘制在界面最底层，供 <c>backdrop-filter</c> 模糊）。
        /// 用于「真·毛玻璃」：把面板后面的游戏画面抓下来喂给合成器。
        /// </summary>
        /// <param name="rgba">RGBA 像素，top-down 行序（第 0 行 = 视觉顶部）。</param>
        /// <param name="width">源图像像素宽。</param>
        /// <param name="height">源图像像素高。</param>
        /// <param name="destX">目标左上角 X（视图逻辑像素）。</param>
        /// <param name="destY">目标左上角 Y（视图逻辑像素）。</param>
        /// <param name="destWidth">目标宽（视图逻辑像素）。源图像会拉伸铺满该区域，
        /// 因此降采样抓屏（如 1/4 分辨率）可正确覆盖整个视口。</param>
        /// <param name="destHeight">目标高（视图逻辑像素）。</param>
        public void SetBackdrop(byte[] rgba, int width, int height, int destX, int destY, int destWidth, int destHeight)
        {
            if (_disposed) return;
            _compositor.SetBackdrop(rgba, width, height, destX, destY, destWidth, destHeight);
        }

        /// <summary>清除 backdrop（界面回到透明背景）。</summary>
        public void ClearBackdrop()
        {
            if (_disposed) return;
            _compositor.ClearBackdrop();
        }

        // ------------------------------------------------------------------ GPU 玻璃（磨砂 / 液态）

        /// <summary>当前 GPU 玻璃层；未启用时为 <c>null</c>。</summary>
        public GpuGlassLayer GpuGlass => _glass;

        /// <summary>是否已启用 GPU 玻璃。</summary>
        public bool HasGpuGlass => _glass != null;

        /// <summary>
        /// 启用 GPU 玻璃层：圆角裁剪 + 真实背景合成，全部在 GPU 上完成，
        /// 不读回 CPU、不需要 `backdrop-filter`。
        ///
        /// <para><paramref name="mode"/> 选择材质：<see cref="Render.GlassMode.Frosted"/>（默认，
        /// 高斯模糊磨砂）或 <see cref="Render.GlassMode.Liquid"/>（零模糊、SDF 透镜折射）。
        /// 返回的层可继续调 <see cref="GpuGlassLayer.CornerRadius"/> /
        /// <see cref="GpuGlassLayer.BlurStepPixels"/> / <see cref="GpuGlassLayer.RefractionStrength"/> 等参数。</para>
        ///
        /// <para>每帧由 <see cref="Update"/> 自动对齐并合成；呈现请改用 <see cref="PresentOnGui"/>。
        /// 一个屏幕建议只让一个视图启用（每个实例占用数张全屏 RT）。</para>
        ///
        /// <para>元素矩形由 RmlUi 以<b>逻辑像素（dp）</b>返回；库每帧自动换算到屏幕像素
        /// （<c>dp × dpiScale × Screen.width/Width</c>，含视图拉伸），
        /// 所以玻璃网格与屏幕上的 CSS 矩形始终重合 —— 视图尺寸不必等于屏幕尺寸。</para>
        /// </summary>
        /// <param name="elementIds">需要玻璃背景的元素 id（通常就是卡片）。</param>
        /// <param name="mode">材质档位（磨砂 / 液态）。</param>
        public GpuGlassLayer EnableGpuGlass(IEnumerable<string> elementIds, GlassMode mode = GlassMode.Frosted)
        {
            ThrowIfDisposed();

            DisableGpuGlass();

            var glass = new GpuGlassLayer { Mode = mode };
            glass.Attach(elementIds);
            _glass = glass;
            return glass;
        }

        /// <summary>关闭并释放 GPU 玻璃层（之后可重新 <see cref="EnableGpuGlass"/>）。</summary>
        public void DisableGpuGlass()
        {
            if (_glass == null) return;
            _glass.Dispose();
            _glass = null;
        }

        /// <summary>每帧驱动玻璃层：对齐元素矩形 + 在 GPU 上模糊。</summary>
        private void UpdateGpuGlass()
        {
            if (_glass == null) return;
            try
            {
                // 元素盒是 RmlUi 的<b>逻辑像素（dp）</b>，画到屏幕上要两步换算：
                //   1) dp → 视图像素：× dpiScale；
                //   2) 视图像素 → 屏幕像素：× Screen.width / Width —— PresentOnGui 把
                //      compositor.Width × Height 的视图纹理 StretchToFill 到全屏，
                //      所以视图 1px 在屏幕上占 Screen.width/Width。
                // 旧写法只用 dpiScale：视图尺寸 ≠ 屏幕时（如 WebGuiView(1280,720,1) 跑在
                // 1920×1080 上）玻璃按 1× 定位，而 UI 纹理被拉伸 1.5× → 玻璃与 CSS 面板错位。
                float sx = Width > 0f ? (float)Screen.width / Width : 1f;
                float sy = Height > 0f ? (float)Screen.height / Height : 1f;
                sx *= DpiScale;
                sy *= DpiScale;
                _glass.UpdateLayout(this, sx, sy);
                _glass.Blur();
            }
            catch (Exception e)
            {
                Debug.LogError("[CuRmlGUI] GPU glass update failed: " + e);
                DisableGpuGlass();
            }
        }

        /// <summary>
        /// 在 <c>OnGUI</c> 里呈现（含 GPU 玻璃合成）。顺序：alpha=0 触发合帧 → 抓屏 → 画玻璃 → 画 UI。
        /// </summary>
        /// <param name="guiDepth">IMGUI 深度；默认尽可能靠上层。</param>
        /// <param name="alpha">整体不透明度（入场/退场淡入淡出；不影响已渲染的纹理）。</param>
        /// <param name="scale">
        /// 整体缩放（以屏幕中心为原点，1 = 原尺寸）。仅改变呈现用的四边形/投影矩阵，
        /// 不触碰 RmlUi 布局，因此缩放动画**不需要重绘**。
        /// </param>
        /// <param name="betweenGlassAndUi">
        /// 在「玻璃之后、UI 之前」插入的自绘内容（例如暂停菜单的黑色遮罩）。
        /// </param>
        /// <param name="offsetY">
        /// 整体垂直偏移（屏幕像素，y 向下为正）。用于「从上方滑入」等入场动画，
        /// 必须与 <see cref="GpuGlassLayer.PresentOffset"/> 的 y 保持一致，
        /// 否则磨砂和 UI 会错位。默认 0（不动）。
        /// </param>
        public void PresentOnGui(int guiDepth = -1000, float alpha = 1f, float scale = 1f,
            Action betweenGlassAndUi = null, float offsetY = 0f)
        {
            var tex = _texture;
            if (tex == null) return;

            if (scale <= 0.001f) return;

            var full = new Rect(0, 0, Screen.width, Screen.height);
            var dst = full;
            if (Mathf.Abs(scale - 1f) > 0.0005f)
            {
                float w = Screen.width * scale, h = Screen.height * scale;
                dst = new Rect((Screen.width - w) * 0.5f, (Screen.height - h) * 0.5f, w, h);
            }
            if (Mathf.Abs(offsetY) > 0.0005f)
            {
                dst = new Rect(dst.x, dst.y + offsetY, dst.width, dst.height);
            }

            bool repaint = Event.current != null && Event.current.type == EventType.Repaint;

            // 呈现期间可能内部有 Graphics.Blit（液态档在 Capture 里把抓屏拷进 _glass），
            // 那会把「当前激活的 RenderTexture」改到目标 RT。这里做一次兜底保存/还原，
            // 保证 OnGUI 后续（玻璃网格、UI 纹理）仍然画到后备缓冲而不是某张 RT 上
            // —— 否则屏幕表现就是「整块视图连文字都不可见」。
            RenderTexture prevTarget = RenderTexture.active;
            try
            {
                if (repaint && _glass != null && _glass.Visible)
                {
                    var c = GUI.color;
                    try
                    {
                        // 以 alpha=0 画一次 UI：触发 GUI 合帧，使抓屏拿到「含游戏 UGUI、不含我们 UI」的画面。
                        GUI.color = new Color(1f, 1f, 1f, 0f);
                        GUI.DrawTexture(dst, tex, ScaleMode.StretchToFill, true);
                    }
                    finally
                    {
                        GUI.color = c;
                    }

                    try
                    {
                        _glass.Capture();
                        // 缩放走「蒙版区域」而不是放大模糊图：模糊按最大尺寸算一次，
                        // 面板缩小时只裁剪可见区域，纹路不会被拉伸。
                        _glass.RectScale = scale;
                        _glass.PresentOffset = new Vector2(0f, offsetY);
                        _glass.PresentAlpha = alpha;
                        _glass.Draw();   // 抓屏之后画玻璃网格（位于 UI 纹理之下）
                    }
                    catch (Exception e)
                    {
                        Debug.LogError("[CuRmlGUI] GPU glass present failed: " + e);
                        DisableGpuGlass();
                    }
                }

                if (repaint && betweenGlassAndUi != null)
                {
                    try { betweenGlassAndUi(); }
                    catch (Exception e) { Debug.LogError("[CuRmlGUI] PresentOnGui interlude failed: " + e); }
                }

                int prevDepth = GUI.depth;
                var prevColor = GUI.color;
                try
                {
                    GUI.depth = guiDepth;
                    if (alpha < 0.999f) GUI.color = new Color(1f, 1f, 1f, Mathf.Clamp01(alpha));
                    GUI.DrawTexture(dst, tex, ScaleMode.StretchToFill, true);
                }
                finally
                {
                    GUI.color = prevColor;
                    GUI.depth = prevDepth;
                }
            }
            finally
            {
                RenderTexture.active = prevTarget;
            }
        }

        // ------------------------------------------------------------------ 帧

        /// <summary>
        /// 推进一帧。
        /// </summary>
        /// <remarks>
        /// RmlUi 6.3 的 <c>Context::Update()</c> 无条件返回 true（不再报告脏状态），
        /// 因此「有变化才重绘」由本类自行维护：<see cref="RequestRender"/> 在输入、
        /// 文档/尺寸/文本变更、backdrop 更新时被调用；动画与计时器由
        /// <c>wg_update_delay</c>（<c>GetNextUpdateDelay</c>）报告。
        /// 注意 hover/布局变更**不**会请求更新，故输入方法内部已标记脏。
        /// </remarks>
        /// <returns>本帧是否有更新（即纹理是否被重写）。</returns>
        public bool Update()
        {
            if (_disposed || _ctx == IntPtr.Zero) return false;

            // 每帧调用 Update：RmlUi 内部仅在脏时做布局，开销很小。
            NativeMethods.wg_update(_ctx);

            // 玻璃每帧都要更新：模糊源是实时游戏画面，元素矩形也会随布局变化。
            UpdateGpuGlass();

            if (_compositor.ConsumeBackdropDirty()) RequestRender(1);   // backdrop 只影响玻璃，1 帧足够

            // 渲染判定：
            //  - 输入/文档/backdrop 变更 → linger；
            //  - 纯连续动画 → wg_update_delay <= 0；
            // 两者都受 MaxRenderFps 约束（否则鼠标 hover 会逼着每帧全量重绘，
            // 每次 10~20ms，直接把游戏帧率拖下去）。0 表示不限速。
            bool wantRender = _renderLinger > 0;
            if (!wantRender && NativeMethods.wg_update_delay(_ctx) <= 0.0)
                wantRender = true;

            if (!wantRender) return false;

            float fps = MaxRenderFps;
            if (fps > 0f && UnityEngine.Time.unscaledTime - _lastRenderTime < 1f / fps)
                return false;

            // ① 记录遍：只收集绘制调用、不写基座位图，和上一帧比较得到「真正变化的区域」。
            //    这样即使 RmlUi 因为 hover/动画标脏，只要画面没变就完全不光栅化、不上传。
            _compositor.BeginRecordPass();
            NativeMethods.wg_render(_ctx);
            bool unchanged = _compositor.EndRecordPass(out SKRect dirty);

            _lastRenderTime = UnityEngine.Time.unscaledTime;
            if (_renderLinger > 0) _renderLinger--;

            if (unchanged) return false;

            // ② 渲染遍：只擦掉脏区域并重画与之相交的绘制调用（局部更新）。
            bool partial = dirty.Width < _compositor.Width || dirty.Height < _compositor.Height;
            _compositor.BeginFrame(partial, dirty);
            NativeMethods.wg_render(_ctx);     // 同步触发 DrawGeometry / CreateTexture / 图层回调
            _compositor.EndFrame();

            UploadTexture(partial, dirty);
            return true;
        }

        /// <summary>
        /// 请求重绘。默认 linger 留 2 帧，覆盖布局/事件在后续帧的传播
        /// （例如事件处理器里 <see cref="SetElementText"/> 触发的重新排版）。
        /// </summary>
        private void RequestRender() => RequestRender(1);

        /// <summary>请求重绘，并指定需要连续重绘的帧数。</summary>
        private void RequestRender(int linger)
        {
            if (linger < 1) linger = 1;
            if (_renderLinger < linger) _renderLinger = linger;
        }

        private void UploadTexture(bool partial, SKRect dirty)
        {
            int w = _compositor.Width, h = _compositor.Height;
            if (_texture == null || _texture.width != w || _texture.height != h)
            {
                if (_texture != null) UnityEngine.Object.Destroy(_texture);
                // RGBA32：字节序与 SKColorType.Rgba8888 完全一致，无需 swizzle。
                _texture = new Texture2D(w, h, TextureFormat.RGBA32, false, false)
                {
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Bilinear,
                    name = "CuRmlGUI"
                };
                partial = false;
            }

            if (!partial || !UploadPartial(dirty))
            {
                if (_uploadBuffer == null || _uploadBuffer.Length != _compositor.ByteSize)
                    _uploadBuffer = new byte[_compositor.ByteSize];

                // 预乘 → 直通：否则 IMGUI 的 SrcAlpha 混合会把半透明效果（泛光/外阴影）平方掉。
                _compositor.CopyPixelsStraight(_uploadBuffer);
                _texture.LoadRawTextureData(_uploadBuffer);
                _texture.Apply(false, false);
            }

            _compositor.ClearDirty();
        }

        // ------------------------------------------------------------------ 局部纹理上传
        //
        // 只把脏区域送到 GPU：按 256×256 分块读回 → 写进同尺寸的暂存纹理 → GPU CopyTexture
        // 到主纹理的对应位置。相比每帧 8MB 的整张上传，鼠标划过按钮/动画时只有几十 KB。

        private const int StagingSize = 256;

        private Texture2D _staging;
        private byte[] _stagingBuffer;

        private bool UploadPartial(SKRect dirty)
        {
            int w = _compositor.Width, h = _compositor.Height;
            int x0 = Mathf.Clamp((int)Math.Floor(dirty.Left), 0, w);
            int y0 = Mathf.Clamp((int)Math.Floor(dirty.Top), 0, h);
            int x1 = Mathf.Clamp((int)Math.Ceiling(dirty.Right), 0, w);
            int y1 = Mathf.Clamp((int)Math.Ceiling(dirty.Bottom), 0, h);
            if (x1 <= x0 || y1 <= y0) return true;

            if (!EnsureStaging()) return false;

            try
            {
                for (int ty = y0; ty < y1; ty += StagingSize)
                {
                    int th = Math.Min(StagingSize, y1 - ty);
                    for (int tx = x0; tx < x1; tx += StagingSize)
                    {
                        int tw = Math.Min(StagingSize, x1 - tx);

                        _compositor.CopyPixelsStraight(_stagingBuffer, tx, ty, tw, th, StagingSize * 4);
                        _staging.LoadRawTextureData(_stagingBuffer);
                        _staging.Apply(false, false);

                        // 主纹理行序是 bottom-up（与合成器位图一致）。
                        Graphics.CopyTexture(
                            _staging, 0, 0, 0, 0, tw, th,
                            _texture, 0, 0, tx, h - (ty + th));
                    }
                }
                return true;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[CuRmlGUI] 局部纹理上传不可用，回退整张上传: " + e.Message);
                _partialUploadUnsupported = true;
                return false;
            }
        }

        private bool _partialUploadUnsupported;

        private bool EnsureStaging()
        {
            if (_partialUploadUnsupported) return false;
            if (_staging != null) return true;

            try
            {
                _staging = new Texture2D(StagingSize, StagingSize, TextureFormat.RGBA32, false, false)
                {
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Point,
                    name = "CuRmlGUI-Staging"
                };
                _stagingBuffer = new byte[StagingSize * StagingSize * 4];

                // 探针：有些后端不支持区域拷贝，先拿一张 4×4 试一次（失败就直接走整张上传）。
                var probe = new Texture2D(4, 4, TextureFormat.RGBA32, false, false);
                try
                {
                    Graphics.CopyTexture(_staging, 0, 0, 0, 0, 4, 4, probe, 0, 0, 0, 0);
                }
                finally
                {
                    UnityEngine.Object.Destroy(probe);
                }
                return true;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[CuRmlGUI] 区域纹理拷贝不可用，回退整张上传: " + e.Message);
                _partialUploadUnsupported = true;
                if (_staging != null) { UnityEngine.Object.Destroy(_staging); _staging = null; }
                return false;
            }
        }

        // ------------------------------------------------------------------ 输入（坐标：左上原点）

        /// <summary>
        /// 查询 (x,y) 处是否命中可交互元素（默认拦截游戏输入）。
        /// 遵循 CSS <c>pointer-events</c>：<c>pointer-events:none</c> 的容器/元素会放行，
        /// 其子元素若为 <c>auto</c> 仍可命中。这样每个组件都能单独声明是否拦截。
        /// </summary>
        public bool ShouldBlockInput(float x, float y)
        {
            if (!IsValid) return false;
            return NativeMethods.wg_should_block_input(_ctx, x, y) != 0;
        }

        /// <summary>查询元素的边框盒（左上原点、逻辑像素）。返回 false 表示元素不存在。</summary>
        public bool GetElementRect(string id, out Rect rect)
        {
            rect = default;
            if (!IsValid || string.IsNullOrEmpty(id)) return false;

            int ok = NativeMethods.wg_get_element_box(
                _ctx, Utf8.ToNullTerminated(id),
                out float x, out float y, out float w, out float h);
            if (ok == 0) return false;

            rect = new Rect(x, y, w, h);
            return true;
        }

        // 显式实现，避免污染公共 API：玻璃层只依赖接口。
        bool IGlassRectSource.TryGetElementRect(string id, out Rect rect) => GetElementRect(id, out rect);

        public void MouseMove(float x, float y)
        {
            if (!IsValid) return;
            // 去重：调用方常每帧转发当前位置；位置未变则不转发、不标记重绘。
            if (x == _lastMouseX && y == _lastMouseY) return;
            _lastMouseX = x;
            _lastMouseY = y;
            NativeMethods.wg_mouse_move(_ctx, x, y);
            RequestRender();
        }

        public void MouseDown(float x, float y, int button = 0)
        {
            if (!IsValid) return;
            NativeMethods.wg_mouse_down(_ctx, x, y, button);
            RequestRender();
        }

        public void MouseUp(float x, float y, int button = 0)
        {
            if (!IsValid) return;
            NativeMethods.wg_mouse_up(_ctx, x, y, button);
            RequestRender();
        }

        public void MouseWheel(float dx, float dy)
        {
            if (!IsValid) return;
            if (dx == 0f && dy == 0f) return;
            NativeMethods.wg_mouse_wheel(_ctx, dx, dy);
            RequestRender();
        }

        public void KeyDown(KeyCode key, int modifierState = 0)
        {
            if (!IsValid) return;
            NativeMethods.wg_key_down(_ctx, (int)KeyMap.ToRml(key), modifierState);
            RequestRender();
        }

        public void KeyUp(KeyCode key, int modifierState = 0)
        {
            if (!IsValid) return;
            NativeMethods.wg_key_up(_ctx, (int)KeyMap.ToRml(key), modifierState);
            RequestRender();
        }

        /// <summary>
        /// 提交一个 UTF-16 码元。代理对请改用 <see cref="TextInputCodepoint"/>，
        /// 否则原生侧会收到两个孤立的代理项。
        /// </summary>
        public void TextInput(char c)
        {
            TextInputCodepoint(c);
        }

        /// <summary>提交一个 Unicode 码点（UTF-32），用于 BMP 之外的字符。</summary>
        public void TextInputCodepoint(uint codepoint)
        {
            if (!IsValid) return;
            NativeMethods.wg_text_input(_ctx, codepoint);
            RequestRender();
        }

        // ------------------------------------------------------------------ 原生回调实现

        private unsafe void OnDrawGeometry(
            IntPtr user, UIntPtr geometry, IntPtr vertices, int vertexCount,
            IntPtr indices, int indexCount,
            UIntPtr texture, float tx, float ty)
        {
            try
            {
                _compositor.DrawGeometry((ulong)geometry, vertices, vertexCount, indices, indexCount,
                    (ulong)texture, tx, ty);
            }
            catch (Exception e)
            {
                // 绝不能让异常穿过原生边界。
                Debug.LogError("[CuRmlGUI] DrawGeometry failed: " + e);
            }
        }

        private void OnReleaseGeometry(IntPtr user, UIntPtr geometry)
        {
            try { _compositor.ReleaseGeometry((ulong)geometry); }
            catch (Exception e) { Debug.LogError("[CuRmlGUI] ReleaseGeometry failed: " + e); }
        }

        private void OnCreateTexture(IntPtr user, UIntPtr texture, IntPtr rgba, int width, int height)
        {
            try { _compositor.CreateTexture((ulong)texture, rgba, width, height); }
            catch (Exception e) { Debug.LogError("[CuRmlGUI] CreateTexture failed: " + e); }
        }

        private void OnDestroyTexture(IntPtr user, UIntPtr texture)
        {
            try
            {
                ulong h = (ulong)texture;
                // 文档重载（UnloadAllDocuments）会释放每个已加载的纹理。这里把登记表里
                // 对应句柄的条目清掉，否则下次 LoadDocument 的 OnLoadTexture 会返回
                // 已被 DestroyTexture 移除的死句柄 → 图标/装饰图变白色无纹理块（A3）。
                RemoveRegisteredByHandle(h);
                _compositor.DestroyTexture(h);
            }
            catch (Exception e) { Debug.LogError("[CuRmlGUI] DestroyTexture failed: " + e); }
        }

        /// <summary>从 <see cref="_registeredTextures"/> 里删掉句柄 <paramref name="handle"/> 的条目
        /// （没有则无操作）。表很小（几张图标），线性扫描足够。</summary>
        private void RemoveRegisteredByHandle(ulong handle)
        {
            string key = null;
            foreach (var kv in _registeredTextures)
                if (kv.Value.Handle == handle) { key = kv.Key; break; }
            if (key != null) _registeredTextures.Remove(key);
        }

        private void OnGenerateTexture(IntPtr user, UIntPtr texture, int width, int height)
        {
            // 我们直接从 CreateTexture 拿到像素，无需预分配。
        }

        private void OnSetScissor(IntPtr user, int x, int y, int width, int height, int enable)
        {
            try { _compositor.SetScissor(x, y, width, height, enable != 0); }
            catch (Exception e) { Debug.LogError("[CuRmlGUI] SetScissor failed: " + e); }
        }

        // ------------------------------------------------------------------ 图层 / 滤镜回调

        private UIntPtr OnCompileFilter(IntPtr user, IntPtr name, IntPtr filterParams)
        {
            try
            {
                var filterName = Utf8.FromPtr(name);
                WgFilterParams p = Marshal.PtrToStructure<WgFilterParams>(filterParams);
                int handle = _compositor.CompileFilter(filterName, ref p);
                return (UIntPtr)(ulong)handle;
            }
            catch (Exception e)
            {
                Debug.LogError("[CuRmlGUI] CompileFilter failed: " + e);
                return UIntPtr.Zero;
            }
        }

        private void OnReleaseFilter(IntPtr user, UIntPtr filter)
        {
            try { _compositor.ReleaseFilter((int)filter); }
            catch (Exception e) { Debug.LogError("[CuRmlGUI] ReleaseFilter failed: " + e); }
        }

        private UIntPtr OnPushLayer(IntPtr user)
        {
            try { return (UIntPtr)(ulong)_compositor.PushLayer(); }
            catch (Exception e)
            {
                Debug.LogError("[CuRmlGUI] PushLayer failed: " + e);
                return UIntPtr.Zero;
            }
        }

        private void OnPopLayer(IntPtr user)
        {
            try { _compositor.PopLayer(); }
            catch (Exception e) { Debug.LogError("[CuRmlGUI] PopLayer failed: " + e); }
        }

        private void OnCompositeLayers(
            IntPtr user, UIntPtr source, UIntPtr destination,
            int blendMode, IntPtr filters, int filterCount)
        {
            try
            {
                _compositor.CompositeLayers(
                    (int)source, (int)destination, blendMode, filters, filterCount);
            }
            catch (Exception e) { Debug.LogError("[CuRmlGUI] CompositeLayers failed: " + e); }
        }

        private UIntPtr OnSaveLayerAsMaskImage(IntPtr user)
        {
            try { return (UIntPtr)(ulong)_compositor.SaveLayerAsMaskImage(); }
            catch (Exception e)
            {
                Debug.LogError("[CuRmlGUI] SaveLayerAsMaskImage failed: " + e);
                return UIntPtr.Zero;
            }
        }

        private UIntPtr OnSaveLayerAsTexture(IntPtr user)
        {
            try { return (UIntPtr)_compositor.SaveLayerAsTexture(); }
            catch (Exception e)
            {
                Debug.LogError("[CuRmlGUI] SaveLayerAsTexture failed: " + e);
                return UIntPtr.Zero;
            }
        }

        // ------------------------------------------------------------------ 裁剪遮罩 / 变换 / 纹理加载

        private void OnEnableClipMask(IntPtr user, int enable)
        {
            try { _compositor.EnableClipMask(enable != 0); }
            catch (Exception e) { Debug.LogError("[CuRmlGUI] EnableClipMask failed: " + e); }
        }

        private void OnRenderToClipMask(
            IntPtr user, int op,
            IntPtr vertices, int vertexCount,
            IntPtr indices, int indexCount,
            float translateX, float translateY)
        {
            try
            {
                _compositor.RenderToClipMask(
                    op, vertices, vertexCount, indices, indexCount, translateX, translateY);
            }
            catch (Exception e) { Debug.LogError("[CuRmlGUI] RenderToClipMask failed: " + e); }
        }

        private void OnSetTransform(IntPtr user, IntPtr matrix, int isIdentity)
        {
            try
            {
                if (isIdentity != 0 || matrix == IntPtr.Zero)
                {
                    _compositor.SetTransform(null);
                    return;
                }

                // RmlUi Matrix4f 为 column-major，共 16 个 float。
                var m = new float[16];
                Marshal.Copy(matrix, m, 0, 16);
                _compositor.SetTransform(m);
            }
            catch (Exception e) { Debug.LogError("[CuRmlGUI] SetTransform failed: " + e); }
        }

        private UIntPtr OnLoadTexture(IntPtr user, IntPtr source, out int width, out int height)
        {
            width = 0;
            height = 0;
            try
            {
                string path = Utf8.FromPtr(source);
                if (_registeredTextures.TryGetValue(path, out var registered))
                {
                    // 内存注册的纹理（内嵌图标等）：不需要解码，宽高由注册时决定。
                    width = registered.Width;
                    height = registered.Height;
                    return (UIntPtr)registered.Handle;
                }
                ulong handle = _compositor.LoadTextureFromFile(path, out int w, out int h);
                if (handle == 0)
                {
                    Debug.LogError("[CuRmlGUI] LoadTexture failed (0): " + path);
                    return UIntPtr.Zero;
                }
                if (path != null && path.IndexOf("icons/", StringComparison.OrdinalIgnoreCase) >= 0)
                    Debug.Log("[CuRmlGUI] texture " + path + " -> " + w + "x" + h + " handle=" + handle);
                width = w;
                height = h;
                return (UIntPtr)handle;
            }
            catch (Exception e)
            {
                Debug.LogError("[CuRmlGUI] LoadTexture failed: " + e);
                return UIntPtr.Zero;
            }
        }

        // ------------------------------------------------------------------ Shader（gradient）

        private UIntPtr OnCompileShader(
            IntPtr user, IntPtr name, int functionType,
            float pX, float pY, float vX, float vY,
            IntPtr stops, int stopCount)
        {
            try
            {
                var arr = new WgColorStop[Math.Max(0, stopCount)];
                if (stopCount > 0)
                {
                    int size = Marshal.SizeOf(typeof(WgColorStop));
                    for (int i = 0; i < stopCount; i++)
                        arr[i] = Marshal.PtrToStructure<WgColorStop>(stops + i * size);
                }

                int handle = _compositor.CompileShader(functionType, pX, pY, vX, vY, arr);
                return (UIntPtr)(ulong)handle;
            }
            catch (Exception e)
            {
                Debug.LogError("[CuRmlGUI] CompileShader failed: " + e);
                return UIntPtr.Zero;
            }
        }

        private void OnRenderShader(
            IntPtr user, UIntPtr shader,
            IntPtr vertices, int vertexCount,
            IntPtr indices, int indexCount,
            UIntPtr texture,
            float translateX, float translateY)
        {
            try
            {
                _compositor.RenderShader(
                    (int)shader,
                    vertices, vertexCount, indices, indexCount,
                    (ulong)texture, translateX, translateY);
            }
            catch (Exception e) { Debug.LogError("[CuRmlGUI] RenderShader failed: " + e); }
        }

        private void OnReleaseShader(IntPtr user, UIntPtr shader)
        {
            try { _compositor.ReleaseShader((int)shader); }
            catch (Exception e) { Debug.LogError("[CuRmlGUI] ReleaseShader failed: " + e); }
        }

        private void OnElementEvent(IntPtr user, IntPtr eventType, IntPtr elementId)
        {
            try
            {
                // 原生指针仅在本次回调内有效，必须立即解码为托管字符串。
                ElementEvent?.Invoke(Utf8.FromPtr(eventType), Utf8.FromPtr(elementId));
            }
            catch (Exception e)
            {
                Debug.LogError("[CuRmlGUI] Event dispatch failed: " + e);
            }
        }

        // ------------------------------------------------------------------ Dispose

        private void ThrowIfDisposed()
        {
            if (_disposed) throw new ObjectDisposedException(nameof(WebGuiView));
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            DisableGpuGlass();

            if (_ctx != IntPtr.Zero)
            {
                NativeMethods.wg_context_destroy(_ctx);
                _ctx = IntPtr.Zero;
            }

            _compositor.Dispose();

            if (_texture != null)
            {
                UnityEngine.Object.Destroy(_texture);
                _texture = null;
            }
            if (_staging != null)
            {
                UnityEngine.Object.Destroy(_staging);
                _staging = null;
            }
        }
    }
}
