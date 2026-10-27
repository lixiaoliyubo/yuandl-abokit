using SqlSugar;
using System.Collections.Concurrent;
using System.Data;
using System.Text;
using Yuandl.Common.Helper;
using Yuandl.Entity.Enums.DatabaseSync;
using Yuandl.Entity.ExtModels;
using Yuandl.Entity.Models.DatabaseSync;
using DbType = SqlSugar.DbType;
using AdoDbType = System.Data.DbType;

namespace Yuandl.DevTools.Services.DatabaseSync;

/// <summary>
/// 数据库同步服务实现
/// 使用 SqlSugar ORM 实现多数据库类型的同步功能
/// 支持的数据库类型：MySQL、SQL Server、Oracle、PostgreSQL、SQLite、Access
/// </summary>
/// <remarks>
/// <para>
/// 同步算法（表/列差异计算、建表、数据分批搬运、进度上报）。
/// </para>
/// <para>
/// 日志走 <see cref="DbSyncLog"/>；完成/结束通过 <see cref="SyncCompleted"/> 事件回推。
/// </para>
/// </remarks>
public class DatabaseSyncService : IDatabaseSyncService
{
    private readonly ConcurrentDictionary<int, DatabaseSyncConfig> _runningTasks;
    private readonly ConcurrentDictionary<int, CancellationTokenSource> _cancellationTokenSources;
    private readonly ConcurrentDictionary<int, SyncTaskProgress> _taskProgress;
    private int _nextTaskId = 1;

    /// <summary>
    /// 同步任务完成/结束时触发。
    /// </summary>
    /// <remarks>
    /// 触发两次：一次是单轮同步结束时（<c>IsComple = false</c>，带该轮最终状态），
    /// 一次是整个任务（含定时循环）退出时（<c>IsComple = true</c>）。
    /// </remarks>
    public event EventHandler<SyncEventArgs>? SyncCompleted;

    /// <summary>
    /// 构造函数
    /// 初始化数据库同步服务所需的依赖项
    /// </summary>
    public DatabaseSyncService()
    {
        _runningTasks = new ConcurrentDictionary<int, DatabaseSyncConfig>();
        _cancellationTokenSources = new ConcurrentDictionary<int, CancellationTokenSource>();
        _taskProgress = new ConcurrentDictionary<int, SyncTaskProgress>();
    }

    /// <summary>
    /// 执行同步任务
    /// 同步流程：
    /// 1. 创建源数据库和目标数据库连接
    /// 2. 测试数据库连接是否正常
    /// 3. 获取要同步的表列表（根据配置的包含/排除规则）
    /// 4. 逐个同步表：
    ///    a. 同步表结构（如果配置要求）
    ///    b. 同步表数据（如果配置要求）
    /// 5. 释放数据库连接
    /// 6. 发送同步完成事件
    /// </summary>
    /// <param name="config">
    /// 同步配置，包含源数据库、目标数据库、同步内容类型等
    /// </param>
    /// <param name="progress">
    /// 进度报告回调，用于实时更新同步进度
    /// </param>
    /// <param name="cancellationToken">
    /// 取消令牌，用于取消正在进行的同步任务
    /// </param>
    /// <returns>
    /// 同步结果，包含成功状态、同步的表数量、同步的总行数等信息
    /// </returns>
    private async Task ExecuteSyncAsync(DatabaseSyncConfig config, IProgress<SyncTaskProgress>? progress = null, CancellationToken cancellationToken = default)
    {

        // 初始化任务进度对象，设置任务ID、名称和状态
        var taskProgress = new SyncTaskProgress
        {
            TaskId = config.Id,
            TaskName = config.Name,
            Status = SyncStatusEnum.Syncing,
            StartTime = DateTime.Now
        };

        // 声明源数据库和目标数据库客户端变量
        ISqlSugarClient? sourceDb = null;
        ISqlSugarClient? targetDb = null;

        try
        {
            // 根据配置创建源数据库和目标数据库连接
            sourceDb = CreateSqlSugarClient(config.SourceDatabase);
            targetDb = CreateSqlSugarClient(config.TargetDatabase);

            // 测试源数据库连接是否正常
            DbSyncLog.Info("测试源数据库连接...");
            sourceDb.Ado.CheckConnection();
            // 测试目标数据库连接是否正常
            DbSyncLog.Info("测试目标数据库连接...");
            targetDb.Ado.CheckConnection();

            // 根据配置获取需要同步的表列表
            var tables = GetTablesToSync(config, sourceDb);
            taskProgress.TotalTables = tables.Count;
            DbSyncLog.Info($"开始同步 {tables.Count} 个表");

            // 遍历每个表进行同步
            var tableIndex = 0;
            foreach (var tableRow in tables)
            {
                // 检查是否收到取消请求
                cancellationToken.ThrowIfCancellationRequested();

                // 更新当前表索引
                tableIndex++;
                DbSyncLog.Info($"正在同步表 {tableIndex}/{tables.Count}: {tableRow.Name}");

                // 更新任务进度信息
                taskProgress.CurrentTableName = tableRow.Name;
                taskProgress.CompletedTables = tableIndex - 1;
                taskProgress.OverallProgress = (double)(tableIndex - 1) / tables.Count * 100;
                taskProgress.MessageKey = "pages.databaseSync.progress.syncingTable";
                taskProgress.MessageParams = new Dictionary<string, string> { ["table"] = tableRow.Name };
                progress?.Report(taskProgress);

                // 同步当前表的结构和数据
                await SyncTableAsync(config, sourceDb, targetDb, tableRow, taskProgress, cancellationToken).ConfigureAwait(false);

                // 更新同步完成后的进度
                taskProgress.CompletedTables = tableIndex;
                taskProgress.OverallProgress = (double)tableIndex / tables.Count * 100;

                // 报告进度并保存到任务进度字典
                progress?.Report(taskProgress);
                _taskProgress[config.Id] = taskProgress;
            }

            taskProgress.Status = SyncStatusEnum.Completed;
            taskProgress.EndTime = DateTime.Now;
            taskProgress.MessageKey = "pages.databaseSync.progress.completed";
            taskProgress.MessageParams = null;
            DbSyncLog.Info($"同步完成，共同步 {tables.Count} 个表");
        }
        catch (OperationCanceledException)
        {
            taskProgress.Status = SyncStatusEnum.Cancelled;
            taskProgress.MessageKey = "pages.databaseSync.progress.cancelled";
            taskProgress.MessageParams = null;
            DbSyncLog.Warn("同步已取消");
        }
        catch (Exception ex)
        {
            taskProgress.Status = SyncStatusEnum.Failed;
            // 异常原文属数据，原样透出（不翻译）
            taskProgress.Message = ex.Message;
            taskProgress.MessageKey = null;
            taskProgress.MessageParams = null;
            DbSyncLog.Error(ex, "同步失败");
        }
        finally
        {
            // 释放数据库连接资源
            if (sourceDb != null)
            {
                sourceDb.Dispose();
            }
            if (targetDb != null)
            {
                targetDb.Dispose();
            }

            // 计算并设置结束时间和耗时
            taskProgress.EndTime = DateTime.Now;
            taskProgress.ElapsedSeconds = (int)taskProgress.ElapsedSeconds;
            progress?.Report(taskProgress);
            _taskProgress[config.Id] = taskProgress;

            // 发送同步完成事件
            SyncCompleted?.Invoke(this, new SyncEventArgs
            {
                TaskId = config.Id,
                TaskName = config.Name,
                Status = taskProgress.Status,
                Message = taskProgress.Message,
                MessageKey = taskProgress.MessageKey,
                MessageParams = taskProgress.MessageParams,
            });

            if (taskProgress.Status != SyncStatusEnum.Completed && _cancellationTokenSources.TryGetValue(taskProgress.TaskId, out var token))
            {
                token.Cancel();
                await Task.Delay(300).ConfigureAwait(false);
                token.Dispose();
            }
        }
    }

