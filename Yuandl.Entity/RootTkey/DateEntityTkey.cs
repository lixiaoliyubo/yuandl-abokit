using SqlSugar;

namespace Yuandl.Entity.RootTkey;

/// <summary>
/// 带自增主键与审计字段的实体基类。
/// </summary>
/// <remarks>
/// <para>
/// 逐行搬运自旧工程 <c>E:\开发工具集\Yuandl.Entity\RootTkey\DateEntityTkey.cs</c>
/// （<c>SqlSugar</c> 映射 + 审计字段，无 WPF 依赖）。
/// </para>
/// <para>
/// <b>刻意保留</b>旧版的全部 <see cref="SugarColumnAttribute"/> 取值，包括
/// <c>CreateTime</c> 的 <c>IsNullable = false</c>（.NET 侧为 <c>DateTime</c> 值类型，
/// 字段初始值为 <c>DateTime.Now</c>）与 <c>ModifyTime</c> 的
/// <c>IsOnlyIgnoreInsert = true</c>。这些取值决定 CodeFirst 建表 DDL，
/// 改动会改变落库表结构。
/// </para>
/// </remarks>
/// <typeparam name="Tkey">主键类型，须可比较。</typeparam>
public class DateEntityTkey<Tkey> where Tkey : IEquatable<Tkey>
{
    /// <summary>
    /// ID
    /// </summary>
    [SugarColumn(IsNullable = false, IsPrimaryKey = true, IsIdentity = true)]//
    public Tkey Id { get; set; } = default!;

    /// <summary>
    /// 创建人
    /// </summary>
    [SugarColumn(ColumnDataType = "nvarchar", Length = 100, IsNullable = true, ColumnDescription = "创建人")]
    public string? CreateBy { get; set; }

    /// <summary>
    /// 创建时间
    /// </summary>
    [SugarColumn(IsNullable = false, ColumnDescription = "创建时间")]
    public DateTime CreateTime { get; set; } = DateTime.Now;

    /// <summary>
    /// 修改人
    /// </summary>
    [SugarColumn(ColumnDataType = "nvarchar", Length = 100, IsNullable = true, ColumnDescription = "更新者")]
    public string? ModifyBy { get; set; }

    /// <summary>
    /// 修改时间
    /// </summary>
    [SugarColumn(IsNullable = true, ColumnDescription = "更新时间", IsOnlyIgnoreInsert = true)]
    public DateTime? ModifyTime { get; set; }
}
