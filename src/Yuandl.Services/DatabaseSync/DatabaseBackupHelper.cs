// 【模块】src/Yuandl.Services/DatabaseSync/DatabaseBackupHelper.cs
// 【宿主内部】支撑层，未发现桥接类直接引用（供宿主其它模块使用）
using SqlSugar;
using System.Diagnostics;
using System.IO;
using System.Text;
using Yuandl.Common.Helper;
using Yuandl.Entity.Enums.DatabaseSync;
using Yuandl.Entity.Models.DatabaseSync;

namespace Yuandl.Services.DatabaseSync;

/// <summary>
/// 数据库备份还原通用工具类
/// 承载各 Provider 共享的备份、命令执行、连接字符串解析、建表 SQL 辅助等静态方法，消除重复代码
/// </summary>
public static class DatabaseBackupHelper
{
    #region 备份文件与命令执行

    /// <summary>
    /// 缓存的文件名非法字符集合（避免在循环内重复调用 Path.GetInvalidFileNameChars 分配数组）
    /// </summary>
    private static readonly HashSet<char> InvalidFileNameChars = new(Path.GetInvalidFileNameChars());

    /// <summary>
    /// 将数据库名安全化为合法文件名（非法字符替换为下划线，空名兜底为 "backup"）
    /// </summary>
    /// <param name="name">原始数据库名，可为 <c>null</c> 或空白。</param>
    /// <returns>可直接用作文件名的字符串；输入为空白时返回 <c>backup</c>。</returns>
    public static string SanitizeFileName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return "backup";