    /// <summary>
    /// 启动定时同步任务
    /// 根据配置的时间间隔和时间段自动执行同步
    /// 
    /// 执行逻辑：
    /// 1. 分配任务 ID 并注册任务
    /// 2. 在后台线程中循环执行：
    ///    a. 检查是否在计划的时间范围内
    ///    b. 如果在时间范围内，执行同步任务
    ///    c. 如果是单次同步模式，退出循环
    ///    d. 等待配置的时间间隔后继续下一次同步
    /// 3. 任务取消或完成后，清理资源
    /// </summary>
    /// <param name="config">
    /// 同步配置，包含同步模式、时间间隔、时间段等
    /// </param>
    /// <returns>
    /// 任务 ID，用于后续停止任务或查询进度
    /// </returns>
    public async Task<int> StartAsync(DatabaseSyncConfig config, IProgress<SyncTaskProgress>? progress = null)
    {
        // 分配新的任务ID
        var taskId = _nextTaskId++;
        // 设置配置的任务ID
        config.Id = taskId;
        // 创建取消令牌源
        var cts = new CancellationTokenSource();
        // 将取消令牌源保存到字典中
        _cancellationTokenSources[taskId] = cts;
        // 将任务配置保存到运行任务字典中
        _runningTasks[taskId] = config;

        // 在后台线程中执行定时同步任务
        _ = Task.Run(async () =>
        {
            // 最终状态：完成 / 取消 / 失败，finally 里按它上报事件
            SyncStatusEnum finalStatus = SyncStatusEnum.Completed;
            string failureDetail = string.Empty;

            try
            {
                // 循环执行，直到收到取消请求
                while (true)
                {
                    // 检查当前时间是否在计划的时间范围内
                    if (!IsWithinScheduledTime(config))
                    {
                        // 如果不在时间范围内，等待1分钟后继续检查
                        await Task.Delay(TimeSpan.FromMinutes(1), cts.Token).ConfigureAwait(false);
                        continue;
                    }

                    // 创建组合进度回调，同时更新任务进度字典和调用传入的进度回调
                    var combinedProgress = new Progress<SyncTaskProgress>(p =>
                    {
                        // 更新任务进度字典
                        _taskProgress[taskId] = p;
                        // 调用传入的进度回调（如果存在）
                        progress?.Report(p);
                    });
                    // 执行同步任务
                    await ExecuteSyncAsync(config, combinedProgress, cts.Token).ConfigureAwait(false);

                    // 更新最后同步时间
                    config.LastSyncTime = DateTime.Now;

                    // 如果是单次同步模式，退出循环
                    if (config.SyncMode == SyncModeEnum.Once || cts.Token.IsCancellationRequested)
                    {
                        break;
                    }

                    // 等待配置的时间间隔后继续下一次同步
                    await Task.Delay(TimeSpan.FromMinutes(config.IntervalMinutes), cts.Token).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
                // 用户取消：状态要如实上报为"已取消"，不能伪装成完成
                finalStatus = SyncStatusEnum.Cancelled;
            }
            catch (Exception ex)
            {
                // 🔴 异常必须在这里兜住：否则 Task 静默结束，
                //    任务会永久留在"运行中"，取消令牌也不会释放。
                DbSyncLog.Error(ex, $"同步任务 {taskId} 执行失败");
                finalStatus = SyncStatusEnum.Failed;
                failureDetail = ex.Message;
                _taskProgress[taskId] = new SyncTaskProgress
                {
                    TaskId = taskId,
                    TaskName = config.Name,
                    Status = SyncStatusEnum.Failed,
                    Message = ex.Message,
                    MessageKey = "pages.databaseSync.progress.taskFailed",
                    MessageParams = new Dictionary<string, string> { ["detail"] = ex.Message },
                    EndTime = DateTime.Now,
                };
            }
            finally
            {
                // 无论成功 / 取消 / 异常都要清理：运行任务表与 CTS 都不能泄漏
                _runningTasks.TryRemove(taskId, out _);
                if (_cancellationTokenSources.TryRemove(taskId, out var removed))
                {
                    removed.Dispose();
                }

                // 发送同步完成事件（状态按实际结果，不一律 Completed）
                SyncCompleted?.Invoke(this, new SyncEventArgs
                {
                    IsComple = true,
                    TaskId = config.Id,
                    TaskName = config.Name,
                    Status = finalStatus,
                    Message = failureDetail,
                    MessageKey = finalStatus switch
                    {
                        SyncStatusEnum.Cancelled => "pages.databaseSync.progress.taskCanceled",
                        SyncStatusEnum.Failed => "pages.databaseSync.progress.taskFailed",
                        _ => "pages.databaseSync.progress.taskDone",
                    },
                    MessageParams = finalStatus == SyncStatusEnum.Failed
                        ? new Dictionary<string, string> { ["detail"] = failureDetail }
                        : null,
                });
            }
        }, cts.Token);

        // 返回任务ID
        return taskId;
    }

    /// <summary>
    /// 停止定时同步任务
    /// 取消正在运行的同步任务并清理相关资源
    /// 
    /// 执行逻辑：
    /// 1. 从任务列表中获取取消令牌源
    /// 2. 发送取消信号，中断正在执行的同步任务
    /// 3. 等待 100ms 确保任务能够响应取消请求
    /// 4. 释放取消令牌源资源
    /// 5. 从运行任务列表中移除该任务
    /// </summary>
    /// <param name="taskId">
    /// 任务 ID，由 StartAsync 方法返回
    /// </param>
    public async Task StopAsync(int taskId)
    {
        // 从取消令牌字典中获取并移除指定任务的取消令牌源
        if (_cancellationTokenSources.TryRemove(taskId, out var cts))
        {
            // 发送取消信号，中断正在执行的同步任务
            cts.Cancel();
            // 等待100ms确保任务能够响应取消请求
            await Task.Delay(100).ConfigureAwait(false);
            // 释放取消令牌源资源
            cts.Dispose();
        }

        // 从运行任务字典中移除该任务
        _runningTasks.TryRemove(taskId, out _);
    }

    /// <summary>
    /// 获取所有运行中的任务
    /// 返回当前正在执行的定时同步任务列表
    /// </summary>
    /// <returns>
    /// 运行中的任务列表，包含任务的完整配置信息
    /// </returns>
    public List<DatabaseSyncConfig> GetRunningTasks()
    {
        // 从运行任务字典中获取所有任务配置，转换为列表返回
        return _runningTasks.Values.ToList();
    }

    /// <summary>
    /// 获取任务进度
    /// 根据任务 ID 查询任务的实时进度信息
    /// </summary>
    /// <param name="taskId">
    /// 任务 ID，由 StartScheduledSyncAsync 方法返回
    /// </param>
    /// <returns>
    /// 任务进度信息，如果任务不存在则返回 null
    /// </returns>
    public SyncTaskProgress? GetTaskProgress(int taskId)
    {
        // 从任务进度字典中尝试获取指定任务的进度信息
        _taskProgress.TryGetValue(taskId, out var progress);
        // 返回进度信息，如果任务不存在则返回 null
        return progress;
    }

    /// <summary>
    /// 备份数据库（备份到当前工作目录）
    /// </summary>
    /// <param name="database">
    /// 数据库连接配置
    /// </param>
    /// <returns>
    /// 备份是否成功
    /// </returns>
    public async Task BackupDatabaseAsync(DatabaseConnectionConfig database)
    {
        // 不指定目录时落到当前工作目录
        await BackupDatabaseAsync(database, Environment.CurrentDirectory).ConfigureAwait(false);
    }

    /// <summary>
    /// 备份数据库到指定目录
    /// 通过 DatabaseBackupFactory 创建对应类型的 provider 并委托执行
    /// 备份策略（SqlSugar 优先 + 命令行回落）由各 provider 内部实现
    /// </summary>
    /// <param name="database">
    /// 数据库连接配置
    /// </param>
    /// <param name="targetDirectory">
    /// 备份文件保存目录（不存在则自动创建）
    /// </param>
    /// <returns>
    /// 生成的备份文件完整路径
    /// </returns>
    public async Task<string> BackupDatabaseAsync(DatabaseConnectionConfig database, string targetDirectory)
    {
        DbSyncLog.Info($"开始备份数据库：{database.DatabaseType} {database.Server}:{database.Port}/{database.Database} -> {targetDirectory}");

        // 通过工厂创建对应数据库类型的 provider，注入日志和 SqlSugarClient 工厂委托
        var provider = DatabaseBackupFactory.Create(database, CreateSqlSugarClient);
        return await provider.BackupAsync(database, targetDirectory).ConfigureAwait(false);
    }

    /// <summary>
    /// 从备份文件还原数据库
    /// 通过 DatabaseBackupFactory 创建对应类型的 provider 并委托执行
    /// </summary>
    /// <param name="database">
    /// 数据库连接配置
    /// </param>
    /// <param name="backupFilePath">
    /// 备份文件完整路径
    /// </param>
    /// <returns>
    /// 异步任务
    /// </returns>
    public async Task RestoreDatabaseAsync(DatabaseConnectionConfig database, string backupFilePath)
    {
        DbSyncLog.Info($"开始还原数据库：{database.DatabaseType} {database.Server}:{database.Port}/{database.Database}  <- {backupFilePath}");

        // 通过工厂创建对应数据库类型的 provider，注入日志和 SqlSugarClient 工厂委托
        var provider = DatabaseBackupFactory.Create(database, CreateSqlSugarClient);
        await provider.RestoreAsync(database, backupFilePath).ConfigureAwait(false);
    }

    /// <summary>
    /// 测试数据库连接
    /// 创建临时连接并测试数据库是否可以正常连接
    /// 
    /// 测试流程：
    /// 1. 根据数据库配置创建 SqlSugar 客户端
    /// 2. 尝试连接数据库
    /// 3. 如果连接成功，记录日志并返回 true
    /// 4. 如果连接失败，记录错误日志并返回 false
    /// 5. 无论成功或失败，都会释放数据库连接资源
    /// </summary>
    /// <param name="config">
    /// 数据库连接配置，包含数据库类型、服务器地址、端口、用户名、密码等
    /// </param>
    /// <returns>
    /// 连接是否成功，true 表示连接成功，false 表示连接失败
    /// </returns>
    public bool TestConnection(DatabaseConnectionConfig config)
    {
        // 声明数据库客户端变量
        ISqlSugarClient? db = null;
        try
        {
            // 根据配置创建 SqlSugar 客户端
            db = CreateSqlSugarClient(config);
            // 测试数据库连接
            db.Ado.CheckConnection();
            // 记录连接测试成功的日志
            DbSyncLog.Info($"数据库连接测试成功：{config.DatabaseType} {config.Server}:{config.Port}");
            // 返回 true 表示连接成功
            return true;
        }
        catch (Exception ex)
        {
            // 记录连接测试失败的日志
            DbSyncLog.Error(ex, $"数据库连接测试失败：{config.DatabaseType} {config.Server}:{config.Port}");
            // 返回 false 表示连接失败
            return false;
        }
        finally
        {
            // 释放数据库连接资源
            if (db != null)
            {
                db.Dispose();
            }
        }
    }

    /// <summary>
    /// 创建 SqlSugar 客户端
    /// 根据数据库类型创建对应的 SqlSugar 连接
    /// 
    /// 支持的数据库类型：
    /// - MySQL: DbType.MySql
    /// - SQL Server: DbType.SqlServer
    /// - Oracle: DbType.Oracle
    /// - PostgreSQL: DbType.PostgreSQL
    /// - SQLite: DbType.Sqlite
    /// - Access: DbType.Access
    /// 
    /// 连接配置：
    /// - 自动关闭连接：IsAutoCloseConnection = true
    /// - 自动移除数据缓存：IsAutoRemoveDataCache = true
    /// - 使用 NOLOCK 查询：IsWithNoLockQuery = true
    /// - 使用自定义缓存服务：SugarCache
    /// </summary>
    /// <param name="config">
    /// 数据库连接配置
    /// </param>
    /// <returns>
    /// SqlSugar 客户端实例
    /// </returns>
    private ISqlSugarClient CreateSqlSugarClient(DatabaseConnectionConfig config)
    {
        // 根据数据库类型枚举值映射到对应的 SqlSugar DbType
        var dbType = config.DatabaseType switch
        {
            DatabaseTypeEnum.MySQL => DbType.MySql,
            DatabaseTypeEnum.SQLServer => DbType.SqlServer,
            DatabaseTypeEnum.Oracle => DbType.Oracle,
            DatabaseTypeEnum.PostgreSQL => DbType.PostgreSQL,
            DatabaseTypeEnum.SQLite => DbType.Sqlite,
            DatabaseTypeEnum.Access => DbType.Access,
            _ => DbType.MySql
        };

        // 根据配置构建数据库连接字符串
        var connectionString = BuildConnectionString(config);

        // 创建并返回 SqlSugarScope 客户端实例
        return new SqlSugarScope(new ConnectionConfig()
        {
            ConfigId = "DatabaseSync",
            ConnectionString = connectionString,
            DbType = dbType,
            // 自动关闭连接
            IsAutoCloseConnection = true,
            MoreSettings = new ConnMoreSettings
            {
                // 自动移除数据缓存
                IsAutoRemoveDataCache = true,
                // 使用 NOLOCK 查询
                IsWithNoLockQuery = true
            }
        }, db => AopConfig.SetDbAop(db));
    }

    /// <summary>
    /// 构建连接字符串
    /// 根据数据库类型生成对应的连接字符串
    /// 
    /// 连接字符串格式：
    /// - MySQL: Server={server};Port={port};Database={database};Uid={username};Pwd={password};AllowLoadLocalInfile=true
    /// - SQL Server: Server={server},{port};Database={database};User Id={username};Password={password}
    /// - Oracle: Data Source={server}:{port}/{database};User Id={username};Password={password}
    /// - PostgreSQL: Host={server};Port={port};Database={database};Username={username};Password={password}
    /// - SQLite: Data Source={database}
    /// - Access: Provider=Microsoft.Jet.OLEDB.4.0;Data Source={database}
    /// 
    /// 注意事项：
    /// - MySQL 连接字符串包含 AllowLoadLocalInfile=true 参数，用于支持 BulkCopy 功能
    /// - 如果 MySQL BulkCopy 仍然失败，需要在 MySQL 数据库中执行：SET GLOBAL local_infile=1
    /// </summary>
    /// <param name="config">
    /// 数据库连接配置
    /// </param>
    /// <returns>
    /// 数据库连接字符串
    /// </returns>
    /// <exception cref="NotSupportedException">当数据库类型不支持时抛出异常</exception>
    private string BuildConnectionString(DatabaseConnectionConfig config)
    {
        // 根据数据库类型生成对应的连接字符串
        return config.DatabaseType switch
        {
            // MySQL 连接字符串，包含 AllowLoadLocalInfile=true 参数以支持 BulkCopy 功能
            DatabaseTypeEnum.MySQL => $"Server={config.Server};Port={config.Port};Database={config.Database};Uid={config.Username};Pwd={config.Password};AllowLoadLocalInfile=true;AllowZeroDateTime=True;ConvertZeroDatetime=True",
            // SQL Server 连接字符串
            DatabaseTypeEnum.SQLServer => $"Server={config.Server},{config.Port};Database={config.Database};User Id={config.Username};Password={config.Password}",
            // Oracle 连接字符串
            DatabaseTypeEnum.Oracle => $"Data Source={config.Server}:{config.Port}/{config.Database};User Id={config.Username};Password={config.Password}",
            // PostgreSQL 连接字符串
            DatabaseTypeEnum.PostgreSQL => $"Host={config.Server};Port={config.Port};Database={config.Database};Username={config.Username};Password={config.Password}",
            // SQLite 连接字符串
            DatabaseTypeEnum.SQLite => $"Data Source={config.Database}",
            // Access 连接字符串
            DatabaseTypeEnum.Access => $"Provider=Microsoft.Jet.OLEDB.4.0;Data Source={config.Database}",
            // 不支持的数据库类型：只回词条键与参数，界面文案由前端渲染
            _ => throw new DbSyncException(
                "pages.databaseSync.errors.unsupportedDatabaseType",
                new Dictionary<string, string> { ["type"] = config.DatabaseType.ToString() },
                $"Unsupported database type: {config.DatabaseType}")
        };
    }

    /// <summary>
    /// 获取要同步的表列表
    /// 根据配置的包含/排除规则过滤表
    /// 
    /// 过滤逻辑：
    /// 1. 获取源数据库中的所有表
    /// 2. 如果配置了包含表列表（Tables），则只同步这些表
    /// 3. 如果没有配置包含表列表，则同步所有表
    /// 4. 如果配置了排除表列表（ExcludeTables），则从结果中排除这些表
    /// </summary>
    /// <param name="config">
    /// 同步配置，包含包含/排除表列表
    /// </param>
    /// <param name="db">
    /// SqlSugar 数据库客户端
    /// </param>
    /// <returns>
    /// 需要同步的表名称列表
    /// </returns>
    private List<DbTableInfo> GetTablesToSync(DatabaseSyncConfig config, ISqlSugarClient db)
    {
        // 获取源数据库中的所有表
        var allTables = db.DbMaintenance.GetTableInfoList(false);

        // 将包含/排除表名预构建为 HashSet，使 Contains 判定由 O(n) 降为 O(1)
        var includeTables = config.Tables.Count > 0 ? new HashSet<string>(config.Tables) : null;
        var excludeTables = config.ExcludeTables.Count > 0 ? new HashSet<string>(config.ExcludeTables) : null;

        // 一次遍历完成包含/排除过滤，避免多次 LINQ 中间列表
        return allTables.Where(t =>
            (includeTables == null || includeTables.Contains(t.Name)) &&
            (excludeTables == null || !excludeTables.Contains(t.Name))).ToList();
    }

    /// <summary>
    /// 同步单个表
    /// 同步内容包括：
    /// 1. 表结构同步：使用 SqlSugar 的 DynamicBuilder 和 CodeFirst 创建/更新表结构
    /// 2. 表数据同步：使用 SqlSugar 的 Fastest.BulkCopy 批量复制数据
    /// 
    /// 同步流程：
    /// 1. 根据同步内容类型决定是否同步表结构
    /// 2. 根据同步内容类型决定是否同步表数据
    /// 3. 数据同步采用分页批量处理，避免内存溢出
    /// 4. 实时更新同步进度信息
    /// </summary>
    /// <param name="config">
    /// 同步配置
    /// </param>
    /// <param name="sourceDb">
    /// 源数据库客户端
    /// </param>
    /// <param name="targetDb">
    /// 目标数据库客户端
    /// </param>
    /// <param name="dbTableInfo">
    /// sourceDb表信息
    /// </param>
    /// <param name="taskProgress">
    /// 任务进度信息
    /// </param>
    /// <param name="cancellationToken">
    /// 取消令牌
    /// </param>
    private async Task SyncTableAsync(DatabaseSyncConfig config, ISqlSugarClient sourceDb, ISqlSugarClient targetDb, DbTableInfo dbTableInfo, SyncTaskProgress taskProgress, CancellationToken cancellationToken)
    {

        // 如果配置为只同步结构或同时同步结构和数据，则同步表结构
        if (config.SyncContent == SyncContentTypeEnum.SchemaOnly || config.SyncContent == SyncContentTypeEnum.SchemaAndData)
        {
            DbSyncLog.Debug($"同步表 {dbTableInfo.Name} 结构");

            // 勾选强制重建时，先删除目标表，后续 SyncTableSchema 会按“表不存在”走 CreateTable 重建
            if (config.ForceRebuild && targetDb.DbMaintenance.IsAnyTable(dbTableInfo.Name, false))
            {
                DbSyncLog.Info($"强制重建表 {dbTableInfo.Name}：删除目标表后重建");
                targetDb.DbMaintenance.DropTable(dbTableInfo.Name);
            }

            // 调用表结构同步方法
            SyncTableSchema(sourceDb, targetDb, dbTableInfo, cancellationToken);
        }

        // 如果配置为只同步数据或同时同步结构和数据，则同步表数据
        if (config.SyncContent == SyncContentTypeEnum.DataOnly || config.SyncContent == SyncContentTypeEnum.SchemaAndData)
        {
            DbSyncLog.Debug($"同步表 {dbTableInfo.Name} 数据");

            // 🔴 分页必须带稳定排序：没有 ORDER BY 时数据库返回顺序不保证，
            //    跨页可能重复或漏行。优先按主键排，取不到主键就交给数据库默认顺序（并记日志）。
            string? orderBy = null;
            try
            {
                var primaryKeys = targetDb.DbMaintenance
                    .GetColumnInfosByTableName(dbTableInfo.Name, false)
                    .Where(c => c.IsPrimarykey)
                    .Select(c => c.DbColumnName)
                    .ToList();

                if (primaryKeys.Count > 0)
                {
                    orderBy = string.Join(", ", primaryKeys);
                }
            }
            catch (Exception ex)
            {
                DbSyncLog.Warn(ex, $"读取表 {dbTableInfo.Name} 主键失败，分页顺序不保证");
            }

            // 获取源表的总行数
            var totalRows = await sourceDb.Queryable<object>().AS(dbTableInfo.Name).CountAsync().ConfigureAwait(false);

            // 确定分页大小，如果配置了批量大小则使用配置值，否则默认为 1000
            var pageSize = config.BatchSize > 0 ? config.BatchSize : 1000;
            var pageNo = 1;
            long syncedRows = 0;

            // 🔴 整表一个事务：中途断网/异常/取消时回滚，目标表保持同步前的状态。
            //    注意不能用 TruncateTable —— MySQL/TiDB 的 TRUNCATE 是 DDL，会隐式提交，
            //    事务包不住它（"清空了但没插进去"正是这么来的）。
            try
            {
                targetDb.Ado.BeginTran();

                // 同步数据前先清空目标表（事务内可回滚）
                await targetDb.Deleteable<object>()
                    .AS(dbTableInfo.Name)
                    .ExecuteCommandAsync()
                    .ConfigureAwait(false);

                // 循环分页同步数据
                while (true)
                {
                    // 检查是否收到取消请求
                    cancellationToken.ThrowIfCancellationRequested();

                    // 计算偏移量
                    var offset = (pageNo - 1) * pageSize;
                    // 从源数据库分页查询数据（有主键时按主键稳定排序）
                    var query = sourceDb.Queryable<object>().AS(dbTableInfo.Name);
                    if (!string.IsNullOrEmpty(orderBy))
                    {
                        query = query.OrderBy(orderBy);
                    }

                    var data = await query
                        .Skip(offset)
                        .Take(pageSize)
                        .ToDataTableAsync().ConfigureAwait(false);

                    // 如果没有数据，退出循环
                    if (data.Rows.Count == 0)
                    {
                        break;
                    }

                    // 批量插入数据到目标表（参数化 SQL + 显式 DbType）
                    await InsertDataAsync(targetDb, dbTableInfo.Name, data).ConfigureAwait(false);
                    // 累加已同步的行数
                    syncedRows += data.Rows.Count;

                    taskProgress.SyncedRows = syncedRows;
                    taskProgress.TotalRows = totalRows;
                    // 总行数为 0 时不能做除法（NaN）；同步过程中源表继续写入也不能超过 100
                    taskProgress.OverallProgress = totalRows <= 0
                        ? 0
                        : Math.Min(100, (double)syncedRows / totalRows * 100);
                    taskProgress.MessageKey = "pages.databaseSync.progress.syncingTableWithRows";
                    taskProgress.MessageParams = new Dictionary<string, string>
                    {
                        ["table"] = dbTableInfo.Name,
                        ["synced"] = syncedRows.ToString(),
                        ["total"] = totalRows.ToString(),
                    };

                    // 下一页
                    pageNo++;
                }

                targetDb.Ado.CommitTran();
            }
            catch
            {
                // 回滚后把异常继续抛给上层（由任务状态机记录 Failed / Canceled）
                targetDb.Ado.RollbackTran();
                throw;
            }
        }
    }

    /// <summary>
    /// 批量插入数据到目标表
    /// 采用手动参数化 SQL（多行 VALUES）方案，并为每个参数显式指定 DbType，
    /// 避免 SqlSugar 的 InsertableByObject 在遇到可空类型（Nullable&lt;T&gt;）时无法识别 DbType、
    /// 导致 bool 列被当作字符串发送而触发 "Data too long" 错误
    /// </summary>
    /// <param name="targetDb">
    /// 目标数据库客户端
    /// </param>
    /// <param name="tableName">
    /// 表名
    /// </param>
    /// <param name="data">
    /// 待插入的数据
    /// </param>
    private async Task InsertDataAsync(ISqlSugarClient targetDb, string tableName, DataTable data)
    {
        // 获取列定义列表
        var columns = data.Columns.Cast<DataColumn>().ToList();
        // 根据数据库类型确定参数占位符前缀（Oracle 使用 :，其余数据库使用 @），保证跨库兼容
        var paramPrefix = targetDb.Ado.SqlParameterKeyWord;
        // 转义表名和列名，兼容不同数据库的标识符规则
        var escapedTable = GetEscapedIdentifier(targetDb, tableName);
        var escapedColumns = string.Join(", ", columns.Select(c => GetEscapedIdentifier(targetDb, c.ColumnName)));

        // 分批插入，避免单条 SQL 参数过多超过数据库限制
        const int batchSize = 500;
        var rows = data.Rows.Cast<DataRow>().ToList();

        for (int batchStart = 0; batchStart < rows.Count; batchStart += batchSize)
        {
            var batchRows = rows.Skip(batchStart).Take(batchSize).ToList();
            var valueGroups = new List<string>();
            var parameters = new List<SugarParameter>();
            var paramIndex = 0;

            // 逐行构建多行 VALUES 占位符
            foreach (var row in batchRows)
            {
                var rowParams = new List<string>();
                foreach (var column in columns)
                {
                    // 参数名使用当前数据库的参数前缀（Oracle 为 :，其余为 @）
                    var paramName = $"{paramPrefix}p{paramIndex++}";
                    // 规范化列值并获取对应的 DbType
                    var (value, dbType) = NormalizeColumnValue(column, row[column.ColumnName]);
                    // 使用显式 DbType 构造参数，确保驱动正确识别 bool/数值类型
                    parameters.Add(new SugarParameter(paramName, value, dbType));
                    rowParams.Add(paramName);
                }
                valueGroups.Add($"({string.Join(", ", rowParams)})");
            }

            // 拼接并执行 INSERT 语句
            var insertSql = $"INSERT INTO {escapedTable} ({escapedColumns}) VALUES {string.Join(", ", valueGroups)}";
            await targetDb.Ado.ExecuteCommandAsync(insertSql, parameters.ToArray()).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// 规范化列值，并返回该值对应的数据库参数类型
    /// 处理 bool、字符串布尔值、日期空字符串等特殊情况，确保插入不报错
    /// </summary>
    /// <param name="column">
    /// 列定义
    /// </param>
    /// <param name="val">
    /// 原始值
    /// </param>
    /// <returns>
    /// 规范化后的值与对应的 DbType
    /// </returns>
    private (object value, AdoDbType dbType) NormalizeColumnValue(DataColumn column, object val)
    {
        var type = column.DataType;

        // 处理 null 或 DBNull：返回 DBNull.Value，类型仍按列类型推断
        if (val == null || val == DBNull.Value)
        {
            return (DBNull.Value, GetDbType(type));
        }

        // 值本身为 bool：统一转换为 0/1，兼容列类型被映射为 object 等非 bool 类型的场景
        if (val is bool)
        {
            return ((bool)val ? 1 : 0, AdoDbType.Int16);
        }

        // bool 类型：转换为 0/1，避免驱动将 true/false 序列化为字符串 "True"/"False" 导致超长
        if (type == typeof(bool))
        {
            return (Convert.ToBoolean(val) ? 1 : 0, AdoDbType.Int16);
        }

        // 字符串形式的布尔值（不区分大小写）：转换为 0/1
        if (type == typeof(string) && val is string str && IsBooleanString(str))
        {
            return (str.Equals("true", StringComparison.OrdinalIgnoreCase) ? 1 : 0, AdoDbType.Int16);
        }

        // 日期时间列的空字符串：转换为 DBNull，避免 "Incorrect datetime value" 错误
        if (val is string emptyStr && string.IsNullOrEmpty(emptyStr) && IsDateColumn(column))
        {
            return (DBNull.Value, GetDbType(type));
        }

        // 其余情况：保持原值，按列类型推断 DbType
        return (val, GetDbType(type));
    }

    /// <summary>
    /// .NET 类型到 System.Data.DbType 的映射表（预构建，O(1) 查找，替代逐类型 if 比较）
    /// </summary>
    private static readonly Dictionary<Type, AdoDbType> TypeToDbTypeMap = new()
    {
        [typeof(bool)] = AdoDbType.Int16,
        [typeof(string)] = AdoDbType.String,
        [typeof(DateTime)] = AdoDbType.DateTime,
        [typeof(int)] = AdoDbType.Int32,
        [typeof(long)] = AdoDbType.Int64,
        [typeof(short)] = AdoDbType.Int16,
        [typeof(byte)] = AdoDbType.Byte,
        [typeof(sbyte)] = AdoDbType.SByte,
        [typeof(decimal)] = AdoDbType.Decimal,
        [typeof(double)] = AdoDbType.Double,
        [typeof(float)] = AdoDbType.Single,
        [typeof(Guid)] = AdoDbType.Guid,
        [typeof(byte[])] = AdoDbType.Binary,
        [typeof(TimeSpan)] = AdoDbType.Time,
        [typeof(DateTimeOffset)] = AdoDbType.DateTimeOffset,
        [typeof(uint)] = AdoDbType.UInt32,
        [typeof(ulong)] = AdoDbType.UInt64,
        [typeof(ushort)] = AdoDbType.UInt16
    };

    /// <summary>
    /// 根据 .NET 类型映射到 System.Data.DbType
    /// </summary>
    /// <param name="type">
    /// .NET 类型
    /// </param>
    /// <returns>
    /// 对应的 DbType
    /// </returns>
    private static AdoDbType GetDbType(Type type)
    {
        // 未知类型兜底使用 Object
        return TypeToDbTypeMap.TryGetValue(type, out var dbType) ? dbType : AdoDbType.Object;
    }

    /// <summary>
    /// 判断字符串是否为布尔值表示（true/false，不区分大小写）
    /// </summary>
    /// <param name="value">
    /// 字符串值
    /// </param>
    /// <returns>
    /// 是否为布尔值字符串
    /// </returns>
    private bool IsBooleanString(string value)
    {
        // 仅当字符串精确等于 true/false 时才视为布尔值，避免误判普通字符串
        return value.Equals("true", StringComparison.OrdinalIgnoreCase)
            || value.Equals("false", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 判断列是否为日期时间类型（含列名推断）
    /// </summary>
    /// <param name="column">
    /// 列定义
    /// </param>
    /// <returns>
    /// 是否为日期时间列
    /// </returns>
    private bool IsDateColumn(DataColumn column)
    {
        // 根据数据类型或列名中的 time/date 关键字判断
        return column.DataType == typeof(DateTime)
            || column.ColumnName.Contains("time", StringComparison.OrdinalIgnoreCase)
            || column.ColumnName.Contains("date", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 根据数据库类型转义标识符（表名、列名）
    /// </summary>
    /// <param name="db">
    /// 数据库客户端
    /// </param>
    /// <param name="name">
    /// 标识符名称
    /// </param>
    /// <returns>
    /// 转义后的标识符
    /// </returns>
    private string GetEscapedIdentifier(ISqlSugarClient db, string name)
    {
        // 根据数据库类型使用不同的转义符号
        return db.CurrentConnectionConfig.DbType switch
        {
            DbType.MySql => $"`{name}`",
            DbType.SqlServer => $"[{name}]",
            DbType.PostgreSQL => $"\"{name}\"",
            DbType.Sqlite => $"\"{name}\"",
            DbType.Oracle => $"\"{name}\"",
            DbType.Access => $"[{name}]",
            _ => name
        };
    }

    /// <summary>
    /// 同步表结构
    /// 使用 SqlSugar 的 DynamicBuilder 和 CodeFirst 方法同步表结构
    /// 支持跨数据库类型同步，自动处理不同数据库的语法差异
    /// 
    /// 同步策略：
    /// 1. 如果目标表不存在：创建新表，包含所有列
    /// 2. 如果目标表已存在：只添加源表中存在但目标表中不存在的列
    /// 
    /// 注意事项：
    /// - 不删除目标表中已存在的列，避免数据丢失
    /// - 不修改目标表中已存在列的定义，避免数据类型冲突
    /// - 支持列的所有属性：是否可为空、是否主键、是否自增、长度、小数位数、默认值等
    /// </summary>
    /// <param name="sourceDb">
    /// 源数据库客户端
    /// </param>
    /// <param name="targetDb">
    /// 目标数据库客户端
    /// </param>
    /// <param name="dbTableInfo">
    /// sourceDb表信息
    /// </param>
    /// <param name="cancellationToken">
    /// 取消令牌
    /// </param>
    private void SyncTableSchema(ISqlSugarClient sourceDb, ISqlSugarClient targetDb, DbTableInfo dbTableInfo, CancellationToken cancellationToken)
    {
        // 获取源表的列信息
        var sourceColumns = sourceDb.DbMaintenance.GetColumnInfosByTableName(dbTableInfo.Name, false);

        // 检查源表是否存在或是否有列信息
        if (sourceColumns == null || sourceColumns.Count == 0)
        {
            DbSyncLog.Warn($"表 {dbTableInfo.Name} 不存在或无列信息");
            return;
        }

        // 检查目标表是否存在
        var targetTableExists = targetDb.DbMaintenance.IsAnyTable(dbTableInfo.Name, false);

        // 如果目标表已存在，则更新表结构（添加新列）
        if (targetTableExists)
        {
            UpdateTableSchema(targetDb, dbTableInfo, sourceColumns, cancellationToken);
        }
        else
        {
            // 如果目标表不存在，则创建新表
            CreateTable(targetDb, dbTableInfo, sourceColumns, cancellationToken);
        }
    }

    /// <summary>
    /// 创建新表
    /// 使用 SqlSugar 的 DynamicBuilder 动态创建表类，然后使用 CodeFirst.InitTables 创建表
    /// 
    /// 创建流程：
    /// 1. 使用 DynamicBuilder 创建表类定义
    /// 2. 为每个列创建属性，包含列名、类型、是否可为空、是否主键、是否自增等
    /// 3. 生成实体类型
    /// 4. 使用 CodeFirst.InitTables 在目标数据库中创建表
    /// 
    /// 列属性处理：
    /// - 日期时间类型（datetime、date、timestamp）的长度设置为 0
    /// - 如果源列有默认值，则设置默认值
    /// - 保留列的描述信息（ColumnDescription）
    /// </summary>
    /// <param name="targetDb">
    /// 目标数据库客户端
    /// </param>
    /// <param name="dbTableInfo">
    /// sourceDb表信息
    /// </param>
    /// <param name="sourceColumns">
    /// 源表的列信息列表
    /// </param>
    /// <param name="cancellationToken">
    /// 取消令牌
    /// </param>
    private void CreateTable(ISqlSugarClient targetDb, DbTableInfo dbTableInfo, List<DbColumnInfo> sourceColumns, CancellationToken cancellationToken)
    {
        // 创建动态构建器
        var dynamicBuilder = targetDb.DynamicBuilder();

        // 创建表类定义
        var tableBuilder = dynamicBuilder.CreateClass(dbTableInfo.Name, new SugarTable
        {
            TableName = dbTableInfo.Name,
            TableDescription = dbTableInfo.Description
        });

        // 遍历源表的每个列，创建对应的属性
        foreach (var column in sourceColumns)
        {
            // 获取列对应的 C# 属性类型
            var propertyType = DbTypeMapper.GetCSharpType(targetDb.CurrentConnectionConfig.DbType, column.DataType);
            // 创建列属性配置
            var sugarColumn = new SugarColumn
            {
                ColumnDataType = column.DataType,
                CreateTableFieldSort = column.CreateTableFieldSort,
                IsNullable = column.IsNullable,
                IsPrimaryKey = column.IsPrimarykey,
                IsIdentity = column.IsIdentity,
                ColumnName = column.DbColumnName,
                Length = column.Length,
                DecimalDigits = column.DecimalDigits,
                ColumnDescription = column.ColumnDescription
            };

            // 如果源列有默认值，则设置默认值
            if (!column.DefaultValue.IsNullOrEmpty())
            {
                // 使用 GetBitDefaultValue 方法处理 BIT 类型默认值格式
                sugarColumn.DefaultValue = GetBitDefaultValue(column);
            }

            // 为表类创建属性
            tableBuilder.CreateProperty(column.DbColumnName, propertyType, sugarColumn);
        }

        // 生成实体类型
        var entityType = tableBuilder.BuilderType();

        // 在目标数据库中创建表
        targetDb.CodeFirst.SetStringDefaultLength(200).InitTables(entityType);


        // 记录创建成功的日志
        DbSyncLog.Info($"创建表 {dbTableInfo.Name} 成功");
    }

    /// <summary>
    /// 更新表结构
    /// 使目标表结构与源表结构完全一致
    /// 
    /// 同步策略：
    /// 1. 添加新列：源表存在但目标表不存在的列
    /// 2. 修改列：源表和目标表都存在但结构定义不同（类型、长度、小数位、可空、自增）的列
    /// 3. 删除多余列：目标表存在但源表不存在的列
    /// 
    /// 注意事项：
    /// - 删除列会导致目标表对应列数据丢失，请确保源表结构是最终标准
    /// - 主键列不参与修改，避免主键约束冲突
    /// </summary>
    /// <param name="targetDb">
    /// 目标数据库客户端
    /// </param>
    /// <param name="dbTableInfo">
    /// sourceDb表信息
    /// </param>
    /// <param name="sourceColumns">
    /// 源表的列信息列表
    /// </param>
    /// <param name="cancellationToken">
    /// 取消令牌
    /// </param>
    private void UpdateTableSchema(ISqlSugarClient targetDb, DbTableInfo dbTableInfo, List<DbColumnInfo> sourceColumns, CancellationToken cancellationToken)
    {
        // 获取目标表的列信息
        var targetColumns = targetDb.DbMaintenance.GetColumnInfosByTableName(dbTableInfo.Name, false);
        // 构建目标列名到列信息的映射，便于快速查找
        var targetColumnMap = targetColumns.ToDictionary(c => c.DbColumnName, c => c, StringComparer.OrdinalIgnoreCase);
        // 构建源列名集合，便于判断目标表是否存在多余列
        var sourceColumnNames = sourceColumns.Select(c => c.DbColumnName).ToHashSet(StringComparer.OrdinalIgnoreCase);

        // 遍历源表列：添加新列或修改已存在但定义不同的列
        foreach (var sourceColumn in sourceColumns)
        {
            // 目标表不存在该列，则添加新列
            if (!targetColumnMap.TryGetValue(sourceColumn.DbColumnName, out var targetColumn))
            {
                AddColumn(targetDb, dbTableInfo.Name, sourceColumn);
                // 单列 AddColumn 不自动带 COMMENT，需单独同步列注释
                SyncColumnDescription(targetDb, dbTableInfo.Name, sourceColumn);
            }
            else
            {
                // 目标表存在该列但结构定义不同，则修改列定义
                if (!IsColumnStructureEqual(sourceColumn, targetColumn))
                {
                    UpdateColumn(targetDb, dbTableInfo.Name, sourceColumn);
                }
                // 列注释不同则单独同步（UpdateColumn 生成的 SQL 不含 COMMENT）
                if (!string.Equals(sourceColumn.ColumnDescription, targetColumn.ColumnDescription, StringComparison.Ordinal))
                {
                    SyncColumnDescription(targetDb, dbTableInfo.Name, sourceColumn);
                }
            }
        }

        // 删除目标表存在但源表不存在的多余列，确保结构与源表一致
        foreach (var targetColumn in targetColumns)
        {
            if (!sourceColumnNames.Contains(targetColumn.DbColumnName))
            {
                DropColumn(targetDb, dbTableInfo.Name, targetColumn.DbColumnName);
            }
        }
    }

    /// <summary>
    /// 判断源列与目标列的结构定义是否一致
    /// 比较数据类型、长度、小数位数、是否可空、是否自增
    /// 注意：列注释（ColumnDescription）单独在 SyncColumnDescription 中同步，不在此比较
    /// </summary>
    /// <param name="source">
    /// 源列信息
    /// </param>
    /// <param name="target">
    /// 目标列信息
    /// </param>
    /// <returns>
    /// 结构一致返回 true，否则返回 false
    /// </returns>
    private bool IsColumnStructureEqual(DbColumnInfo source, DbColumnInfo target)
    {
        // 比较数据类型（忽略大小写）
        if (!string.Equals(source.DataType, target.DataType, StringComparison.OrdinalIgnoreCase)) return false;
        // 整数类型的“长度”是显示宽度（display width），MySQL 8.0+ 已移除该概念（目标库无法保留），
        // 因此对整数类型跳过长度比较，避免源 int(11) 与目标 int 永远不一致导致反复无效同步
        if (!IsIntegerType(source.DataType) && source.Length != target.Length) return false;
        // 比较注释
        if (source.ColumnDescription != target.ColumnDescription) return false;
        // 比较小数位数
        if (source.DecimalDigits != target.DecimalDigits) return false;
        // 比较是否可空
        if (source.IsNullable != target.IsNullable) return false;
        // 比较是否自增
        if (source.IsIdentity != target.IsIdentity) return false;
        return true;
    }

    /// <summary>
    /// 判断列类型是否为 MySQL 整数类型（int/tinyint/smallint/mediumint/bigint）
    /// 整数类型的“长度”本质是显示宽度，MySQL 8.0+ 已移除，同步时无需比较
    /// </summary>
    /// <param name="dataType">
    /// 列数据类型
    /// </param>
    /// <returns>
    /// 整数类型返回 true
    /// </returns>
    private static bool IsIntegerType(string? dataType)
    {
        // 空类型直接返回 false
        if (dataType.IsNullOrEmpty()) return false;

        // 取基础类型名，去掉可能内嵌的长度（如 int(11) -> int）
        var baseType = dataType!.Trim().ToLowerInvariant();
        var parenIndex = baseType.IndexOf('(');
        if (parenIndex >= 0)
        {
            baseType = baseType.Substring(0, parenIndex);
        }

        // 匹配 MySQL 整数类型
        return baseType is "int" or "integer" or "tinyint" or "smallint" or "mediumint" or "bigint";
    }

    /// <summary>
    /// 添加新列
    /// </summary>
    /// <param name="targetDb">
    /// 目标数据库客户端
    /// </param>
    /// <param name="tableName">
    /// 表名
    /// </param>
    /// <param name="sourceColumn">
    /// 源列信息
    /// </param>
    private void AddColumn(ISqlSugarClient targetDb, string tableName, DbColumnInfo sourceColumn)
    {
        // 使用 DbMaintenance.AddColumn 添加列
        targetDb.DbMaintenance.AddColumn(tableName, sourceColumn);
        // 记录添加列成功的日志
        DbSyncLog.Info($"为表 {tableName} 添加列 {sourceColumn.DbColumnName}");
    }

    /// <summary>
    /// 修改已存在列的定义（类型、长度等）
    /// </summary>
    /// <param name="targetDb">
    /// 目标数据库客户端
    /// </param>
    /// <param name="tableName">
    /// 表名
    /// </param>
    /// <param name="sourceColumn">
    /// 源列信息
    /// </param>
    private void UpdateColumn(ISqlSugarClient targetDb, string tableName, DbColumnInfo sourceColumn)
    {
        // 使用 DbMaintenance.UpdateColumn 修改列定义
        targetDb.DbMaintenance.UpdateColumn(tableName, sourceColumn);
        // 记录修改列成功的日志
        DbSyncLog.Info($"修改表 {tableName} 的列 {sourceColumn.DbColumnName} 定义");
    }

    /// <summary>
    /// 同步列注释（ColumnDescription）
    /// 由于 DbMaintenance.AddColumn / UpdateColumn 生成的 SQL 均不含 COMMENT，
    /// 因此列注释需要通过 DbMaintenance.AddColumnRemark 单独维护
    /// </summary>
    /// <param name="targetDb">
    /// 目标数据库客户端
    /// </param>
    /// <param name="tableName">
    /// 表名
    /// </param>
    /// <param name="sourceColumn">
    /// 源列信息
    /// </param>
    private void SyncColumnDescription(ISqlSugarClient targetDb, string tableName, DbColumnInfo sourceColumn)
    {
        // 源列无注释时跳过（AddColumnRemark 要求描述非空）
        if (sourceColumn.ColumnDescription.IsNullOrEmpty())
        {
            return;
        }
        // 使用 AddColumnRemark 同步列注释（参数顺序：列名、表名、描述）
        targetDb.DbMaintenance.AddColumnRemark(sourceColumn.DbColumnName, tableName, sourceColumn.ColumnDescription);
        // 记录同步列注释日志
        DbSyncLog.Info($"同步表 {tableName} 的列 {sourceColumn.DbColumnName} 注释");
    }

    /// <summary>
    /// 删除目标表存在但源表不存在的多余列
    /// </summary>
    /// <param name="targetDb">
    /// 目标数据库客户端
    /// </param>
    /// <param name="tableName">
    /// 表名
    /// </param>
    /// <param name="columnName">
    /// 列名
    /// </param>
    private void DropColumn(ISqlSugarClient targetDb, string tableName, string columnName)
    {
        // 使用 DbMaintenance.DropColumn 删除列
        targetDb.DbMaintenance.DropColumn(tableName, columnName);
        // 记录删除列成功的日志
        DbSyncLog.Info($"删除表 {tableName} 的多余列 {columnName}");
    }


    /// <summary>
    /// 获取 BIT 类型的默认值
    /// 将 MySQL 的 BIT 类型默认值格式（b'0'、b'1'）转换为 SqlSugar 可识别的格式（0、1）
    /// </summary>
    /// <param name="column">
    /// 列信息
    /// </param>
    /// <returns>
    /// 转换后的默认值
    /// </returns>
    private string GetBitDefaultValue(DbColumnInfo column)
    {
        // 检查数据类型或默认值是否为空
        if (column.DataType.IsNullOrEmpty() || column.DefaultValue.IsNullOrEmpty())
        {
            return column.DefaultValue;
        }

        // 只对 BIT 类型做特殊处理
        if (column.DataType.ToLower().Contains("bit"))
        {
            // 根据目标数据库类型返回合适的默认值格式
            return column.DefaultValue switch
            {
                "b'0'" => "0",     // 转换为数字 0
                "b'1'" => "1",     // 转换为数字 1
                _ => "0"
            };
        }
        return column.DefaultValue;
    }

    /// <summary>
    /// 检查是否在计划的时间范围内
    /// 判断当前时间是否在配置的同步时间段内
    /// 
    /// 判断逻辑：
    /// 1. 如果没有配置开始时间和结束时间，则始终返回 true
    /// 2. 如果开始时间 <= 结束时间，则判断当前时间是否在 [开始时间, 结束时间] 范围内
    /// 3. 如果开始时间 > 结束时间（跨天），则判断当前时间是否在 [开始时间, 23:59:59] 或 [00:00:00, 结束时间] 范围内
    /// 
    /// 示例：
    /// - 开始时间 09:00，结束时间 18:00：只在 09:00-18:00 之间执行
    /// - 开始时间 22:00，结束时间 06:00：在 22:00-23:59 和 00:00-06:00 之间执行
    /// </summary>
    /// <param name="config">
    /// 同步配置，包含开始时间和结束时间
    /// </param>
    /// <returns>
    /// 如果当前时间在计划的时间范围内返回 true，否则返回 false
    /// </returns>
    private bool IsWithinScheduledTime(DatabaseSyncConfig config)
    {
        // 如果没有配置开始时间和结束时间，则始终返回 true
        if (!config.StartTime.HasValue || !config.EndTime.HasValue)
        {
            return true;
        }

        // 获取当前时间
        var now = DateTime.Now;
        var currentTime = now.TimeOfDay;
        var startTime = config.StartTime.Value;
        var endTime = config.EndTime.Value;

        // 如果开始时间 <= 结束时间，判断当前时间是否在 [开始时间, 结束时间] 范围内
        if (startTime <= endTime)
        {
            return currentTime >= startTime && currentTime <= endTime;
        }
        else
        {
            // 如果开始时间 > 结束时间（跨天），判断当前时间是否在 [开始时间, 23:59:59] 或 [00:00:00, 结束时间] 范围内
            return currentTime >= startTime || currentTime <= endTime;
        }
    }



    /// <summary>
    /// 对比两个数据库的差异
    /// </summary>
    /// <param name="sourceDatabase">
    /// 源数据库配置
    /// </param>
    /// <param name="targetDatabase">
    /// 目标数据库配置
    /// </param>
    /// <returns>
    /// 差异对比结果
    /// </returns>
    public ComparisonResult CompareDatabases(DatabaseConnectionConfig sourceDatabase, DatabaseConnectionConfig targetDatabase)
    {
        var result = new ComparisonResult();

        // 设置数据库信息
        result.SourceDatabaseInfo = $"{sourceDatabase.DatabaseType} - {sourceDatabase.Server}:{sourceDatabase.Port}/{sourceDatabase.Database}";
        result.TargetDatabaseInfo = $"{targetDatabase.DatabaseType} - {targetDatabase.Server}:{targetDatabase.Port}/{targetDatabase.Database}";

        // 创建源数据库连接
        using var sourceDb = CreateSqlSugarClient(sourceDatabase);
        // 创建目标数据库连接
        using var targetDb = CreateSqlSugarClient(targetDatabase);

        // 获取源数据库的所有表信息
        var sourceTables = sourceDb.DbMaintenance.GetTableInfoList(false);
        // 获取目标数据库的所有表信息
        var targetTables = targetDb.DbMaintenance.GetTableInfoList(false);

        // 对比表差异（包含字段差异）
        CompareTableDifferences(sourceDb, targetDb, sourceTables, targetTables, result.TableDifferences);

        // 设置差异统计（只回计数，句子由前端按语言拼）
        int addedTables = result.TableDifferences.Count(t => t.Status == DifferenceStatus.Added);
        int deletedTables = result.TableDifferences.Count(t => t.Status == DifferenceStatus.Removed);
        int modifiedTables = result.TableDifferences.Count(t => t.Status == DifferenceStatus.Modified);
        int addedColumns = result.TableDifferences.Sum(t => t.ColumnDifferences.Count(c => c.Status == DifferenceStatus.Added));
        int deletedColumns = result.TableDifferences.Sum(t => t.ColumnDifferences.Count(c => c.Status == DifferenceStatus.Removed));
        int modifiedColumns = result.TableDifferences.Sum(t => t.ColumnDifferences.Count(c => c.Status == DifferenceStatus.Modified));

        result.DifferenceSummary = new DifferenceSummary
        {
            AddedTables = addedTables,
            RemovedTables = deletedTables,
            ModifiedTables = modifiedTables,
            AddedColumns = addedColumns,
            RemovedColumns = deletedColumns,
            ModifiedColumns = modifiedColumns,
        };

        return result;
    }

    /// <summary>
    /// 对比表差异（包含字段差异）
    /// </summary>
    /// <param name="sourceDb">
    /// 源数据库连接
    /// </param>
    /// <param name="targetDb">
    /// 目标数据库连接
    /// </param>
    /// <param name="sourceTables">
    /// 源数据库表信息列表
    /// </param>
    /// <param name="targetTables">
    /// 目标数据库表信息列表
    /// </param>
    /// <param name="tableDifferences">
    /// 表差异列表
    /// </param>
    private void CompareTableDifferences(ISqlSugarClient sourceDb, ISqlSugarClient targetDb, List<DbTableInfo> sourceTables, List<DbTableInfo> targetTables, List<TableDifference> tableDifferences)
    {
        // 预构建目标表字典与源表名集合，将公共表遍历中的 First()/Except()/Intersect() 线性查找优化为 O(1)
        var targetTableMap = targetTables.ToDictionary(t => t.Name);
        var sourceTableNameSet = sourceTables.Select(t => t.Name).ToHashSet();

        // 源有目标无 -> 删除
        foreach (var sourceTable in sourceTables)
        {
            if (!targetTableMap.ContainsKey(sourceTable.Name))
            {
                tableDifferences.Add(new TableDifference
                {
                    TableName = sourceTable.Name,
                    Status = DifferenceStatus.Removed,
                    DetailKind = DifferenceKind.TargetMissing,
                });
            }
        }

        // 目标有源无 -> 新增
        foreach (var targetTable in targetTables)
        {
            if (!sourceTableNameSet.Contains(targetTable.Name))
            {
                tableDifferences.Add(new TableDifference
                {
                    TableName = targetTable.Name,
                    Status = DifferenceStatus.Added,
                    DetailKind = DifferenceKind.SourceMissing,
                });
            }
        }

        // 公共表：对比表属性差异与字段差异
        foreach (var sourceTable in sourceTables)
        {
            if (!targetTableMap.TryGetValue(sourceTable.Name, out var targetTable))
            {
                continue;
            }

            // 对比表描述（差异明细只存标识与源/目标值，句子由前端拼）
            bool hasTableDifference = sourceTable.Description != targetTable.Description;

            // 创建表差异对象
            var tableDifference = new TableDifference
            {
                TableName = sourceTable.Name,
                Status = hasTableDifference ? DifferenceStatus.Modified : DifferenceStatus.Same,
                DetailKind = hasTableDifference ? DifferenceKind.Changed : string.Empty,
                DetailFields = hasTableDifference
                    ?
                    [
                        new DifferenceField
                        {
                            Key = "description",
                            Source = sourceTable.Description,
                            Target = targetTable.Description,
                        },
                    ]
                    : [],
            };

            // 对比字段差异
            CompareColumnDifferences(sourceDb, targetDb, sourceTable.Name, tableDifference.ColumnDifferences);

            // 如果表有差异或者表的字段有差异，添加到差异列表
            if (hasTableDifference || tableDifference.ColumnDifferences.Count > 0)
            {
                // 如果表本身没有差异，但字段有差异，将表状态改为修改
                if (!hasTableDifference && tableDifference.ColumnDifferences.Count > 0)
                {
                    tableDifference.Status = DifferenceStatus.Modified;
                }
                tableDifferences.Add(tableDifference);
            }
        }

        // 只显示有差异的表，不显示相同的表
    }

    /// <summary>
    /// 对比字段差异
    /// </summary>
    /// <param name="sourceDb">
    /// 源数据库连接
    /// </param>
    /// <param name="targetDb">
    /// 目标数据库连接
    /// </param>
    /// <param name="tableName">
    /// 表名
    /// </param>
    /// <param name="columnDifferences">
    /// 字段差异列表
    /// </param>
    private void CompareColumnDifferences(ISqlSugarClient sourceDb, ISqlSugarClient targetDb, string tableName, List<ColumnDifference> columnDifferences)
    {
        // 获取源数据库表的字段信息
        var sourceColumns = sourceDb.DbMaintenance.GetColumnInfosByTableName(tableName, false);
        // 获取目标数据库表的字段信息
        var targetColumns = targetDb.DbMaintenance.GetColumnInfosByTableName(tableName, false);

        // 预构建字段名映射，将公共字段遍历中的 First()/Except()/Intersect() 线性查找优化为 O(1)
        var sourceColumnMap = sourceColumns.ToDictionary(c => c.DbColumnName);
        var targetColumnMap = targetColumns.ToDictionary(c => c.DbColumnName);

        // 源有目标无 -> 删除
        foreach (var sourceColumn in sourceColumns)
        {
            if (!targetColumnMap.ContainsKey(sourceColumn.DbColumnName))
            {
                columnDifferences.Add(new ColumnDifference
                {
                    TableName = tableName,
                    ColumnName = sourceColumn.DbColumnName,
                    SourceType = sourceColumn.DataType,
                    TargetType = "",
                    Status = DifferenceStatus.Removed,
                    DetailKind = DifferenceKind.TargetMissing,
                });
            }
        }

        // 目标有源无 -> 新增
        foreach (var targetColumn in targetColumns)
        {
            if (!sourceColumnMap.ContainsKey(targetColumn.DbColumnName))
            {
                columnDifferences.Add(new ColumnDifference
                {
                    TableName = tableName,
                    ColumnName = targetColumn.DbColumnName,
                    SourceType = "",
                    TargetType = targetColumn.DataType,
                    Status = DifferenceStatus.Added,
                    DetailKind = DifferenceKind.SourceMissing,
                });
            }
        }

        // 公共字段：对比类型、可空、主键、长度、小数位、默认值、描述等属性
        foreach (var sourceColumn in sourceColumns)
        {
            if (!targetColumnMap.TryGetValue(sourceColumn.DbColumnName, out var targetColumn))
            {
                continue;
            }

            // 累积属性差异（只存标识 + 源/目标值，句子由前端按语言拼）
            var differences = new List<DifferenceField>();

            // 对比字段类型
            if (sourceColumn.DataType != targetColumn.DataType)
                differences.Add(NewField("type", sourceColumn.DataType, targetColumn.DataType));

            // 对比是否可空
            if (sourceColumn.IsNullable != targetColumn.IsNullable)
                differences.Add(NewField("nullable", sourceColumn.IsNullable, targetColumn.IsNullable));

            // 对比是否主键
            if (sourceColumn.IsPrimarykey != targetColumn.IsPrimarykey)
                differences.Add(NewField("primaryKey", sourceColumn.IsPrimarykey, targetColumn.IsPrimarykey));

            // 对比长度
            if (sourceColumn.Length != targetColumn.Length && !sourceColumn.IsPrimarykey)
                differences.Add(NewField("length", sourceColumn.Length, targetColumn.Length));

            // 对比小数位数
            if (sourceColumn.DecimalDigits != targetColumn.DecimalDigits)
                differences.Add(NewField("scale", sourceColumn.DecimalDigits, targetColumn.DecimalDigits));

            // 对比默认值
            if (sourceColumn.DefaultValue != targetColumn.DefaultValue)
                differences.Add(NewField("defaultValue", sourceColumn.DefaultValue, targetColumn.DefaultValue));

            // 对比描述
            if (sourceColumn.ColumnDescription != targetColumn.ColumnDescription)
                differences.Add(NewField("description", sourceColumn.ColumnDescription, targetColumn.ColumnDescription));

            // 仅当存在差异时才添加记录
            if (differences.Count > 0)
            {
                columnDifferences.Add(new ColumnDifference
                {
                    TableName = tableName,
                    ColumnName = sourceColumn.DbColumnName,
                    SourceType = sourceColumn.DataType,
                    TargetType = targetColumn.DataType,
                    Status = DifferenceStatus.Modified,
                    DetailKind = DifferenceKind.Changed,
                    DetailFields = differences,
                });
            }
        }
    }

    /// <summary>
    /// 构造一条属性差异（把源/目标值转成数据字符串，不做任何文案拼接）。
    /// </summary>
    private static DifferenceField NewField(string key, object? source, object? target) =>
        new()
        {
            Key = key,
            Source = source?.ToString(),
            Target = target?.ToString(),
        };
}
