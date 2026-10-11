using Yuandl.DevTools.Services.DatabaseSync;
using Yuandl.Entity.Enums.DatabaseSync;
using Yuandl.Entity.Models;
using Yuandl.Entity.Models.DatabaseSync;
using Yuandl.Entity.ExtModels;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>native</c> 域宿主对象——数据库同步（DatabaseSync 页）。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么全在 C# 侧</b>：源/目标库的读写、备份还原（外部 CLI：mysqldump / expdp /
/// pg_dump / sqlcmd）、连接字符串解析都要触达**系统边界与真实数据库**，浏览器不可能完成。
/// 任务清单落 SQLite（<see cref="DatabaseSyncTaskStore"/>），同理必须留在宿主。
/// </para>
/// <para>
/// <b>会话状态留在宿主侧</b>：<see cref="DatabaseSyncService"/> 持有运行中的任务字典、
/// 取消令牌与进度快照，无法跨 COM 序列化；前端只持有从 <c>dbsync.*</c> 收到的镜像。
/// </para>
/// <para>
/// <b>提示文案归 Vue</b>：旧版状态栏文案（"正在备份源数据库到：…"、"源数据库 连接成功"、
/// "已启动定时同步，间隔 60 分钟" …）由页面的状态机驱动，属界面内容，故这里只回<b>事实</b>
/// （是否成功、错误码、超时秒数、文件路径），由 Vue 拼话术；只有底层库抛出的原始错误消息
/// 经 <c>BridgeResult.Failure</c> 原样透出。
/// </para>
/// <para>
/// <b>旧版的 1 秒"模拟耗时"</b>（<c>CompareDatabaseDifferences</c> 里的
/// <c>await Task.Delay(1000)</c>）未搬运 —— 它不产出任何可观察结果，只是开发期占位。
/// </para>
/// </remarks>
public sealed partial class NativeBridge
{
    private readonly object _dbSyncGate = new();

    private DatabaseSyncService? _dbSync;
    private DatabaseSyncTaskStore? _dbSyncStore;

    // ---------------------------------------------------------------------
    // 任务清单
    // ---------------------------------------------------------------------

    /// <summary>取全部同步任务（按创建时间升序，等价旧 VM 的 <c>LoadSyncTasks</c>）。</summary>
    /// <remarks>读到的实体经 <c>Read</c> 解密连接配置后返回，前端拿到的是明文配置。</remarks>
    public Task<string> DbSyncListTasks()
    {
        lock (_dbSyncGate)
        {
            (DatabaseSyncTaskStore? store, string? dbError) = ResolveStoreLocked();
            if (store is null)
            {
                return Task.FromResult(FailDbNotConfigured(dbError));
            }

            var tasks = new List<DatabaseSyncConfig>();
            foreach (DatabaseSyncInfo info in store.QueryAll())
            {
                var config = new DatabaseSyncConfig();
                config.Read(info);
                tasks.Add(config);
            }

            return Task.FromResult(BridgeResult.OkJson(new { tasks }));
        }
    }

    /// <summary>新建一个默认同步任务并落库（等价旧 VM 的 <c>OnAddSyncTask</c>，含全套默认值）。</summary>
    public Task<string> DbSyncAddTask()
    {
        lock (_dbSyncGate)
        {
            (DatabaseSyncTaskStore? store, string? dbError) = ResolveStoreLocked();
            if (store is null)
            {
                return Task.FromResult(FailDbNotConfigured(dbError));
            }

            var newTask = new DatabaseSyncConfig
            {
                Name = "新同步任务",
                Description = "请配置同步任务",
                SourceDatabase = new DatabaseConnectionConfig
                {
                    Name = "源数据库",
                    DatabaseType = DatabaseTypeEnum.MySQL,
                    Server = "localhost",
                    Port = 3306,
                    Database = "test_db",
                    Username = "root",
                    Password = "root"
                },
                TargetDatabase = new DatabaseConnectionConfig
                {
                    Name = "目标数据库",
                    DatabaseType = DatabaseTypeEnum.MySQL,
                    Server = "localhost",
                    Port = 3306,
                    Database = "test_db",
                    Username = "root",
                    Password = "root"
                },
                SyncMode = SyncModeEnum.Once,
                SyncContent = SyncContentTypeEnum.SchemaAndData,
                IntervalMinutes = 60,
                IsEnabled = true,
                CreateTime = DateTime.Now
            };

            var info = new DatabaseSyncInfo();
            newTask.Write(info);
            info.Id = store.Insert(info);
            if (info.Id > 0)
            {
                newTask.Id = info.Id;
            }

            return Task.FromResult(BridgeResult.OkJson(new { task = newTask, id = info.Id }));
        }
    }

