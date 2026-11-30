// 【模块】src/Yuandl.Services/Gif/ITargetDeviceContext.cs
// 【宿主内部】支撑层，未发现桥接类直接引用（供宿主其它模块使用）
using System.Drawing;

#nullable disable

namespace Yuandl.Services.Gif;


/// <summary>
/// GIF 帧渲染的目标绘制上下文抽象：向外提供设备上下文句柄与目标位图，释放时回收 GDI 资源。
/// </summary>
public interface ITargetDeviceContext : IDisposable
{
    IntPtr GetDc();

    Bitmap GetBitmap();
}
