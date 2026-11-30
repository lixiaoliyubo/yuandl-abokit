// 【模块】src/Yuandl.Services/DatabaseSync/BaseConnectionStringParser.cs
// 【前端入口】经宿主桥接 NativeBridge.DatabaseSync 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
using Yuandl.Entity.Enums.DatabaseSync;
using Yuandl.Entity.Models.DatabaseSync;
using Yuandl.Services.DatabaseSync.BackupProviders;

namespace Yuandl.Services.DatabaseSync;

/// <summary>
/// 连接字符串解析器工厂
/// 按 DatabaseTypeEnum 注册并分发对应数据库类型的解析器
/// 各 BackupProvider 类实现 IDatabaseBackup（含连接字符串解析能力），工厂直接使用 provider 实例
/// </summary>
public static class ConnectionStringParserFactory
{
    /// <summary>
    /// 各数据库类型对应的解析器实例缓存（使用 provider 类实例，仅用于解析连接字符串）
    /// </summary>
    private static readonly Dictionary<DatabaseTypeEnum, IDatabaseBackup> Parsers = new()
    {
        [DatabaseTypeEnum.MySQL] = new MySqlBackupProvider(),
        [DatabaseTypeEnum.SQLServer] = new SqlServerBackupProvider(),
        [DatabaseTypeEnum.Oracle] = new OracleBackupProvider(),
        [DatabaseTypeEnum.PostgreSQL] = new PostgreSqlBackupProvider(),
        [DatabaseTypeEnum.SQLite] = new SqliteBackupProvider(),
        [DatabaseTypeEnum.Access] = new AccessBackupProvider()
    };

    /// <summary>
    /// 根据数据库类型获取对应的连接字符串解析器
    /// </summary>
    /// <param name="databaseType">数据库类型</param>
    /// <returns>连接字符串解析器实例</returns>
    public static IDatabaseBackup GetParser(DatabaseTypeEnum databaseType)
    {
        if (Parsers.TryGetValue(databaseType, out var parser))
            return parser;

        // 不支持的数据库类型：只回词条键与参数
        throw new DbSyncException(
            "pages.databaseSync.errors.unsupportedDatabaseType",
            new Dictionary<string, string> { ["type"] = databaseType.ToString() },
            $"Unsupported database type: {databaseType}");
    }

    /// <summary>
    /// 自动识别连接字符串的数据库类型并解析
    /// 按各数据库特征关键字依次匹配（按特异性从高到低排序，避免误判）
    /// </summary>
    /// <param name="connectionString">连接字符串</param>
    /// <returns>数据库类型和解析后的连接配置</returns>
    public static (DatabaseTypeEnum dbType, DatabaseConnectionConfig config) ParseAuto(string connectionString)
    {
        // PostgreSQL URL 格式
        if (connectionString.StartsWith("postgresql://", StringComparison.OrdinalIgnoreCase) ||
            connectionString.StartsWith("postgres://", StringComparison.OrdinalIgnoreCase))
        {
            return Resolve(DatabaseTypeEnum.PostgreSQL, connectionString);
        }

        // Access：包含 Provider 关键字
        if (connectionString.Contains("Provider=", StringComparison.OrdinalIgnoreCase))
        {
            return Resolve(DatabaseTypeEnum.Access, connectionString);
        }

        // SQLite：Data Source 指向本地数据库文件（.db/.sqlite/.db3），须在 Oracle 判断之前，避免被 Data Source= 误判
        if (connectionString.Contains("Data Source=", StringComparison.OrdinalIgnoreCase) &&
            (connectionString.Contains(".db", StringComparison.OrdinalIgnoreCase) ||
             connectionString.Contains(".sqlite", StringComparison.OrdinalIgnoreCase)))
        {
            return Resolve(DatabaseTypeEnum.SQLite, connectionString);
        }

        // MySQL：Uid=/Pwd= 为其特有键名
        if (connectionString.Contains("Uid=", StringComparison.OrdinalIgnoreCase) ||
            connectionString.Contains("Pwd=", StringComparison.OrdinalIgnoreCase))
        {
            return Resolve(DatabaseTypeEnum.MySQL, connectionString);
        }

        // SQL Server：Initial Catalog= 为特有键名，或 User Id= + Database=
        if (connectionString.Contains("Initial Catalog=", StringComparison.OrdinalIgnoreCase) ||
            connectionString.Contains("User Id=", StringComparison.OrdinalIgnoreCase) &&
             connectionString.Contains("Database=", StringComparison.OrdinalIgnoreCase))
        {
            return Resolve(DatabaseTypeEnum.SQLServer, connectionString);
        }

        // Oracle：Data Source= 且不含 Server=/Host= 等其它网络数据库键名
        if (connectionString.Contains("Data Source=", StringComparison.OrdinalIgnoreCase) &&
            !connectionString.Contains("Server=", StringComparison.OrdinalIgnoreCase) &&
            !connectionString.Contains("Host=", StringComparison.OrdinalIgnoreCase))
        {
            return Resolve(DatabaseTypeEnum.Oracle, connectionString);
        }

        // PostgreSQL 键值对：Host= 或 Username=
        if (connectionString.Contains("Host=", StringComparison.OrdinalIgnoreCase) ||
            connectionString.Contains("Username=", StringComparison.OrdinalIgnoreCase))
        {
            return Resolve(DatabaseTypeEnum.PostgreSQL, connectionString);
        }

        // 默认使用 MySQL 解析器
        return Resolve(DatabaseTypeEnum.MySQL, connectionString);
    }

    /// <summary>
    /// 按指定数据库类型解析连接字符串（消除各分支重复的 GetParser + Parse 组合）
    /// </summary>
    private static (DatabaseTypeEnum dbType, DatabaseConnectionConfig config) Resolve(DatabaseTypeEnum dbType, string connectionString)
    {
        return (dbType, GetParser(dbType).Parse(connectionString));
    }
}