    /// <summary>保存同步任务（有主键则更新，否则插入并回填主键）。</summary>
    /// <param name="configJson">任务的 JSON（<see cref="DatabaseSyncConfig"/>，camelCase）。</param>
    public Task<string> DbSyncSaveTask(string configJson)
    {
        if (!TryReadConfig(configJson, out DatabaseSyncConfig? config, out string? error))
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidConfig", error!));
        }

        lock (_dbSyncGate)
        {
            (DatabaseSyncTaskStore? store, string? dbError) = ResolveStoreLocked();
            if (store is null)
            {
                return Task.FromResult(FailDbNotConfigured(dbError));
            }

            var info = new DatabaseSyncInfo();
            config!.Write(info);

            int affected;
            if (config.Id > 0)
            {
                affected = store.Update(info);
            }
            else
            {
                info.Id = store.Insert(info);
                affected = info.Id > 0 ? 1 : 0;
            }

            return Task.FromResult(BridgeResult.OkJson(new { id = info.Id, affected }));
        }
    }

    /// <summary>按主键删除同步任务。</summary>
    /// <param name="taskId">任务主键（字符串形态，桥接参数只支持字符串）。</param>
    public Task<string> DbSyncDeleteTask(string taskId)
    {
        if (!TryReadId(taskId, out int id))
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidId", $"任务 ID 不合法：{taskId}"));
        }

        lock (_dbSyncGate)
        {
            (DatabaseSyncTaskStore? store, string? dbError) = ResolveStoreLocked();
            if (store is null)
            {
                return Task.FromResult(FailDbNotConfigured(dbError));
            }

            int removed = store.Delete(id);
            return Task.FromResult(BridgeResult.OkJson(new { removed }));
        }
    }

    // ---------------------------------------------------------------------
    // 连接测试与连接字符串解析
    // ---------------------------------------------------------------------

    /// <summary>
    /// 测试数据库连接。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 旧 VM（<c>TestConnectionAsync</c>）把同步的 <c>CheckConnection</c> 丢到线程池，
    /// 再用 <c>WaitAsync</c> 限时，以免数据库不可达时阻塞到 TCP 超时、冻住界面；
    /// 这里**逐字复刻**该策略：等待上限取 <c>config.ConnectionTimeout</c>，
    /// 未配置或非正数时兜底 15 秒。
    /// </para>
    /// <para>
    /// 返回的是<b>事实而非话术</b>：<c>{ ok, timedOut, timeoutSeconds }</c>，
    /// 由前端决定说"连接成功 / 连接失败 / 连接超时（超过 N 秒）…"。
    /// </para>
    /// </remarks>
    /// <param name="configJson">数据库连接配置的 JSON。</param>
    public async Task<string> DbSyncTestConnection(string configJson)
    {
        if (!TryReadConfig(configJson, out DatabaseConnectionConfig? config, out string? error))
        {
            return BridgeResult.FailJson("InvalidConfig", error!);
        }

        int timeoutSeconds = config!.ConnectionTimeout > 0 ? config.ConnectionTimeout!.Value : 15;
        var timeout = TimeSpan.FromSeconds(timeoutSeconds);

        try
        {
            bool ok = await Task.Run(() => GetOrCreateServiceLocked().TestConnection(config))
                .WaitAsync(timeout)
                .ConfigureAwait(false);
            return BridgeResult.OkJson(new { ok, timedOut = false, timeoutSeconds });
        }
        catch (TimeoutException)
        {
            return BridgeResult.OkJson(new { ok = false, timedOut = true, timeoutSeconds });
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson("TestFailed", ex.Message);
        }
    }

    /// <summary>解析连接字符串并自动识别数据库类型（等价旧 VM 的 <c>PasteSql</c> 解析段）。</summary>
    /// <remarks>
    /// 剪贴板读取仍由前端发起（<c>native.ReadClipboardText</c>）后把文本传进来 ——
    /// 这样"读哪儿的内容"与"怎么解析"两件事解耦，也避免宿主侧再碰一次剪贴板。
    /// </remarks>
    /// <param name="connectionString">连接字符串文本。</param>
    public Task<string> DbSyncParseConnectionString(string connectionString)
    {
        try
        {
            (DatabaseTypeEnum dbType, DatabaseConnectionConfig config) =
                ConnectionStringParserFactory.ParseAuto(connectionString);
            return Task.FromResult(BridgeResult.OkJson(new { databaseType = dbType, config }));
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJson("ParseFailed", ex.Message));
        }
    }

    // ---------------------------------------------------------------------
    // 备份 / 还原
    // ---------------------------------------------------------------------

    /// <summary>备份数据库到指定目录（目标目录由前端经 <c>file.PickFolder</c> 选定）。</summary>
    /// <param name="configJson">数据库连接配置的 JSON。</param>
    /// <param name="targetDirectory">备份文件保存目录（不存在会自动创建）。</param>
    public async Task<string> DbSyncBackup(string configJson, string targetDirectory)
    {
        if (!TryReadConfig(configJson, out DatabaseConnectionConfig? config, out string? error))
        {
            return BridgeResult.FailJson("InvalidConfig", error!);
        }

        try
        {
            string filePath = await GetOrCreateServiceLocked()
                .BackupDatabaseAsync(config!, targetDirectory)
                .ConfigureAwait(false);
            return BridgeResult.OkJson(new { filePath });
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson("BackupFailed", ex.Message);
        }
    }

    /// <summary>从备份文件还原数据库（备份文件由前端经 <c>file.PickOpen</c> 选定）。</summary>
    /// <param name="configJson">数据库连接配置的 JSON。</param>
    /// <param name="backupFilePath">备份文件完整路径。</param>
    public async Task<string> DbSyncRestore(string configJson, string backupFilePath)
    {
        if (!TryReadConfig(configJson, out DatabaseConnectionConfig? config, out string? error))
        {
            return BridgeResult.FailJson("InvalidConfig", error!);
        }

        try
        {
            await GetOrCreateServiceLocked().RestoreDatabaseAsync(config!, backupFilePath).ConfigureAwait(false);
            return BridgeResult.OkJson(new { ok = true });
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson("RestoreFailed", ex.Message);
        }
    }

    // ---------------------------------------------------------------------
    // 差异对比
    // ---------------------------------------------------------------------

    /// <summary>
    /// 对比源/目标库差异（含逐表、逐列明细）。
    /// </summary>
    /// <remarks>
    /// 旧 VM 在对比前先各做一次连接测试，失败则只改状态栏文案；这里保留该顺序，
    /// 但把两种失败拆成不同错误码（<c>SourceUnreachable</c> / <c>TargetUnreachable</c>），
    /// 前端据此区分"源数据库连接失败"与"目标数据库连接失败"。
    /// 两次测试与对比本身都放到线程池执行（旧版直接在 UI 线程跑，数据库不可达时会卡界面）。
    /// </remarks>
    /// <param name="sourceJson">源数据库连接配置的 JSON。</param>
    /// <param name="targetJson">目标数据库连接配置的 JSON。</param>
    public async Task<string> DbSyncCompare(string sourceJson, string targetJson)
    {
        if (!TryReadConfig(sourceJson, out DatabaseConnectionConfig? source, out string? sourceError))
        {
            return BridgeResult.FailJson("InvalidConfig", $"源数据库配置不合法：{sourceError}");
        }

        if (!TryReadConfig(targetJson, out DatabaseConnectionConfig? target, out string? targetError))
        {
            return BridgeResult.FailJson("InvalidConfig", $"目标数据库配置不合法：{targetError}");
        }

        try
        {
            DatabaseSyncService service = GetOrCreateServiceLocked();

            bool sourceOk = await Task.Run(() => service.TestConnection(source!)).ConfigureAwait(false);
            if (!sourceOk)
            {
                return BridgeResult.FailJson("SourceUnreachable", "源数据库连接失败");
            }

            bool targetOk = await Task.Run(() => service.TestConnection(target!)).ConfigureAwait(false);
            if (!targetOk)
            {
                return BridgeResult.FailJson("TargetUnreachable", "目标数据库连接失败");
            }

            ComparisonResult result = await Task.Run(() => service.CompareDatabases(source!, target!))
                .ConfigureAwait(false);
            return BridgeResult.OkJson(result);
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson("CompareFailed", ex.Message);
        }
    }

    // ---------------------------------------------------------------------
    // 同步执行
    // ---------------------------------------------------------------------

    /// <summary>
    /// 启动同步（一次或定时，由任务的 <c>syncMode</c> 决定）。
    /// </summary>
    /// <remarks>进度经 <c>dbsync.progress</c> 回推，结束经 <c>dbsync.completed</c> 回推。</remarks>
    /// <param name="configJson">同步任务配置的 JSON。</param>
    /// <returns>宿主分配的任务 ID。</returns>
    public async Task<string> DbSyncStartSync(string configJson)
    {
        if (!TryReadConfig(configJson, out DatabaseSyncConfig? config, out string? error))
        {
            return BridgeResult.FailJson("InvalidConfig", error!);
        }

        try
        {
            var progress = new Progress<SyncTaskProgress>(p => _eventHub.Publish(
                HostMessageNames.DbSyncProgress,
                new
                {
                    taskId = p.TaskId,
                    taskName = p.TaskName,
                    totalTables = p.TotalTables,
                    completedTables = p.CompletedTables,
                    overallProgress = p.OverallProgress,
                    status = (int)p.Status,
                    currentTableName = p.CurrentTableName,
                    elapsedSeconds = p.ElapsedSeconds,
                    estimatedRemainingSeconds = p.EstimatedRemainingSeconds,
                    message = p.Message,
                    totalRows = p.TotalRows,
                    syncedRows = p.SyncedRows,
                }));

            int taskId = await GetOrCreateServiceLocked().StartAsync(config!, progress).ConfigureAwait(false);
            return BridgeResult.OkJson(new { taskId });
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson("StartFailed", ex.Message);
        }
    }

    /// <summary>停止指定任务的定时同步（等价旧 VM 的 <c>StopSyncAsync</c>）。</summary>
    /// <param name="taskId">宿主在启动时返回的任务 ID。</param>
    public async Task<string> DbSyncStopSync(string taskId)
    {
        if (!TryReadId(taskId, out int id))
        {
            return BridgeResult.FailJson("InvalidId", $"任务 ID 不合法：{taskId}");
        }

        try
        {
            await GetOrCreateServiceLocked().StopAsync(id).ConfigureAwait(false);
            return BridgeResult.OkJson(new { ok = true });
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson("StopFailed", ex.Message);
        }
    }

    /// <summary>释放数据库同步会话（页面卸载时调用；旧版无对应代码，见差异表）。</summary>
    /// <remarks>
    /// <para>
    /// 不释放的话，用户每次进页面都会累积一个 SQLite 连接池与定时同步循环。
    /// </para>
    /// <para>
    /// <b>必须同时停掉在跑的任务</b>：进度回推是 <see cref="DatabaseSyncService"/> 启动时
    /// 由桥接层塞进去的 <c>Progress&lt;SyncTaskProgress&gt;</c> 委托发出的，它直接闭包持有
    /// <c>_eventHub</c>，与 <c>SyncCompleted</c> 订阅无关 —— 只解绑事件、不停任务的话，
    /// 换页后那个孤儿任务会继续往新页面推 <c>dbsync.progress</c>（任务名对不上、
    /// 还可能带着已失效库路径的报错）。
    /// </para>
    /// </remarks>
    public async Task<string> DbSyncReset()
    {
        DatabaseSyncService? service;
        DatabaseSyncTaskStore? store;
        lock (_dbSyncGate)
        {
            service = _dbSync;
            store = _dbSyncStore;
            _dbSync = null;
            _dbSyncStore = null;
        }

        if (service is not null)
        {
            // 先解绑再停：停任务过程中若还有事件分发，不应再推给前端
            service.SyncCompleted -= OnDbSyncCompleted;

            foreach (DatabaseSyncConfig running in service.GetRunningTasks())
            {
                try
                {
                    await service.StopAsync(running.Id).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    // 停止失败不应阻断释放流程（页面对应的会话已经作废）
                    DbSyncLog.Warn(ex, $"停止同步任务 {running.Id} 失败");
                }
            }
        }

        store?.Dispose();
        return BridgeResult.OkJson(new { reset = true });
    }

    // ---------------------------------------------------------------------
    // 内部辅助
    // ---------------------------------------------------------------------

    /// <summary>取任务库实例，无则创建（调用方须持锁）。</summary>
    /// <summary>
    /// 取任务库实例，无则创建（调用方须持锁）。
    /// </summary>
    /// <returns>
    /// <c>Store</c> 为 <see langword="null"/> 表示数据库未配置；<c>Error</c> 是给前端的原话说明。
    /// 配置修好后下一次调用会重试，无需重启。
    /// </returns>
    private (DatabaseSyncTaskStore? Store, string? Error) ResolveStoreLocked()
    {
        if (_dbSyncStore is not null)
        {
            return (_dbSyncStore, null);
        }

        (DatabaseSyncTaskStore? store, string? problem) = DatabaseSyncTaskStore.Create();
        _dbSyncStore = store;
        return (store, problem);
    }

    /// <summary>取同步服务实例，无则创建并挂上完成事件（调用方须持锁）。</summary>
    private DatabaseSyncService GetOrCreateServiceLocked()
    {
        if (_dbSync is null)
        {
            _dbSync = new DatabaseSyncService();
            _dbSync.SyncCompleted += OnDbSyncCompleted;
        }

        return _dbSync;
    }

    /// <summary>把服务层的同步完成事件转成 <c>dbsync.completed</c> 消息。</summary>
    private void OnDbSyncCompleted(object? sender, SyncEventArgs e) =>
        _eventHub.Publish(HostMessageNames.DbSyncCompleted, new
        {
            taskId = e.TaskId,
            taskName = e.TaskName,
            status = (int)e.Status,
            message = e.Message,
            isComple = e.IsComple,
        });

    /// <summary>反序列化一段配置 JSON；失败时给出 <paramref name="error"/>。</summary>
    /// <returns>成功为 <c>true</c>。</returns>
    private static bool TryReadConfig<T>(string json, out T? config, out string? error)
        where T : class
    {
        error = null;
        config = null;

        if (string.IsNullOrWhiteSpace(json))
        {
            error = "配置内容为空";
            return false;
        }

        try
        {
            config = BridgeJson.Deserialize<T>(json);
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }

        if (config is null)
        {
            error = "配置内容无法解析";
            return false;
        }

        return true;
    }

    /// <summary>按桥接约定解析字符串参数里的整型 ID。</summary>
    private static bool TryReadId(string value, out int id) =>
        int.TryParse(value, out id) && id > 0;
}
