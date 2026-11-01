// 【模块】Yuandl.Entity/Models/AiPrompt_Info.cs
// 【性质】数据实体层（数据库/服务共用模型）
using SqlSugar;
using Yuandl.Entity.RootTkey;

namespace Yuandl.Entity.Models;

/// <summary>
/// AI 提示词模板（清单 ④.47）—— 可复用的一段提示词。
/// </summary>
/// <remarks>
/// <para>
/// <b>存哪</b>：走 <c>data</c> 域的通用 CRUD（与书签 / 常量颜色同一条路），
/// 因此宿主侧不需要专门的 Service，只在
/// <c>AppTableRegistry</c> 里登记一行即可。
/// </para>
/// <para>
/// 🔴 <b>远程库需先执行</b> <c>docs/sql/2026-10-29-ai-prompt.sql</c>
/// （新工程不对生产库做 DDL）；本地覆盖模式（SQLite）由
/// <c>InitTablesIfLocal</c> 自动建表。
/// </para>
/// <para>
/// <b>正文里的占位符</b>用 <c>{{name}}</c> 形式（不用 <c>{name}</c>：后者是
/// vue-i18n 的保留语法，词条里出现会直接炸页面，模板里出现则容易被新人误以为能自动替换）。
/// </para>
/// </remarks>
public class AiPrompt_Info : DateEntityTkey<int>
{
    /// <summary>
    /// 模板名（用户可读，全局唯一由应用层保证）。
    /// </summary>
    [SugarColumn(ColumnDataType = "nvarchar", Length = 100, IsNullable = false)]
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// 分类（自由文本，如「代码审查」「SQL」「文案」；空串 = 未分类）。
    /// </summary>
    [SugarColumn(ColumnDataType = "nvarchar", Length = 50, IsNullable = false)]
    public string Category { get; set; } = string.Empty;

    /// <summary>
    /// 提示词正文（含 <c>{{占位符}}</c>）。
    /// </summary>
    [SugarColumn(IsNullable = false, ColumnDataType = "text")]
    public string Content { get; set; } = string.Empty;

    /// <summary>
    /// 备注：说明这条模板适合什么场景。
    /// </summary>
    [SugarColumn(ColumnDataType = "nvarchar", Length = 500, IsNullable = false)]
    public string Description { get; set; } = string.Empty;

    /// <summary>
    /// 标签（英文逗号分隔，便于筛选）。
    /// </summary>
    [SugarColumn(ColumnDataType = "nvarchar", Length = 200, IsNullable = false)]
    public string Tags { get; set; } = string.Empty;

    /// <summary>
    /// 使用次数（每次「复制正文」或「填入 AI 页」时 +1，用于排序常用模板）。
    /// </summary>
    [SugarColumn(IsNullable = false)]
    public int UseCount { get; set; }

    /// <summary>
    /// 最近一次使用时间（本地挂钟，非 UTC）。
    /// </summary>
    [SugarColumn(IsNullable = true)]
    public DateTime? LastUsedTime { get; set; }
}
