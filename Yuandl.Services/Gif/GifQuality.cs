// 【模块】Yuandl.Services/Gif/GifQuality.cs
// 【宿主内部】支撑层，未发现桥接类直接引用（供宿主其它模块使用）
namespace Yuandl.Services.Gif;

/// <summary>
/// GIF 帧的调色板量化质量。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么放在宿主而非 <c>Yuandl.Entity</c></b>：它唯一的消费者就是这套 GIF 编码器
/// （<c>GifExtensions.SaveGif</c> 选量化器）。前端用的是字符串 / 整数，不需要这个枚举 ——
/// 放进实体程序集只会让"媒体编码"这个宿主侧概念漏到共享层。
/// 命名空间归属 <c>Services.Gif</c> 与编码器保持一致。
/// </para>
/// <para>
/// ⚠️ <b>取值顺序即语义</b>（<c>Default=0, Bit8=1, Bit4=2, Grayscale=3</c>），
/// 与旧枚举逐项对应；前端若传整数，必须按这个顺序。
/// </para>
/// </remarks>
public enum GifQuality
{
    /// <summary>
    /// 交给 GDI+ 自己的 GIF 编码器（不量化，质量最差、最快）。
    /// </summary>
    Default,

    /// <summary>
    /// 八位色（255 色 + 1 透明）八叉树量化 —— **录制时默认使用它**。
    /// </summary>
    Bit8,

    /// <summary>
    /// 四位色（15 色 + 1 透明）八叉树量化。
    /// </summary>
    Bit4,

    /// <summary>
    /// 256 级灰度。
    /// </summary>
    Grayscale,
}
