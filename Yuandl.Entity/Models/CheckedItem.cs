// 【模块】Yuandl.Entity/Models/CheckedItem.cs
// 【性质】数据实体层（数据库/服务共用模型）
using SqlSugar;
using Yuandl.Entity.Enums;
using Yuandl.Entity.RootTkey;

namespace Yuandl.Entity.Models;

/// <summary>
/// 复选项模型 —— 带复选框的选项数据，支持过滤与值绑定。
/// </summary>
/// <remarks>
/// <para>
/// 新工程目前只用于「文件搜索」的过滤目录（<see cref="CheckedTypeEnum.FilterDir"/>），
/// 远程库现有 **131 行**。
/// </para>
/// <para>
/// 🔴 <b>远程列是 <c>NOT NULL</c>，写入前不得留 null</b>（README §6.47）：
/// 远程 DDL 为 <c>Content varchar(255) NOT NULL</c>、<c>Value varchar(500) NOT NULL</c>、
/// <c>IsChecked tinyint(1) NOT NULL</c>、<c>FilterType int NOT NULL</c>。
/// 实体声明刻意为 <c>IsNullable = false</c> 并给出非 null 默认值
/// （**新工程不对生产库建表**），
/// 让「实体声明」与「远程实际」一致，避免运行期才炸 <c>Column 'Content' cannot be null</c>。
/// </para>
/// </remarks>
public class CheckedItem : DateEntityTkey<int>
{
    /// <summary>
    /// 选项显示内容。
    /// </summary>
    [SugarColumn(ColumnDataType = "nvarchar", Length = 255, IsNullable = false)]
    public string Content { get; set; } = string.Empty;

    /// <summary>
    /// 是否被选中。
    /// </summary>
    [SugarColumn(IsNullable = false)]
    public bool IsChecked { get; set; } = true;

    /// <summary>
    /// 选项关联的值（远程列是 <c>varchar(500)</c>）。
    /// </summary>
    /// <remarks>
    /// 按远程实际列宽声明为 <c>string</c>；取值都是字符串（如目录路径）。
    /// </remarks>
    [SugarColumn(ColumnDataType = "nvarchar", Length = 500, IsNullable = false)]
    public string Value { get; set; } = string.Empty;

    /// <summary>
    /// 过滤类型，用于分类和筛选选项。
    /// </summary>
    [SugarColumn(IsNullable = false)]
    public CheckedTypeEnum FilterType { get; set; } = CheckedTypeEnum.None;
}
