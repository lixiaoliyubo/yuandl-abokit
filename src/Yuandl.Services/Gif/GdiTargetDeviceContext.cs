// 【模块】src/Yuandl.Services/Gif/GdiTargetDeviceContext.cs
// 【宿主内部】支撑层，未发现桥接类直接引用（供宿主其它模块使用）

using System.Drawing;
using Yuandl.Platform.Interop;

#nullable disable

namespace Yuandl.Services.Gif;


/// <summary>
/// 基于 GDI 兼容位图的目标绘制上下文（用于把帧渲染到内存位图）。
/// </summary>
public class GdiTargetDeviceContext : ITargetDeviceContext
{
    /// <summary>
    /// 内存设备上下文句柄与兼容位图句柄。
    /// </summary>
    readonly IntPtr _hdcDest, _hBitmap;

    /// <summary>
    /// 创建与源设备上下文兼容的内存 DC，并选入一张同尺寸位图。
    /// </summary>
    /// <param name="srcDc">源设备上下文句柄。</param>
    /// <param name="width">位图宽度（像素）。</param>
    /// <param name="height">位图高度（像素）。</param>
    public GdiTargetDeviceContext(IntPtr srcDc, int width, int height)
    {
        _hdcDest = NativeMethods.CreateCompatibleDC(srcDc);
        _hBitmap = NativeMethods.CreateCompatibleBitmap(srcDc, width, height);
        NativeMethods.SelectObject(_hdcDest, _hBitmap);
    }

    /// <summary>
    /// 释放内存 DC 与位图句柄。
    /// </summary>
    public void Dispose()
    {
        NativeMethods.DeleteDC(_hdcDest);
        NativeMethods.DeleteObject(_hBitmap);
    }

    /// <summary>
    /// 取内存设备上下文句柄。
    /// </summary>
    /// <returns>可供 GDI 绘制使用的 HDC。</returns>
    public IntPtr GetDc() => _hdcDest;

    /// <summary>
    /// 把内存位图复制成托管 <see cref="Bitmap"/>。
    /// </summary>
    /// <returns>当前绘制结果的位图副本，调用方负责释放。</returns>
    public Bitmap GetBitmap()
    {
        return Image.FromHbitmap(_hBitmap);
    }
}
