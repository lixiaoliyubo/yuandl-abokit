// 【模块】src/Yuandl.Entity/Models/DatabaseSyncInfo.cs
// 【性质】数据实体层（数据库/服务共用模型）
using SqlSugar;
using Yuandl.Entity.RootTkey;

namespace Yuandl.Entity.Models;

/// <summary>
/// 数据库同步任务信息表 - 存储数据库同步任务的配置信息
/// </summary>
/// <remarks>
/// <para>
/// 表名、列类型与长度**逐项保留**（决定 CodeFirst 建表 DDL 与既有 SQLite 库的兼容性）。
/// </para>
/// <para>
/// <see cref="LastSyncTime"/>、<see cref="StartTime"/>、
/// <see cref="EndTime"/> 三个可空字段显式标注 <c>IsNullable = true</c>。
/// </para>
/// <para>
/// SqlSugar 对「未显式标注 <c>IsNullable</c>」的列一律按
/// <c>NOT NULL</c> 建表。三个字段在 C# 侧本就是 <c>DateTime?</c> / <c>TimeSpan?</c>，且
/// <c>DatabaseSyncConfig.Write</c> 会写入 null，补标注只是<b>让 DDL 与类型声明一致</b>，
/// 不改任何业务语义。
/// </para>
/// </remarks>
[SugarTable("DatabaseSync_Info")]
public class DatabaseSyncInfo : DateEntityTkey<int>
{
    /// <summary>
    /// 任务名称
    /// </summary>
    [SugarColumn(Length = 200)]
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// 任务描述
    /// </summary>
    [SugarColumn(Length = 500, IsNullable = true)]
    public string? Description { get; set; }

    /// <summary>
    /// 源数据库配置（JSON格式存储）
    /// </summary>
    [SugarColumn(ColumnDataType = "text", IsNullable = true)]
    public string? SourceDatabaseConfig { get; set; }

    /// <summary>
    /// 目标数据库配置（JSON格式存储）
    /// </summary>
    [SugarColumn(ColumnDataType = "text", IsNullable = true)]
    public string? TargetDatabaseConfig { get; set; }

    /// <summary>
    /// 同步模式：Once/Continuous/Scheduled
    /// </summary>
    [SugarColumn(Length = 50)]
    public string SyncMode { get; set; } = "Once";

    /// <summary>
    /// 同步内容：SchemaOnly/DataOnly/SchemaAndData
    /// </summary>
    [SugarColumn(Length = 50)]
    public string SyncContent { get; set; } = "SchemaAndData";

    /// <summary>
    /// 包含的表列表（JSON格式存储）
    /// </summary>
    [SugarColumn(ColumnDataType = "text", IsNullable = true)]
    public string? Tables { get; set; }

    /// <summary>
    /// 排除的表列表（JSON格式存储）
    /// </summary>
    [SugarColumn(ColumnDataType = "text", IsNullable = true)]
    public string? ExcludeTables { get; set; }

    /// <summary>
    /// 批量大小
    /// </summary>
    public int BatchSize { get; set; } = 1000;

    /// <summary>
    /// 间隔分钟数（用于定时同步）
    /// </summary>
    public int IntervalMinutes { get; set; } = 60;

    /// <summary>
    /// 是否启用
    /// </summary>
    public bool IsEnabled { get; set; } = true;

    /// <summary>
    /// 最后同步时间
    /// </summary>
    /// <remarks>
    /// 显式标注 <c>IsNullable = true</c>（未标注 → DDL 生成 NOT NULL，无法写入 null）。
    /// </remarks>
    [SugarColumn(IsNullable = true)]
    public DateTime? LastSyncTime { get; set; }

    /// <summary>
    /// 计划开始时间
    /// </summary>
    /// <remarks>
    /// 显式标注 <c>IsNullable = true</c>（同上）。
    /// </remarks>
    [SugarColumn(IsNullable = true)]
    public TimeSpan? StartTime { get; set; }

    /// <summary>
    /// 计划结束时间
    /// </summary>
    /// <remarks>
    /// 显式标注 <c>IsNullable = true</c>（同上）。
    /// </remarks>
    [SugarColumn(IsNullable = true)]
    public TimeSpan? EndTime { get; set; }
}
