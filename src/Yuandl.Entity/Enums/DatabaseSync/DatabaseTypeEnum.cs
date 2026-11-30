// 【模块】src/Yuandl.Entity/Enums/DatabaseSync/DatabaseTypeEnum.cs
// 【性质】数据实体层（数据库/服务共用模型）
namespace Yuandl.Entity.Enums.DatabaseSync;

/// <summary>
/// 数据库类型枚举
/// 支持多种数据库系统
/// </summary>
public enum DatabaseTypeEnum
{
    /// <summary>
    /// MySQL 数据库
    /// </summary>
    MySQL = 0,

    /// <summary>
    /// SQL Server 数据库
    /// </summary>
    SQLServer = 1,

    /// <summary>
    /// Oracle 数据库
    /// </summary>
    Oracle = 2,

    /// <summary>
    /// PostgreSQL 数据库
    /// </summary>
    PostgreSQL = 3,

    /// <summary>
    /// SQLite 数据库
    /// </summary>
    SQLite = 4,

    /// <summary>
    /// Access 数据库
    /// </summary>
    Access = 5
}