        var sb = new StringBuilder(name.Length);
        foreach (var c in name)
            sb.Append(InvalidFileNameChars.Contains(c) ? '_' : c);
        return sb.ToString();
    }

    /// <summary>
    /// 生成默认备份文件名（格式：数据库名_年月日_时分秒.sql）
    /// </summary>
    /// <param name="database">数据库连接配置，取其中的数据库名。</param>
    /// <returns>形如 <c>mydb_20240101_120000.sql</c> 的文件名（不含目录）。</returns>
    public static string GenerateBackupFileName(DatabaseConnectionConfig database)
    {
        return $"{SanitizeFileName(database.Database)}_{DateTime.Now:yyyyMMdd_HHmmss}.sql";
    }

    /// <summary>
    /// 备份前的通用准备：确保目标目录存在 → 预检写入权限 → 拼接完整备份文件路径
    /// </summary>
    /// <param name="targetDirectory">备份目录绝对路径，不存在时自动创建。</param>
    /// <param name="backupFileName">备份文件名（不含目录）。</param>
    /// <returns>备份文件完整路径；目录不可写时抛出 <see cref="DbSyncException"/>。</returns>
    public static string PrepareBackupFile(string targetDirectory, string backupFileName)
    {
        if (!Directory.Exists(targetDirectory)) Directory.CreateDirectory(targetDirectory);
        EnsureDirectoryWritable(targetDirectory);
        return Path.Combine(targetDirectory, backupFileName);
    }

    /// <summary>
    /// 验证目标目录是否可写入 - 通过创建并删除一个 0 字节临时文件来检测写权限
    /// </summary>
    /// <param name="targetDirectory">要检测的目录绝对路径。</param>
    public static void EnsureDirectoryWritable(string targetDirectory)
    {
        var probeFile = Path.Combine(targetDirectory, $".backup_probe_{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllText(probeFile, string.Empty, Encoding.UTF8);
        }
        catch (UnauthorizedAccessException)
        {
            throw new DbSyncException(
                "pages.databaseSync.errors.backupDirNotWritable",
                new Dictionary<string, string> { ["path"] = targetDirectory },
                $"Directory is not writable: {targetDirectory}");
        }
        catch (IOException ex)
        {
            throw new DbSyncException(
                "pages.databaseSync.errors.backupDirWriteError",
                new Dictionary<string, string> { ["path"] = targetDirectory, ["reason"] = ex.Message },
                $"Failed to write to directory: {targetDirectory} ({ex.Message})",
                ex);
        }
        finally
        {
            if (File.Exists(probeFile))
            {
                try { File.Delete(probeFile); } catch { /* 忽略 */ }
            }
        }
    }

    /// <summary>
    /// 判断备份文件是否存在（优先判断绝对路径，相对路径再结合工作目录拼接）
    /// </summary>
    /// <param name="backupFilePath">备份文件路径，可为绝对或相对路径。</param>
    /// <param name="workingDirectory">相对路径的基准目录，可为空。</param>
    /// <returns>任一候选路径存在即返回 <c>true</c>。</returns>
    public static bool BackupFileExists(string backupFilePath, string workingDirectory)
    {
        if (File.Exists(backupFilePath)) return true;
        if (!string.IsNullOrEmpty(workingDirectory))
        {
            var combined = Path.Combine(workingDirectory, backupFilePath);
            if (File.Exists(combined)) return true;
        }
        return false;
    }

    /// <summary>
    /// 判断输出文本中是否包含指定的错误关键字（不区分大小写）
    /// </summary>
    /// <param name="output">命令的标准输出 / 标准错误原文。</param>
    /// <param name="errorMarkers">错误关键字集合，比较时忽略大小写。</param>
    /// <returns>命中任意关键字返回 <c>true</c>；输出为空返回 <c>false</c>。</returns>
    public static bool ContainsErrorMarkers(string output, string[] errorMarkers)
    {
        if (string.IsNullOrWhiteSpace(output)) return false;
        foreach (var marker in errorMarkers)
        {
            if (output.Contains(marker, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    /// <summary>
    /// 从 PATH 和常见安装路径查找命令行工具的完整路径
    /// 查找顺序：where 命令 → 常见安装路径列表 → 抛出异常
    /// </summary>
    /// <param name="toolName">可执行文件名（如 <c>mysqldump</c>），不要带路径。</param>
    /// <param name="commonPaths">常见安装路径候选列表，按顺序尝试。</param>
    /// <returns>可执行文件绝对路径。</returns>
    public static string GetToolPath(string toolName, string[] commonPaths)
    {
        var psi = new ProcessStartInfo
        {
            FileName = "where",
            Arguments = toolName,
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        using (var p = Process.Start(psi))
        {
            var path = p?.StandardOutput.ReadLine();
            if (!string.IsNullOrEmpty(path) && File.Exists(path))
            {
                return path.Trim();
            }
        }

        foreach (var path in commonPaths)
        {
            if (File.Exists(path))
            {
                return path;
            }
        }

        throw new DbSyncException(
            "pages.databaseSync.errors.toolNotFound",
            new Dictionary<string, string> { ["name"] = toolName },
            $"Command line tool not found: {toolName}");
    }

    /// <summary>
    /// 尝试使用 SqlSugar 内置 BackupDataBase 方法备份数据库（失败回落命令行）
    /// SQLite 直接复制文件（dbName 传 null），其他类型传数据库名
    /// </summary>
    /// <param name="database">数据库连接配置。</param>
    /// <param name="backupFilePath">备份文件完整路径。</param>
    /// <param name="createSqlSugarClient">SqlSugar 客户端工厂；为 <c>null</c> 时直接放弃备份。</param>
    /// <returns>SqlSugar 备份成功返回 <c>true</c>；无工厂或抛异常返回 <c>false</c>，由调用方回落命令行。</returns>
    public static bool TryBackupWithSqlSugar(
        DatabaseConnectionConfig database,
        string backupFilePath,
        Func<DatabaseConnectionConfig, ISqlSugarClient>? createSqlSugarClient)
    {
        if (createSqlSugarClient == null) return false;

        try
        {
            using var db = createSqlSugarClient(database);
            var dbName = database.DatabaseType == DatabaseTypeEnum.SQLite ? null : db.Ado.Connection.Database;
            return db.DbMaintenance.BackupDataBase(dbName, backupFilePath);
        }
        catch (Exception ex)
        {
            DbSyncLog.Warn(ex, "SqlSugar BackupDataBase 失败，回落到命令行方式");
            return false;
        }
    }

    /// <summary>
    /// 执行命令行命令并返回输出结果（通过 cmd.exe /c 执行）
    /// </summary>
    /// <param name="command">要执行的命令行文本。</param>
    /// <param name="workingDirectory">工作目录，影响相对路径解析。</param>
    /// <returns>标准输出；stderr 非空时以 <c>[stderr]</c> 段追加在尾部，无输出返回空字符串。</returns>
    public static async Task<string> ExecuteCommandAsync(string command, string workingDirectory)
    {
        // 与原 ProcessHelper.StartExE 同语义（见下方 RunProcessAsync 的说明）
        var result = await RunProcessAsync("cmd.exe", $"/c {command}", workingDirectory).ConfigureAwait(false);
        return result ?? string.Empty;
    }

    /// <summary>
    /// 启动外部进程并回收其输出。
    /// </summary>
    /// <param name="exePath">可执行文件路径或命令名。</param>
    /// <param name="param">命令行参数，可为空。</param>
    /// <param name="workingDirectory">工作目录；为空时继承宿主当前目录。</param>
    /// <returns>标准输出，stderr 非空时追加在尾部；进程无法启动时抛出 <see cref="DbSyncException"/>。</returns>
    /// <remarks>
    /// 既有顺序怪癖：先异步读完 <b>stderr</b> 再读 <b>stdout</b>
    /// （先读 stdout 在输出量大时可能死锁，此顺序是有意为之但反直觉）。
    /// 非空 stderr 会被拼成 <c>"\n错误信息:\n" + 错误</c> 追加到输出尾部。
    /// </remarks>
    private static async Task<string> RunProcessAsync(string exePath, string param = "", string? workingDirectory = null)
    {
        string output = string.Empty;
        string error = string.Empty;

        ProcessStartInfo startInfo = new ProcessStartInfo
        {
            FileName = exePath,
            Arguments = param,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            //StandardOutputEncoding = Encoding.UTF8,
            //StandardErrorEncoding = Encoding.UTF8,
            UseShellExecute = false,//是否使用操作系统shell启动
            CreateNoWindow = true
        };
        if (!workingDirectory.IsNullOrEmpty())
        {
            startInfo.WorkingDirectory = workingDirectory;
        }
        try
        {
            using Process? process = Process.Start(startInfo);

            if (process == null)
            {
                throw new DbSyncException(
                    "pages.databaseSync.errors.processStartFailed",
                    null,
                    $"Process could not be started: {exePath}");
            }

            // 读取标准输出和标准错误流
            error = await process.StandardError.ReadToEndAsync().ConfigureAwait(false);
            output = await process.StandardOutput.ReadToEndAsync().ConfigureAwait(false);

            // 先等待进程退出
            await process.WaitForExitAsync().ConfigureAwait(false);
            // 如果有错误信息，追加到输出尾部（标记用中性标识，便于定位 stderr）
            if (!error.IsNullOrEmpty())
            {
                output += "\n[stderr]\n" + error;
            }
        }
        catch (DbSyncException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new DbSyncException(
                "pages.databaseSync.errors.processStartError",
                new Dictionary<string, string> { ["reason"] = ex.Message },
                $"Failed to start process: {exePath} ({ex.Message})",
                ex);
        }

        return output;
    }

    /// <summary>
    /// 测试数据库连接是否可用（通过注入的 SqlSugarClient 工厂委托）
    /// </summary>
    /// <param name="database">数据库连接配置。</param>
    /// <param name="createSqlSugarClient">SqlSugar 客户端工厂；为 <c>null</c> 时直接返回 <c>false</c>。</param>
    /// <returns>连接检查通过返回 <c>true</c>；无工厂或抛异常返回 <c>false</c>。</returns>
    public static bool TestConnection(
        DatabaseConnectionConfig database,
        Func<DatabaseConnectionConfig, ISqlSugarClient>? createSqlSugarClient)
    {
        if (createSqlSugarClient == null) return false;
        ISqlSugarClient? db = null;
        try
        {
            db = createSqlSugarClient(database);
            db.Ado.CheckConnection();
            return true;
        }
        catch (Exception ex)
        {
            DbSyncLog.Error(ex, $"数据库连接测试失败：{database.DatabaseType} {database.Server}:{database.Port}");
            return false;
        }
        finally
        {
            db?.Dispose();
        }
    }

    #endregion

    #region 连接字符串解析

    /// <summary>
    /// 键值对连接字符串的标准分隔符（分号）
    /// </summary>
    private static readonly char[] KeyValueSeparators = { ';' };

    /// <summary>
    /// 解析键值对格式的连接字符串（支持引号包裹的值，自动去除引号）
    /// </summary>
    /// <param name="connectionString">形如 <c>Server=.;Database=db;</c> 的连接字符串。</param>
    /// <returns>键值字典，键比较不区分大小写；无 <c>key=value</c> 片段时为空字典。</returns>
    public static Dictionary<string, string> ParseKeyValuePairs(string connectionString)
    {
        var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var parts = connectionString.Split(KeyValueSeparators, StringSplitOptions.RemoveEmptyEntries);

        foreach (var part in parts)
        {
            var keyValue = part.Split('=', 2);
            if (keyValue.Length == 2)
            {
                var key = keyValue[0].Trim();
                var value = keyValue[1].Trim();

                // 移除可能的引号（单引号或双引号）
                if (value.StartsWith("'") && value.EndsWith("'"))
                    value = value[1..^1];
                else if (value.StartsWith("\"") && value.EndsWith("\""))
                    value = value[1..^1];

                dict[key] = value;
            }
        }
        return dict;
    }

    /// <summary>
    /// 从字典中按多个候选键名取值（不区分大小写）
    /// </summary>
    /// <param name="dict">已解析的连接字符串字典。</param>
    /// <param name="keys">候选键名，按顺序优先匹配。</param>
    /// <returns>第一个命中的值；全部未命中返回 <c>null</c>。</returns>
    public static string? GetValue(Dictionary<string, string> dict, params string[] keys)
    {
        foreach (var key in keys)
        {
            if (dict.TryGetValue(key, out var value))
                return value;
        }
        return null;
    }

    /// <summary>
    /// 从字典中按多个候选键名取整数值
    /// </summary>
    /// <param name="dict">已解析的连接字符串字典。</param>
    /// <param name="keys">候选键名，按顺序优先匹配。</param>
    /// <returns>解析成功返回整数值；未命中或无法解析为整数时返回 <c>null</c>。</returns>
    public static int? GetIntValue(Dictionary<string, string> dict, params string[] keys)
    {
        var value = GetValue(dict, keys);
        return value != null && int.TryParse(value, out var result) ? result : null;
    }

    /// <summary>
    /// 从字典中按多个候选键名取布尔值
    /// </summary>
    /// <param name="dict">已解析的连接字符串字典。</param>
    /// <param name="keys">候选键名，按顺序优先匹配。</param>
    /// <returns><c>true</c> / <c>false</c>；未命中或取值无法识别时返回 <c>null</c>。</returns>
    public static bool? GetBoolValue(Dictionary<string, string> dict, params string[] keys)
    {
        var value = GetValue(dict, keys);
        if (value == null) return null;

        return value.ToLower() switch
        {
            "true" or "yes" or "1" or "required" or "require" or "sspi" => true,
            "false" or "no" or "0" or "none" or "disable" => false,
            _ => null
        };
    }

    /// <summary>
    /// 将连接配置中的 Database 规范化为文件名（仅保留文件名部分）
    /// 文件型数据库（SQLite、Access）的连接字符串 Data Source 可能携带完整路径
    /// </summary>
    /// <param name="config">数据库连接配置，其 <c>Database</c> 会被就地改写为纯文件名。</param>
    public static void NormalizeDatabaseFileName(DatabaseConnectionConfig config)
    {
        if (config.Database.IsNullOrEmpty()) return;

        var fileName = Path.GetFileName(config.Database);
        if (!fileName.IsNullOrEmpty())
            config.Database = fileName;
    }

    /// <summary>
    /// 将额外参数收集到 Options 字典中（排除标准键）
    /// </summary>
    /// <param name="dict">已解析的连接字符串字典。</param>
    /// <param name="config">目标配置，非标准键会写入其 <c>Options</c>。</param>
    /// <param name="standardKeys">已识别的标准键集合，命中的键会被跳过。</param>
    public static void CollectExtraOptions(Dictionary<string, string> dict, DatabaseConnectionConfig config, ISet<string> standardKeys)
    {
        foreach (var kv in dict)
        {
            if (!standardKeys.Contains(kv.Key))
            {
                config.Options[kv.Key] = kv.Value;
            }
        }
    }

    /// <summary>
    /// 将额外参数附加到连接字符串片段并拼接为最终连接字符串
    /// </summary>
    /// <param name="parts">基础 <c>键=值</c> 片段列表，会被就地追加。</param>
    /// <param name="config">配置对象，其 <c>Options</c> 中的条目会追加到片段末尾。</param>
    /// <returns>以分号拼接的完整连接字符串。</returns>
    public static string BuildConnectionStringParts(List<string> parts, DatabaseConnectionConfig config)
    {
        foreach (var kv in config.Options)
        {
            parts.Add($"{kv.Key}={kv.Value}");
        }
        return string.Join(";", parts);
    }

    #endregion

    #region 建表 SQL 辅助

    /// <summary>
    /// 获取字段大小片段：长度 &gt; 0 时返回 (长度) 或 (长度,小数位)，否则返回空串
    /// </summary>
    /// <param name="item">列元数据，读取 <c>Length</c> 与 <c>DecimalDigits</c>。</param>
    /// <returns>形如 <c>(100)</c> / <c>(18,2)</c> 的片段；长度非正数时返回空字符串。</returns>
    public static string GetColumnSize(DbColumnInfo item)
    {
        if (item.Length <= 0)
            return string.Empty;
        return item.DecimalDigits > 0
            ? $"({item.Length},{item.DecimalDigits})"
            : $"({item.Length})";
    }

    /// <summary>
    /// 生成主键信息 SQL 片段（通用格式，MySQL/SQL Server/SQLite 使用）
    /// </summary>
    /// <param name="columns">表的所有列元数据。</param>
    /// <param name="isCreatePrimaryKey">是否允许生成主键片段；为 <c>false</c> 时一律返回 <c>null</c>。</param>
    /// <param name="primaryKeyFormat">主键片段格式模板，<c>{0}</c> 为逗号分隔的主键列。</param>
    /// <returns>主键 SQL 片段；无主键列或不允许创建时返回 <c>null</c>。</returns>
    /// <remarks>
    /// 返回 <c>null</c> 表示"无主键片段"，调用方按字符串拼接。
    /// </remarks>
    public static string? GeneratePrimaryKeyInfo(List<DbColumnInfo> columns, bool isCreatePrimaryKey, string primaryKeyFormat = ", Primary key({0})")
    {
        if (columns.Any(it => it.IsPrimarykey) && isCreatePrimaryKey)
        {
            var primaryKeyColumns = columns.Where(it => it.IsPrimarykey).Select(it => $"[{it.DbColumnName}]");
            return string.Format(primaryKeyFormat, string.Join(",", primaryKeyColumns));
        }
        return null;
    }

    #endregion
}
