using System.Collections.Generic;
using System.IO;

namespace CuRmlGUI.UiSkin
{
    /// <summary>
    /// 暂停菜单图标（开发期离线生成，作为**二进制资源**嵌入 DLL）。
    /// <para>
    /// 为什么不用 PNG 文件：游戏内实测 <c>SKBitmap.Decode(路径)</c> 对其中两张图返回 null
    /// （同一批文件在离屏环境能解），于是改成运行时不读文件、不解码——直接给原始像素。
    /// </para>
    /// <para>
    /// 为什么不用 base64 常量：源码里塞大段编码串会被安全软件当成「混淆/打包」特征（已被火绒误报过）。
    /// 这里用 <c>EmbeddedResource</c> 存 <c>assets/icons/&lt;name&gt;.rgba</c>。
    /// </para>
    /// <para>
    /// 生成方式（离线）：游戏 Sprite 40×40 → 只保留中心图形（按半径丢掉外圈白描边）
    /// → 3× 临近放大到 120×120（像素风硬边，不用双线性）→ 直通 RGBA（非预乘）字节。
    /// </para>
    /// </summary>
    internal static class IconAssets
    {
        /// <summary>图标边长（像素）。游戏里按钮是 120×120 UI 单位，1:1 对齐。</summary>
        internal const int Size = 120;

        /// <summary>跟随鼠标的光斑贴图边长。</summary>
        internal const int SpotSize = 256;

        /// <summary>每张图标的边长（按内嵌资源长度反推：sqrt(bytes/4)）。</summary>
        internal static int SizeOf(string name)
        {
            byte[] data = Load(name);
            if (data == null || data.Length < 4) return Size;
            int n = (int)System.Math.Sqrt(data.Length / 4);
            return n > 0 ? n : Size;
        }

        private static readonly Dictionary<string, byte[]> Cache = new Dictionary<string, byte[]>();

        /// <summary>按名字取图标 RGBA 字节：return / suicide / settings / exit（Tutorial 用 exit）。</summary>
        internal static byte[] Load(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;

            lock (Cache)
            {
                if (Cache.TryGetValue(name, out var cached)) return cached;
                byte[] data = Read("icons." + name + ".rgba");
                Cache[name] = data;
                return data;
            }
        }

        private static byte[] Read(string logicalName)
        {
            var asm = typeof(IconAssets).Assembly;
            using (var stream = asm.GetManifestResourceStream(logicalName))
            {
                if (stream == null || stream.Length <= 0) return null;

                var buffer = new byte[stream.Length];
                int read = 0;
                while (read < buffer.Length)
                {
                    int n = stream.Read(buffer, read, buffer.Length - read);
                    if (n <= 0) break;
                    read += n;
                }
                return read == buffer.Length ? buffer : null;
            }
        }
    }
}
