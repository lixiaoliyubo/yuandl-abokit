namespace Yuandl.Entity.ExtModels;

/// <summary>
/// 数据库表差异信息
/// </summary>
/// <remarks>
/// 逐行搬运自旧工程 <c>E:\开发工具集\Yuandl.Entity\ExtModels\DatabaseSync.cs</c>。
/// <b>差异（已登记）</b>：非空引用类型补 <c>= string.Empty;</c> 初始值以消除
/// <c>Nullable</c> 编译器的 CS8618 告警（旧版为 <c>null</c>，但该 DTO 的字符串字段
/// 均由差异对比服务赋值后才被读取）。
/// </remarks>
public class TableDifference
{
    /// <summary>
    /// 表名
    /// </summary>
    public string TableName { get; set; } = string.Empty;

    /// <summary>
    /// 状态（新增、删除、相同）
    /// </summary>
    public string Status { get; set; } = string.Empty;

    /// <summary>
    /// 差异详情
    /// </summary>
    public string DifferenceDetails { get; set; } = string.Empty;

    /// <summary>
    /// 字段差异列表
    /// </summary>
    public List<ColumnDifference> ColumnDifferences { get; set; }

    /// <summary>
    /// 构造函数
    /// </summary>
    public TableDifference()
    {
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
    /// 状态（新增、删除、修改、相同）
    /// </summary>
    public string Status { get; set; } = string.Empty;

    /// <summary>
    /// 差异详情
    /// </summary>
    public string DifferenceDetails { get; set; } = string.Empty;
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
    /// 差异统计摘要
    /// </summary>
    public string DifferenceSummary { get; set; } = string.Empty;

    /// <summary>
    /// 表差异列表
    /// </summary>
    public List<TableDifference> TableDifferences { get; set; }

    /// <summary>
    /// 构造函数
    /// </summary>
    public ComparisonResult()
    {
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
