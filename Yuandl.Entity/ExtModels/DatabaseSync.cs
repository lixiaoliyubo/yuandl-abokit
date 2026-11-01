// 【模块】Yuandl.Entity/ExtModels/DatabaseSync.cs
// 【性质】数据实体层（数据库/服务共用模型）
namespace Yuandl.Entity.ExtModels;

/// <summary>
/// 差异状态标识（宿主只回稳定标识，界面文案由前端词条渲染）。
/// </summary>
public static class DifferenceStatus
{
    /// <summary>
    /// 新增（目标有、源无）
    /// </summary>
    public const string Added = "added";

    /// <summary>
    /// 删除（源有、目标无）
    /// </summary>
    public const string Removed = "removed";

    /// <summary>
    /// 修改
    /// </summary>
    public const string Modified = "modified";

    /// <summary>
    /// 相同
    /// </summary>
    public const string Same = "same";
}

/// <summary>
/// 差异原因标识。
/// </summary>
public static class DifferenceKind
{
    /// <summary>
    /// 目标库中不存在
    /// </summary>
    public const string TargetMissing = "targetMissing";

    /// <summary>
    /// 源库中不存在
    /// </summary>
    public const string SourceMissing = "sourceMissing";

    /// <summary>
    /// 属性发生变化（明细见 <see cref="DifferenceField"/>）
    /// </summary>
    public const string Changed = "changed";
}

/// <summary>
/// 单个属性差异（源值 → 目标值）。
/// </summary>
/// <remarks>
/// <see cref="Key"/> 是稳定标识（<c>type</c> / <c>nullable</c> / <c>primaryKey</c> /
/// <c>length</c> / <c>scale</c> / <c>defaultValue</c> / <c>description</c>），
/// 前端按 <c>pages.databaseSync.compareField.&lt;key&gt;</c> 取标签。
/// </remarks>
public class DifferenceField
{
    /// <summary>
    /// 属性标识
    /// </summary>
    public string Key { get; set; } = string.Empty;

    /// <summary>
    /// 源库中的值（数据，不翻译）
    /// </summary>
    public string? Source { get; set; }

    /// <summary>
    /// 目标库中的值（数据，不翻译）
    /// </summary>
    public string? Target { get; set; }
}

/// <summary>
/// 数据库表差异信息
/// </summary>
/// <remarks>
/// 非空引用类型补 <c>= string.Empty;</c> 初始值以消除
/// <c>Nullable</c> 编译器的 CS8618 告警（该 DTO 的字符串字段
/// 均由差异对比服务赋值后才被读取）。
/// </remarks>
public class TableDifference
{
    /// <summary>
    /// 表名
    /// </summary>
    public string TableName { get; set; } = string.Empty;

    /// <summary>
    /// 状态标识（<see cref="DifferenceStatus"/>）
    /// </summary>
    public string Status { get; set; } = string.Empty;

    /// <summary>
    /// 差异原因标识（<see cref="DifferenceKind"/>）；空串表示无差异说明
    /// </summary>
    public string DetailKind { get; set; } = string.Empty;

    /// <summary>
    /// 属性差异明细（仅 <see cref="DetailKind"/> 为 <c>changed</c> 时有值）
    /// </summary>
    public List<DifferenceField> DetailFields { get; set; }

    /// <summary>
    /// 字段差异列表
    /// </summary>
    public List<ColumnDifference> ColumnDifferences { get; set; }

    /// <summary>
    /// 构造函数
    /// </summary>
    public TableDifference()
    {
        DetailFields = new List<DifferenceField>();
        ColumnDifferences = new List<ColumnDifference>();
    }
}

/// <summary>
/// 数据库字段差异信息
/// </summary>
public class ColumnDifference
{
    /// <summary>
    /// 表名
    /// </summary>
    public string TableName { get; set; } = string.Empty;

    /// <summary>
    /// 字段名
    /// </summary>
    public string ColumnName { get; set; } = string.Empty;

    /// <summary>
    /// 源数据库字段类型
    /// </summary>
    public string SourceType { get; set; } = string.Empty;

    /// <summary>
    /// 目标数据库字段类型
    /// </summary>
    public string TargetType { get; set; } = string.Empty;

    /// <summary>
    /// 状态标识（<see cref="DifferenceStatus"/>）
    /// </summary>
    public string Status { get; set; } = string.Empty;

    /// <summary>
    /// 差异原因标识（<see cref="DifferenceKind"/>）；空串表示无差异说明
    /// </summary>
    public string DetailKind { get; set; } = string.Empty;

    /// <summary>
    /// 属性差异明细（仅 <see cref="DetailKind"/> 为 <c>changed</c> 时有值）
    /// </summary>
    public List<DifferenceField> DetailFields { get; set; }

    /// <summary>
    /// 构造函数
    /// </summary>
    public ColumnDifference()
    {
        DetailFields = new List<DifferenceField>();
    }
}

/// <summary>
/// 差异统计（宿主只回计数，前端拼句）。
/// </summary>
public class DifferenceSummary
{
    /// <summary>
    /// 新增表数
    /// </summary>
    public int AddedTables { get; set; }

    /// <summary>
    /// 删除表数
    /// </summary>
    public int RemovedTables { get; set; }

    /// <summary>
    /// 修改表数
    /// </summary>
    public int ModifiedTables { get; set; }

    /// <summary>
    /// 新增字段数
    /// </summary>
    public int AddedColumns { get; set; }

    /// <summary>
    /// 删除字段数
    /// </summary>
    public int RemovedColumns { get; set; }

    /// <summary>
    /// 修改字段数
    /// </summary>
    public int ModifiedColumns { get; set; }
}

/// <summary>
/// 数据库差异对比结果
/// </summary>
public class ComparisonResult
{
    /// <summary>
    /// 源数据库信息
    /// </summary>
    public string SourceDatabaseInfo { get; set; } = string.Empty;

    /// <summary>
    /// 目标数据库信息
    /// </summary>
    public string TargetDatabaseInfo { get; set; } = string.Empty;

    /// <summary>
    /// 差异统计
    /// </summary>
    public DifferenceSummary DifferenceSummary { get; set; }

    /// <summary>
    /// 表差异列表
    /// </summary>
    public List<TableDifference> TableDifferences { get; set; }

    /// <summary>
    /// 构造函数
    /// </summary>
    public ComparisonResult()
    {
        DifferenceSummary = new DifferenceSummary();
        TableDifferences = new List<TableDifference>();
    }
}

/// <summary>
/// 同步结果
/// 记录同步任务的执行结果和统计信息
/// </summary>
public class SyncResult
{
    /// <summary>
    /// 是否成功
    /// </summary>
    public bool Success { get; set; }

    /// <summary>
    /// 错误信息
    /// </summary>
    public string? ErrorMessage { get; set; }

    /// <summary>
    /// 同步的表数量
    /// </summary>
    public int TablesSynced { get; set; }

    /// <summary>
    /// 同步的总行数
    /// </summary>
    public long TotalRowsSynced { get; set; }

    /// <summary>
    /// 开始时间
    /// </summary>
    public DateTime StartTime { get; set; }

    /// <summary>
    /// 结束时间
    /// </summary>
    public DateTime EndTime { get; set; }

    /// <summary>
    /// 耗时（秒）
    /// </summary>
    public double ElapsedSeconds => (EndTime - StartTime).TotalSeconds;
}
