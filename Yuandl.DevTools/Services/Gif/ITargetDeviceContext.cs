using System.Drawing;

#nullable disable

namespace Yuandl.DevTools.Services.Gif;


public interface ITargetDeviceContext : IDisposable
{
    IntPtr GetDc();

    Bitmap GetBitmap();
}
