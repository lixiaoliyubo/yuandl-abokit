// 【模块】src/Yuandl.Entity/Models/Color_Info.cs
// 【性质】数据实体层（数据库/服务共用模型）
using SqlSugar;
using Yuandl.Entity.RootTkey;

namespace Yuandl.Entity.Models;

/// <summary>
/// 颜色信息模型 —— 存储用户收藏的颜色代码。
/// </summary>
/// <remarks>
/// <para>
/// 远程库 <c>Color_Info</c> 目前 **0 行**（用户还没收藏过颜色）。
/// </para>
/// <para>
/// 类名带下划线是历史遗留（默认表名 = 类名 = <c>Color_Info</c>），**不要重命名** ——
/// 一改表名就找不到远程已有表。
/// </para>
/// </remarks>
public class Color_Info : DateEntityTkey<int>
{
    /// <summary>
    /// 颜色代码（十六进制格式，如 <c>#FF0000</c>）。
    /// </summary>
    [SugarColumn(ColumnDataType = "nvarchar", Length = 255, IsNullable = false)]
    public string ColorCode { get; set; } = string.Empty;
}
