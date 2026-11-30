// 【模块】src/Yuandl.Entity/Enums/DatabaseSync/SyncEnums.cs
// 【性质】数据实体层（数据库/服务共用模型）
namespace Yuandl.Entity.Enums.DatabaseSync;

/// <summary>
/// 同步模式枚举
/// 定义同步执行方式
/// </summary>
public enum SyncModeEnum
{
    /// <summary>
    /// 只执行一次同步
    /// </summary>
    Once = 0,

    /// <summary>
    /// 定时同步
    /// </summary>
    Scheduled = 1
}

/// <summary>
/// 同步状态枚举
/// 表示当前同步任务的状态
/// </summary>
public enum SyncStatusEnum
{
    /// <summary>
    /// 等待中
    /// </summary>
    Waiting = 0,

    /// <summary>
    /// 正在同步
    /// </summary>
    Syncing = 1,

    /// <summary>
    /// 同步完成
    /// </summary>
    Completed = 2,

    /// <summary>
    /// 同步失败
    /// </summary>
    Failed = 3,

    /// <summary>
    /// 已取消
    /// </summary>
    Cancelled = 4
}

/// <summary>
/// 同步内容类型
/// 定义要同步的内容
/// </summary>
public enum SyncContentTypeEnum
{
    /// <summary>
    /// 仅表结构
    /// </summary>
    SchemaOnly = 0,

    /// <summary>
    /// 仅数据
    /// </summary>
    DataOnly = 1,

    /// <summary>
    /// 表结构和数据
    /// </summary>
    SchemaAndData = 2
}
