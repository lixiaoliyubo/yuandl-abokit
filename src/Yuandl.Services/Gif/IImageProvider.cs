// 【模块】src/Yuandl.Services/Gif/IImageProvider.cs
// 【宿主内部】支撑层，未发现桥接类直接引用（供宿主其它模块使用）
using System.Drawing;
#nullable disable

namespace Yuandl.Services.Gif;

/// <summary>
/// Provides images.
/// Must provide in 32-bpp RGB.
/// </summary>
public interface IImageProvider : IDisposable
{
    /// <summary>
    /// Capture an image.
    /// </summary>
    Bitmap Capture();

    /// <summary>
    /// Height of Captured image.
    /// </summary>
    int Height { get; }

    /// <summary>
    /// Width of Captured image.
    /// </summary>
    int Width { get; }
}
