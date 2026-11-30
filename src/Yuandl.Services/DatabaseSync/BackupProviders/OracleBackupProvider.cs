// 【模块】src/Yuandl.Services/DatabaseSync/BackupProviders/OracleBackupProvider.cs
// 【宿主内部】支撑层，未发现桥接类直接引用（供宿主其它模块使用）
using SqlSugar;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Yuandl.Common.Helper;
using Yuandl.Entity.Enums.DatabaseSync;
using Yuandl.Entity.Models.DatabaseSync;

namespace Yuandl.Services.DatabaseSync.BackupProviders;

/// <summary>
/// Oracle 数据库备份还原提供者
/// 使用 expdp/impdp.exe 数据泵工具
/// 注意：备份文件写入服务器端 DATA_PUMP_DIR 目录，不受本地目录选择影响
/// </summary>
public class OracleBackupProvider : IDatabaseBackup
{
    #region 数据库类型映射

    /// <summary>
    /// 当前 Provider 的数据库类型- C# 类型映射字典
    /// </summary>
    private static readonly Dictionary<string, Func<string, Type>> s_dbTypeMap
        = new(StringComparer.OrdinalIgnoreCase)
        {
            ["number(1)"] = _ => typeof(sbyte),
            ["number(3)"] = _ => typeof(sbyte),
            ["number(5)"] = _ => typeof(ushort),
            ["number(10)"] = _ => typeof(int),
            ["number(19)"] = _ => typeof(long),
            ["number"] = _ => typeof(decimal),
            ["binary_float"] = _ => typeof(float),
            ["binary_double"] = _ => typeof(double),
            ["char"] = _ => typeof(string),
            ["nchar"] = _ => typeof(string),
            ["varchar2"] = _ => typeof(string),
            ["nvarchar2"] = _ => typeof(string),
            ["clob"] = _ => typeof(string),
            ["nclob"] = _ => typeof(string),
            ["long"] = _ => typeof(string),
            ["date"] = _ => typeof(DateTime),
            ["timestamp"] = _ => typeof(DateTime),
            ["timestamp with time zone"] = _ => typeof(DateTimeOffset),
            ["interval year to month"] = _ => typeof(int),
            ["interval day to second"] = _ => typeof(TimeSpan),
            ["raw"] = _ => typeof(byte[]),
            ["blob"] = _ => typeof(byte[]),
            ["rowid"] = _ => typeof(string),
            ["urowid"] = _ => typeof(string),
            ["xmltype"] = _ => typeof(string)
        };

    /// <summary>
    /// 静态构造：将映射字典注册到全局类型映射注册表
    /// </summary>
    static OracleBackupProvider()
    {
        DbTypeMapper.Register(DatabaseTypeEnum.Oracle, s_dbTypeMap);
    }

    #endregion


    /// <summary>
    /// expdp 工具常见安装路径（备份与还原共用）
    /// </summary>
    private static readonly string[] OracleToolPaths =
    {
        @"C:\app\Administrator\product\19.0.0\dbhome_1\bin\expdp.exe",
        @"C:\app\Administrator\product\18.0.0\dbhome_1\bin\expdp.exe",
        @"C:\app\Administrator\product\12.2.0\dbhome_1\bin\expdp.exe",
        @"C:\Oracle\product\19.0.0\dbhome_1\bin\expdp.exe",
        @"C:\Oracle\product\18.0.0\dbhome_1\bin\expdp.exe"
    };

    /// <summary>
    /// expdp/impdp 输出错误关键字（备份与还原共用）
    /// </summary>
    private static readonly string[] OracleErrorMarkers = { "ORA-", "错误" };

