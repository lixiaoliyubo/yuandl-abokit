using Yuandl.Common.Helper;
using Yuandl.Entity.Enums.DatabaseSync;

namespace Yuandl.Entity.Models.DatabaseSync;

/// <summary>
/// 数据库同步配置
/// 定义同步任务的详细配置信息
/// </summary>
/// <remarks>
/// <para>
/// 搬运自旧工程 <c>E:\开发工具集\Yuandl.Entity\VMModel\DatabaseSync\DatabaseSyncConfig.cs</c>。
/// <see cref="Read"/> / <see cref="Write"/> 的转换逻辑（含 AES 加解密、JSON 时间格式）
/// <b>逐行保留</b>。
/// </para>
/// <para>
/// <b>差异（已登记，结构性）</b>：与 <see cref="DatabaseConnectionConfig"/> 同理，
/// 去掉 <c>ObservableObject</c> 基类与 <c>[ObservableProperty]</c>，改为普通自动属性
/// （新架构下界面状态归 Vue，宿主侧只当 DTO 用，服务层全文未订阅 <c>PropertyChanged</c>）。
/// 属性名、类型与默认值**逐项保留**。
/// </para>
/// </remarks>
public class DatabaseSyncConfig
{
    /// <summary>
    /// 同步任务 ID
    /// </summary>
    public int Id { get; set; }

    /// <summary>
    /// 同步任务名称
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// 同步任务描述
    /// </summary>
    public string? Description { get; set; }

    /// <summary>
    /// 源数据库连接配置
    /// </summary>
    public DatabaseConnectionConfig SourceDatabase { get; set; } = new();

    /// <summary>
    /// 目标数据库连接配置
    /// </summary>
    public DatabaseConnectionConfig TargetDatabase { get; set; } = new();

    /// <summary>
    /// 同步模式（一次执行或定时同步）
    /// </summary>
    public SyncModeEnum SyncMode { get; set; } = SyncModeEnum.Once;

    /// <summary>
    /// 同步内容类型（结构、数据或两者）
    /// </summary>
    public SyncContentTypeEnum SyncContent { get; set; } = SyncContentTypeEnum.SchemaAndData;

    /// <summary>
    /// 是否强制重建：勾选后同步结构时先删除目标表再重新创建
    /// </summary>
    public bool ForceRebuild { get; set; }

    /// <summary>
    /// 定时同步间隔（分钟）
    /// </summary>
    public int IntervalMinutes { get; set; } = 60;

    /// <summary>
    /// 定时同步开始时间（为空表示立即开始）
    /// </summary>
    public TimeSpan? StartTime { get; set; }

    /// <summary>
    /// 定时同步结束时间（为空表示不限制）
    /// </summary>
    public TimeSpan? EndTime { get; set; }

    /// <summary>
    /// 要同步的表名列表（为空表示同步所有表）
    /// </summary>
    public List<string> Tables { get; set; } = new();

    /// <summary>
    /// 要排除的表名列表
    /// </summary>
    public List<string> ExcludeTables { get; set; } = new();

    /// <summary>
    /// 是否启用主键冲突处理
    /// </summary>
    public bool HandlePrimaryKeyConflict { get; set; } = true;

    /// <summary>
    /// 冲突处理策略（0=跳过，1=覆盖，2=报错）
    /// </summary>
    public int ConflictResolutionStrategy { get; set; } = 1;

    /// <summary>
    /// 是否启用事务
    /// </summary>
    public bool UseTransaction { get; set; } = true;

    /// <summary>
    /// 批量提交大小（0 表示不分批）
    /// </summary>
    public int BatchSize { get; set; } = 1000;

    /// <summary>
    /// 是否启用
    /// </summary>
    public bool IsEnabled { get; set; } = true;

    /// <summary>
    /// 创建时间
    /// </summary>
    public DateTime CreateTime { get; set; } = DateTime.Now;

    /// <summary>
    /// 修改时间
    /// </summary>
    public DateTime? ModifyTime { get; set; }

    /// <summary>
    /// 上次同步时间
    /// </summary>
    public DateTime? LastSyncTime { get; set; }

    /// <summary>
    /// 下次同步时间
    /// </summary>
    public DateTime? NextSyncTime { get; set; }

    /// <summary>
    /// 同步状态
    /// </summary>
    public SyncStatusEnum Status { get; set; } = SyncStatusEnum.Waiting;

    /// <summary>
    /// 同步状态（派生：是否正在同步）
    /// </summary>
    public bool IsSyncing => Status == SyncStatusEnum.Syncing;

    #region 转换方法
    /// <summary>
    /// 从数据库实体读取数据到当前配置
    /// </summary>
    /// <param name="info">数据库实体</param>
    public void Read(Models.DatabaseSyncInfo info)
    {
        if (info == null)
        {
            return;
        }

        Id = info.Id;
        Name = info.Name;
        Description = info.Description;
        // 解密源数据库配置
        string sourceJson = AesHelper.DecryptData(info.SourceDatabaseConfig ?? "{}");
        SourceDatabase = sourceJson.ToObject<DatabaseConnectionConfig>() ?? new DatabaseConnectionConfig();
        // 解密目标数据库配置
        string targetJson = AesHelper.DecryptData(info.TargetDatabaseConfig ?? "{}");
        TargetDatabase = targetJson.ToObject<DatabaseConnectionConfig>() ?? new DatabaseConnectionConfig();
        SyncMode = (SyncModeEnum)Enum.Parse(typeof(SyncModeEnum), info.SyncMode);
        SyncContent = (SyncContentTypeEnum)Enum.Parse(typeof(SyncContentTypeEnum), info.SyncContent);
        Tables = (info.Tables ?? "[]").ToObject<List<string>>() ?? new List<string>();
        ExcludeTables = (info.ExcludeTables ?? "[]").ToObject<List<string>>() ?? new List<string>();
        BatchSize = info.BatchSize;
        IntervalMinutes = info.IntervalMinutes;
        IsEnabled = info.IsEnabled;
        LastSyncTime = info.LastSyncTime;
        StartTime = info.StartTime;
        EndTime = info.EndTime;
        CreateTime = info.CreateTime;
    }

    /// <summary>
    /// 将当前配置数据写入到数据库实体
    /// </summary>
    /// <param name="info">数据库实体</param>
    public void Write(Models.DatabaseSyncInfo info)
    {
        if (info == null)
        {
            return;
        }

        info.Id = Id;
        info.Name = Name;
        info.Description = Description;
        // 加密源数据库配置
        info.SourceDatabaseConfig = AesHelper.EncryptData(SourceDatabase.ToJson());
        // 加密目标数据库配置
        info.TargetDatabaseConfig = AesHelper.EncryptData(TargetDatabase.ToJson());
        info.SyncMode = SyncMode.ToString();
        info.SyncContent = SyncContent.ToString();
        info.Tables = Tables.Count > 0 ? Tables.ToJson() : null;
        info.ExcludeTables = ExcludeTables.Count > 0 ? ExcludeTables.ToJson() : null;
        info.BatchSize = BatchSize;
        info.IntervalMinutes = IntervalMinutes;
        info.IsEnabled = IsEnabled;
        info.LastSyncTime = LastSyncTime;
        info.StartTime = StartTime;
        info.EndTime = EndTime;
        info.CreateTime = CreateTime;
    }
    #endregion
}
