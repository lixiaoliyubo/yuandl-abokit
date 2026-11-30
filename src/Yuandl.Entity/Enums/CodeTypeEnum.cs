// 【模块】src/Yuandl.Entity/Enums/CodeTypeEnum.cs
// 【性质】数据实体层（数据库/服务共用模型）
namespace Yuandl.Entity.Enums;

/// <summary>
/// 条码记录的类型：条形码 / 二维码 / 无（识别结果）。
/// </summary>
/// <remarks>
/// <para>
/// 🔴 <b>枚举值顺序不可改</b>：远程库 <c>BarCode_Info.CodeType</c> 是 <c>int NOT NULL</c>，
/// 落库的就是序号（<c>None=0</c> / <c>BarCode=1</c> / <c>QrCode=2</c>）。
/// 页面的三个标签页就是按这三个值分流的：生成条形码查 <c>BarCode</c>、
/// 生成二维码查 <c>QrCode</c>、识别查 <c>None</c>。
/// </para>
/// </remarks>
public enum CodeTypeEnum
{
    /// <summary>
    /// 无 —— 识别（解析）得到的记录用这个值。
    /// </summary>
    None,

    /// <summary>
    /// 条形码。
    /// </summary>
    BarCode,

    /// <summary>
    /// 二维码。
    /// </summary>
    QrCode,
}
