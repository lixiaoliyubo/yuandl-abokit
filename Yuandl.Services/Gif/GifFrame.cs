// 【模块】Yuandl.Services/Gif/GifFrame.cs
// 【宿主内部】支撑层，未发现桥接类直接引用（供宿主其它模块使用）
using System.Drawing;
#nullable disable

namespace Yuandl.Services.Gif;

/// <summary>
/// GIF 合成用的一帧：位图 + 该帧显示时长。
/// </summary>
public class GifFrame
{
    /// <summary>
    /// 帧位图（非空；调用方负责在合成结束后释放）。
    /// </summary>
    public Bitmap Bitmap { get; set; }

    /// <summary>
    /// 该帧显示时长，单位毫秒。
    /// </summary>
    public int Delay { get; set; }
}
