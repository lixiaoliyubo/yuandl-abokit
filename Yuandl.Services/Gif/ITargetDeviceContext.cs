using System.Drawing;

#nullable disable

namespace Yuandl.Services.Gif;


public interface ITargetDeviceContext : IDisposable
{
    IntPtr GetDc();

    Bitmap GetBitmap();
}