    /// <summary>
    /// Oracle 标准连接字符串键（不区分大小写）
    /// </summary>
    private static readonly HashSet<string> OracleStandardKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "data source", "server", "user id", "uid",
        "password", "pwd", "integrated security",
        "connection timeout", "connect timeout"
    };

    /// <summary>
    /// SqlSugar 客户端工厂委托（由外部注入，用于 TestConnection）
    /// </summary>
    private readonly Func<DatabaseConnectionConfig, ISqlSugarClient>? _createSqlSugarClient;

    /// <summary>
    /// 构造函数 - 注入日志记录器和 SqlSugarClient 工厂委托
    /// </summary>
    /// <param name="createSqlSugarClient">SqlSugar 客户端工厂，用于连接测试；为 <c>null</c> 时相关能力不可用。</param>
    public OracleBackupProvider(Func<DatabaseConnectionConfig, ISqlSugarClient>? createSqlSugarClient = null)
    {
        _createSqlSugarClient = createSqlSugarClient;
    }

    /// <summary>
    /// 该提供者对应的数据库类型
    /// </summary>
    public DatabaseTypeEnum DatabaseType => DatabaseTypeEnum.Oracle;

    /// <summary>
    /// 备份 Oracle 数据库
    /// 使用 expdp 数据泵导出到服务器端 DATA_PUMP_DIR 目录
    /// </summary>
    /// <param name="database">连接配置（用户名/密码/主机/端口/服务名）。</param>
    /// <param name="targetDirectory">本地目标目录；数据泵写入服务器端，故此处仅作文件名参考。</param>
    /// <returns>服务器端备份文件标识，形如 <c>DATA_PUMP_DIR/xxx.dmp</c>。</returns>
    public async Task<string> BackupAsync(DatabaseConnectionConfig database, string targetDirectory)
    {
        // 生成备份文件名（expdp 写入服务器端 DATA_PUMP_DIR，targetDirectory 仅用于文件名参考）
        var backupFileName = DatabaseBackupHelper.GenerateBackupFileName(database);

        // 查找 expdp 工具路径
        var toolPath = DatabaseBackupHelper.GetToolPath("expdp", OracleToolPaths);
        var toolDir = Path.GetDirectoryName(toolPath) ?? string.Empty;

        // 构造备份命令：expdp 导出到 DATA_PUMP_DIR
        var dumpFile = Path.GetFileName(backupFileName);
        var logFile = Path.GetFileNameWithoutExtension(backupFileName) + ".log";
        var command = $"expdp {database.Username}/{database.Password}@//{database.Server}:{database.Port}/{database.Database} directory=DATA_PUMP_DIR dumpfile={dumpFile} logfile={logFile}";
        var result = await DatabaseBackupHelper.ExecuteCommandAsync(command, toolDir).ConfigureAwait(false);

        // 成功判断：无 ORA-/错误 关键字
        if (DatabaseBackupHelper.ContainsErrorMarkers(result, OracleErrorMarkers))
        {
            throw new DbSyncException(
                "pages.databaseSync.errors.backupToolFailed",
                new Dictionary<string, string> { ["detail"] = result },
                result);
        }
        // 返回服务器端路径提示（实际文件在 DATA_PUMP_DIR 目录下）
        return $"DATA_PUMP_DIR/{dumpFile}";
    }

    /// <summary>
    /// 从备份文件还原 Oracle 数据库
    /// 使用 impdp 数据泵从服务器端 DATA_PUMP_DIR 导入
    /// </summary>
    /// <param name="database">连接配置（用户名/密码/主机/端口/服务名）。</param>
    /// <param name="backupFilePath">备份文件名或其服务器端标识，仅取文件名用于 impdp 的 <c>dumpfile</c>。</param>
    public async Task RestoreAsync(DatabaseConnectionConfig database, string backupFilePath)
    {
        // 查找 expdp 工具路径（impdp 同目录）
        var toolPath = DatabaseBackupHelper.GetToolPath("expdp", OracleToolPaths);
        var toolDir = Path.GetDirectoryName(toolPath) ?? string.Empty;

        // 构造还原命令：impdp 从 DATA_PUMP_DIR 导入
        var dumpFile = Path.GetFileName(backupFilePath);
        var logFile = Path.GetFileNameWithoutExtension(backupFilePath) + "_restore.log";
        var command = $"impdp {database.Username}/{database.Password}@//{database.Server}:{database.Port}/{database.Database} directory=DATA_PUMP_DIR dumpfile={dumpFile} logfile={logFile}";
        var result = await DatabaseBackupHelper.ExecuteCommandAsync(command, toolDir).ConfigureAwait(false);

        // 成功判断：无 ORA-/错误 关键字
        if (DatabaseBackupHelper.ContainsErrorMarkers(result, OracleErrorMarkers))
        {
            throw new DbSyncException(
                "pages.databaseSync.errors.restoreToolFailed",
                new Dictionary<string, string> { ["detail"] = result },
                result);
        }
    }

    // 连接字符串解析方法（合并自 OracleConnectionStringParser）
    /// <summary>
    /// 解析 Oracle 连接字符串为连接配置
    /// </summary>
    /// <param name="connectionString">Oracle 连接字符串，支持键值对与 TNS 描述符两种写法。</param>
    /// <returns>解析结果；无法识别的键进入 <c>Options</c>，端口缺省 1521。</returns>
    public DatabaseConnectionConfig Parse(string connectionString)
    {
        var dict = DatabaseBackupHelper.ParseKeyValuePairs(connectionString);

        var config = new DatabaseConnectionConfig
        {
            DatabaseType = DatabaseTypeEnum.Oracle,
            Port = 1521,
            OriginalConnectionString = connectionString,
            Server = DatabaseBackupHelper.GetValue(dict, "Data Source", "Server") ?? string.Empty,
            Username = DatabaseBackupHelper.GetValue(dict, "User Id", "UID") ?? string.Empty,
            Password = DatabaseBackupHelper.GetValue(dict, "Password", "PWD") ?? string.Empty,
            IntegratedSecurity = DatabaseBackupHelper.GetBoolValue(dict, "Integrated Security"),
            ConnectionTimeout = DatabaseBackupHelper.GetIntValue(dict, "Connection Timeout", "Connect Timeout")
        };

        // 解析 Data Source 中的服务器和数据库
        if (!config.Server.IsNullOrEmpty())
        {
            // Oracle TNS 格式: (DESCRIPTION=(ADDRESS=(PROTOCOL=TCP)(HOST=localhost)(PORT=1521))(CONNECT_DATA=(SERVICE_NAME=ORCL)))
            if (config.Server.Contains("HOST="))
            {
                var hostMatch = Regex.Match(config.Server, @"HOST=([^)]+)");
                if (hostMatch.Success)
                    config.Server = hostMatch.Groups[1].Value;

                var portMatch = Regex.Match(config.Server, @"PORT=(\d+)");
                if (portMatch.Success && int.TryParse(portMatch.Groups[1].Value, out var port))
                    config.Port = port;

                var serviceMatch = Regex.Match(config.Server, @"SERVICE_NAME=([^)]+)");
                if (serviceMatch.Success)
                    config.Database = serviceMatch.Groups[1].Value;
            }
            else if (config.Server.Contains('/'))
            {
                // 简化格式: localhost:1521/ORCL
                var parts = config.Server.Split('/');
                config.Database = parts.Length > 1 ? parts[1] : string.Empty;

                var serverPort = parts[0].Split(':');
                config.Server = serverPort[0];
                if (serverPort.Length > 1 && int.TryParse(serverPort[1], out var port))
                    config.Port = port;
            }
        }

        // 收集额外参数到 Options
        DatabaseBackupHelper.CollectExtraOptions(dict, config, OracleStandardKeys);
        return config;
    }

    /// <summary>
    /// 根据连接配置构建 Oracle 连接字符串
    /// </summary>
    /// <param name="config">连接配置。</param>
    /// <returns>Oracle 连接字符串；主机、端口、服务名齐全时使用 TNS 描述符格式。</returns>
    public string Build(DatabaseConnectionConfig config)
    {
        // 构建 Data Source
        string dataSource;
        if (!config.Server.IsNullOrEmpty() && config.Port > 0 && !config.Database.IsNullOrEmpty())
        {
            dataSource = $"(DESCRIPTION=(ADDRESS=(PROTOCOL=TCP)(HOST={config.Server})(PORT={config.Port}))(CONNECT_DATA=(SERVICE_NAME={config.Database})))";
        }
        else if (!config.Server.IsNullOrEmpty() && !config.Database.IsNullOrEmpty())
        {
            dataSource = $"{config.Server}/{config.Database}";
        }
        else
        {
            dataSource = config.Server ?? "";
        }

        var parts = new List<string>
        {
            $"Data Source={dataSource}"
        };

        if (config.IntegratedSecurity != null)
        {
            parts.Add("Integrated Security=true");
        }
        else
        {
            if (!config.Username.IsNullOrEmpty())
                parts.Add($"User Id={config.Username}");
            if (!config.Password.IsNullOrEmpty())
                parts.Add($"Password={config.Password}");
        }

        if (config.ConnectionTimeout.HasValue)
            parts.Add($"Connection Timeout={config.ConnectionTimeout}");

        // 附加额外参数并拼接为连接字符串
        return DatabaseBackupHelper.BuildConnectionStringParts(parts, config);
    }

    // 创建表 SQL 生成方法（合并自 SqlSugarCreateTableSqlExtractor）
    /// <summary>
    /// 生成 Oracle 创建表 SQL 语句
    /// </summary>
    /// <param name="tableName">表名。</param>
    /// <param name="columns">字段定义（含类型、长度、可空、主键、注释）。</param>
    /// <param name="isCreatePrimaryKey">是否生成主键约束，默认 <see langword="true"/>。</param>
    /// <param name="tableDescription">表注释；为空则不生成 <c>COMMENT ON TABLE</c>。</param>
    /// <returns>可执行的建表脚本（建表 + 主键 + 表/字段注释，多条语句以换行分隔）。</returns>
    public string GetCreateTableSql(string tableName, List<DbColumnInfo> columns, bool isCreatePrimaryKey = true, string? tableDescription = null)
    {
        string sql = GetOracleCreateTableSqlInternal(tableName, columns);
        string? primaryKeyInfo = GenerateOraclePrimaryKeyInfo(tableName, columns, isCreatePrimaryKey);
        sql = sql.Replace("$PrimaryKey", primaryKeyInfo ?? "");

        // 添加表描述和字段描述
        var result = new StringBuilder();
        result.AppendLine(sql);
        result.AppendLine();
        AddTableDescription(result, tableName, tableDescription);
        if (!string.IsNullOrEmpty(tableDescription))
        {
            result.AppendLine();
        }
        AddColumnDescriptions(result, tableName, columns);
        return result.ToString();
    }

    /// <summary>
    /// 生成 Oracle 创建表 SQL 语句（内部方法）
    /// </summary>
    /// <param name="tableName">表名。</param>
    /// <param name="columns">字段定义列表。</param>
    /// <returns>不含主键与注释的 <c>CREATE TABLE</c> 语句，主键位置留 <c>$PrimaryKey</c> 占位符。</returns>
    private static string GetOracleCreateTableSqlInternal(string tableName, List<DbColumnInfo> columns)
    {
        var columnDefinitions = new List<string>(columns.Count);
        foreach (var item in columns)
        {
            var definition = $"\t[{item.DbColumnName}] {item.DataType}{DatabaseBackupHelper.GetColumnSize(item)} {(item.IsNullable ? "NULL" : "NOT NULL")}";
            if (item.IsIdentity)
                definition += " GENERATED BY DEFAULT AS IDENTITY";
            if (!string.IsNullOrEmpty(item.ColumnDescription))
                definition += $" -- {item.ColumnDescription}";
            columnDefinitions.Add(definition);
        }

        return $"CREATE TABLE [{tableName}](\r\n{string.Join(",\r\n", columnDefinitions)} $PrimaryKey\r\n)";
    }

    /// <summary>
    /// 生成 Oracle 主键信息 SQL 片段（使用 CONSTRAINT 命名约束）
    /// </summary>
    /// <param name="tableName">表名，用于生成 <c>PK_{表名}</c> 约束名。</param>
    /// <param name="columns">字段定义列表，取其中主键字段。</param>
    /// <param name="isCreatePrimaryKey">是否生成主键约束。</param>
    /// <returns>主键片段（形如 <c>, CONSTRAINT PK_x PRIMARY KEY (...)</c>）；无需生成时返回 <c>null</c>。</returns>
    private static string? GenerateOraclePrimaryKeyInfo(string tableName, List<DbColumnInfo> columns, bool isCreatePrimaryKey)
    {
        if (columns.Any(it => it.IsPrimarykey) && isCreatePrimaryKey)
        {
            var primaryKeyColumns = columns.Where(it => it.IsPrimarykey).Select(it => $"[{it.DbColumnName}]");
            return string.Format(", CONSTRAINT PK_{0} PRIMARY KEY ({1})", tableName, string.Join(",", primaryKeyColumns));
        }
        return null;
    }

    /// <summary>
    /// 添加表描述到 SQL 构建器（Oracle 语法：COMMENT ON TABLE）
    /// </summary>
    /// <param name="result">SQL 构建器。</param>
    /// <param name="tableName">表名。</param>
    /// <param name="tableDescription">表注释；为空时什么都不追加。</param>
    private static void AddTableDescription(StringBuilder result, string tableName, string? tableDescription)
    {
        if (string.IsNullOrEmpty(tableDescription))
            return;
        result.AppendLine($"COMMENT ON TABLE {tableName} IS '{tableDescription}';");
    }

    /// <summary>
    /// 添加字段描述到 SQL 构建器（Oracle 语法：COMMENT ON COLUMN）
    /// </summary>
    /// <param name="result">SQL 构建器。</param>
    /// <param name="tableName">表名。</param>
    /// <param name="columns">字段定义列表，仅处理带注释的字段。</param>
    private static void AddColumnDescriptions(StringBuilder result, string tableName, List<DbColumnInfo> columns)
    {
        var columnsWithDescription = columns.Where(c => !string.IsNullOrEmpty(c.ColumnDescription)).ToList();
        if (!columnsWithDescription.Any())
            return;

        foreach (var column in columnsWithDescription)
        {
            result.AppendLine($"COMMENT ON COLUMN {tableName}.{column.DbColumnName} IS '{column.ColumnDescription}';");
        }
    }
}
