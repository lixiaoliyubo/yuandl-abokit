
using System.Drawing;
using Yuandl.DevTools.Interop;
using Yuandl.Extensions.Interop;

#nullable disable

namespace Yuandl.DevTools.Services.Gif;


public class GdiTargetDeviceContext : ITargetDeviceContext
{
    readonly IntPtr _hdcDest, _hBitmap;

    public GdiTargetDeviceContext(IntPtr srcDc, int width, int height)
    {
        _hdcDest = NativeMethods.CreateCompatibleDC(srcDc);
        _hBitmap = NativeMethods.CreateCompatibleBitmap(srcDc, width, height);
        NativeMethods.SelectObject(_hdcDest, _hBitmap);
    }

    public void Dispose()
    {
        NativeMethods.DeleteDC(_hdcDest);
        NativeMethods.DeleteObject(_hBitmap);
    }

    public IntPtr GetDc() => _hdcDest;

    public Bitmap GetBitmap()
    {
        return Image.FromHbitmap(_hBitmap);
    }
}
