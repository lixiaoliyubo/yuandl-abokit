// 【模块】src/Yuandl.Services/Gif/GifExtensions.cs
// 【宿主内部】支撑层，未发现桥接类直接引用（供宿主其它模块使用）

using System.Drawing;
using System.Drawing.Imaging;
using System.IO;

#nullable disable

namespace Yuandl.Services.Gif;

/// <summary>
/// GIF 保存相关的扩展方法（按量化质量选择调色板）。
/// </summary>
public static class GifExtensions
{
    /// <summary>
    /// 按指定质量把图像编码为 GIF 写入流。
    /// </summary>
    /// <param name="img">源图像。</param>
    /// <param name="stream">目标流（调用方负责生命周期）。</param>
    /// <param name="quality">量化质量：默认 / 灰度 / 4 位 / 8 位。</param>
    public static void SaveGif(this Image img, Stream stream, GifQuality quality)
    {
        if (quality == GifQuality.Default)
        {
            img.Save(stream, ImageFormat.Gif);
        }
        else
        {
            Quantizer quantizer;
            switch (quality)
            {
                case GifQuality.Grayscale:
                    quantizer = new GrayscaleQuantizer();
                    break;
                case GifQuality.Bit4:
                    quantizer = new OctreeQuantizer(15, 4);
                    break;
                case GifQuality.Bit8:
                default:
                    quantizer = new OctreeQuantizer(255, 4);
                    break;
            }

            using (var quantized = quantizer.Quantize(img))
            {
                quantized.Save(stream, ImageFormat.Gif);
            }
        }
    }

    /// <summary>
    /// 一次写入整段字节数组（等价于 <c>Write(array, 0, array.Length)</c>）。
    /// </summary>
    /// <param name="stream">目标文件流。</param>
    /// <param name="array">要写入的字节。</param>
    public static void Write(this FileStream stream, byte[] array)
    {
        stream.Write(array, 0, array.Length);
    }
}
