// 【模块】Yuandl.Entity/Models/FavoriteTool_Info.cs
// 【性质】数据实体层（数据库/服务共用模型）
using SqlSugar;
using Yuandl.Entity.RootTkey;

namespace Yuandl.Entity.Models;

/// <summary>
/// 首页收藏工具表 —— 「常用工具」区的唯一数据来源。
/// </summary>
/// <remarks>
/// <para>
/// 收藏键是**前端路由**（如 <c>/encoding/base64</c>）：标题 / 描述 / 图标全部由前端按路由从
/// <c>navigation/menu.ts</c> + <c>routeTitles</c> + <c>homeCardDesc</c> 解析，
/// 库里**不存任何界面文案** —— 切语言、改文案都不需要动数据。
/// </para>
/// <para>
/// 与旧 <c>NavigationCard</c> 的分工：那张表混着旧页面类名、Fluent 图标名与启用位，
/// 收藏语义被埋在里面；本表（用户 2026-11-16 定）只装「路由 + 排序 + 快捷键」三件事。
/// </para>
/// </remarks>
[SugarTable("FavoriteTool_Info")]
[SugarIndex("uk_favorite_tool_route", nameof(Route), OrderByType.Asc, true)]
public class FavoriteToolInfo : DateEntityTkey<int>
{
    /// <summary>
    /// 前端路由路径，如 <c>/encoding/base64</c> —— 收藏键（唯一索引）。
    /// </summary>
    [SugarColumn(ColumnDataType = "nvarchar", Length = 255, IsNullable = false, ColumnDescription = "路由")]
    public string Route { get; set; } = string.Empty;

    /// <summary>
    /// 展示顺序：值小的排前面（首页按它升序、再按主键升序）。
    /// </summary>
    [SugarColumn(IsNullable = false, ColumnDescription = "排序")]
    public int Rank { get; set; }

    /// <summary>
    /// 快捷键配置的**原始 JSON 文本**（空值写作 <c>{}</c>）。
    /// </summary>
    /// <remarks>
    /// 形态与 <c>NavigationCard.Shortcut</c> 一致（PascalCase：
    /// <c>{"Win":false,"Ctrl":true,"Alt":false,"Shift":false,"Code":68,"Key":""}</c>），
    /// 解析与生成统一走宿主 <c>HotkeyCode</c>，保证与全局热键匹配值逐字一致。
    /// </remarks>
    [SugarColumn(ColumnDataType = "varchar", Length = 4000, IsNullable = false, ColumnDescription = "快捷键配置")]
    public string Shortcut { get; set; } = "{}";

    /// <summary>
    /// 全局快捷键的文本键（如 <c>Ctrl + D</c>）；<see langword="null"/> 表示未设热键。
    /// </summary>
    [SugarColumn(ColumnDataType = "varchar", Length = 200, IsNullable = true, ColumnDescription = "热键文本")]
    public string? KeyboardValue { get; set; }
}
