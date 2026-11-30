// 【模块】src/Yuandl.Entity/Enums/CheckedTypeEnum.cs
// 【性质】数据实体层（数据库/服务共用模型）
namespace Yuandl.Entity.Enums;

/// <summary>
/// 复选项的过滤类型。
/// </summary>
/// <remarks>
/// <b>枚举值顺序不可改</b>：远程库 <c>CheckedItem.FilterType</c> 是 <c>int</c>，落库的是序号。
/// </remarks>
public enum CheckedTypeEnum
{
    /// <summary>
    /// 无特定用途。
    /// </summary>
    None,

    /// <summary>
    /// 文件搜索的「过滤目录」。
    /// </summary>
    FilterDir,
}
