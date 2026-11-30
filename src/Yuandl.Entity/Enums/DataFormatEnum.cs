// 【模块】src/Yuandl.Entity/Enums/DataFormatEnum.cs
// 【性质】数据实体层（数据库/服务共用模型）
namespace Yuandl.Entity.Enums;

/// <summary>
/// 请求体形态。
/// </summary>
/// <remarks>
/// <para>
/// 🔴 <b>数值不可改</b>：<c>Request_info.DataFormat</c> 在库里以 <see langword="int"/> 存。
/// </para>
/// </remarks>
public enum DataFormatEnum
{
    /// <summary>
    /// 无请求体。
    /// </summary>
    None = 0,

    /// <summary>
    /// <c>multipart/form-data</c>（支持文件项）。
    /// </summary>
    FormData = 1,

    /// <summary>
    /// <c>application/x-www-form-urlencoded</c>。
    /// </summary>
    XWwwFormUrlencoded = 2,

    /// <summary>
    /// 原始文本体（<c>Raw</c> 列）。
    /// </summary>
    Raw = 3,

    /// <summary>
    /// 二进制文件体（<c>BinaryFile</c> 列存绝对路径）。
    /// </summary>
    Binary = 4,
}
