// 【模块】Yuandl.Entity/Models/BookmarkInfo.cs
// 【性质】数据实体层（数据库/服务共用模型）
using SqlSugar;
using Yuandl.Entity.RootTkey;

namespace Yuandl.Entity.Models;

/// <summary>
/// 书签信息表 —— 存储用户书签的基本信息。
/// </summary>
/// <remarks>
/// <para>
/// 表名（<c>Bookmark_Info</c>）、列名与列类型逐项保留。
/// </para>
/// <para>
/// <b>列口径以远程库为准</b>（README §6.47）：远程 <c>Bookmark_Info</c> 现有 **597 行**用户数据，
/// 是书签页的权威数据源 —— 新工程早期版本曾把它改成浏览器 <c>localStorage</c>，
/// 按 D2 决策已回归远程库（`localStorage` 里若曾有测试数据，以远程为准）。
/// </para>
/// </remarks>
[SugarTable("Bookmark_Info")]
public class BookmarkInfo : DateEntityTkey<int>
{
    /// <summary>
    /// 书签名称。
    /// </summary>
    [SugarColumn(ColumnDataType = "nvarchar", Length = 500, IsNullable = false)]
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// 书签 URL 地址。
    /// </summary>
    [SugarColumn(ColumnDataType = "nvarchar", Length = 500, IsNullable = false)]
    public string Url { get; set; } = string.Empty;

    /// <summary>
    /// 书签分类 ID，关联 <see cref="BookmarkCategoryInfo"/>。
    /// </summary>
    [SugarColumn(IsNullable = false)]
    public int CategoryId { get; set; }

    /// <summary>
    /// 排序序号，用于控制书签显示顺序。
    /// </summary>
    [SugarColumn(IsNullable = false)]
    public int Sort { get; set; }

    /// <summary>
    /// 备注信息。
    /// </summary>
    [SugarColumn(ColumnDataType = "nvarchar", Length = 500, IsNullable = true)]
    public string? Remark { get; set; }

    /// <summary>
    /// 分类名称（非数据库字段，用于显示）。
    /// </summary>
    [SugarColumn(IsIgnore = true)]
    public string? CategoryName { get; set; }
}

/// <summary>
/// 书签分类表 —— 存储书签的分类信息，支持层级结构。
/// </summary>
/// <remarks>
/// 🔴 <b>本表不是 <see cref="DateEntityTkey{Tkey}"/> 的子类</b>：远程 DDL 里
/// <c>BookmarkCategory_Info</c> 只有 <c>Id / Name / Sort / ParentId / CreateTime</c> 五列，
/// **没有 <c>CreateBy</c> / <c>ModifyBy</c> / <c>ModifyTime</c>** —— 旧实体亦然，
/// 照留结构差异，不要「顺手统一」成基类。
/// </remarks>
[SugarTable("BookmarkCategory_Info")]
public class BookmarkCategoryInfo
{
    /// <summary>
    /// 分类 ID，主键，自增。
    /// </summary>
    [SugarColumn(IsNullable = false, IsPrimaryKey = true, IsIdentity = true)]
    public int Id { get; set; }

    /// <summary>
    /// 分类名称。
    /// </summary>
    [SugarColumn(ColumnDataType = "nvarchar", Length = 50, IsNullable = false)]
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// 排序序号，用于控制分类显示顺序。
    /// </summary>
    [SugarColumn(IsNullable = false)]
    public int Sort { get; set; }

    /// <summary>
    /// 父分类 ID，用于构建层级分类结构，0 表示顶级分类。
    /// </summary>
    [SugarColumn(IsNullable = false)]
    public int ParentId { get; set; }

    /// <summary>
    /// 创建时间。
    /// </summary>
    [SugarColumn(IsNullable = false)]
    public DateTime CreateTime { get; set; } = DateTime.Now;

    /// <summary>
    /// 子分类列表（非数据库字段，用于构建树形结构）。
    /// </summary>
    [SugarColumn(IsIgnore = true)]
    public List<BookmarkCategoryInfo> Children { get; set; } = [];
}
