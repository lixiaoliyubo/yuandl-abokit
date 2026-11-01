// 【宿主桥接】Yuandl.DevTools/Bridge/database/NativeBridge.DataBrowse.cs
// 【前端入口】Yuandl.Web/src/api/host.ts —— hostApi.native.*
// 【调用链】页面 .vue → hostApi.<域>.<方法> → invokeDomain → 本文件方法 → Yuandl.Platform / Yuandl.Services 服务层
using Yuandl.Services.DataBrowse;
using Yuandl.Entity.Models.DatabaseSync;
using SqlSugar;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>native</c> 域宿主对象 —— 数据库只读浏览（DatabaseBrowse 页）。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么整个功能都在 C# 侧</b>：真实数据库连接、驱动加载、方言差异（LIMIT / OFFSET FETCH /
/// ROWNUM）都不是浏览器能做到的；SqlSugar 已在宿主（同步页引入），复用同一套 DbType 映射
/// 可保证「同步页能连的库，浏览页也能连」。
/// </para>
/// <para>
/// <b>只读边界</b>：所有 SQL 都过 <see cref="DatabaseBrowseService.CheckReadOnly"/>，
/// 桥接层<b>不提供</b>任何写入口（没有 Insert/Update/Execute 方法）。
/// </para>
/// <para>
/// <b>连接生命周期</b>：每次调用按 sessionId 从字典取连接配置、现场建 client、用完即弃
/// （<c>IsAutoCloseConnection = true</c>），不长期持有 Connection —— 长时间空闲的
/// 数据库连接会被服务端踢掉，复用它只会让用户看到莫名其妙的超时。
/// </para>
/// </remarks>
public sealed partial class NativeBridge
{
    /// <summary>
    /// 已登记的连接（sessionId → 配置）。仅存配置，不存 client。
    /// </summary>
    private static readonly Dictionary<string, DatabaseConnectionConfig> DbBrowseSessions = new(StringComparer.Ordinal);

    /// <summary>
    /// 保护 <see cref="DbBrowseSessions"/> 的锁（连接登记 / 取用 / 注销都在锁内完成）。
    /// </summary>
    private static readonly object DbBrowseGate = new();

    /// <summary>
    /// 登记一条连接并立即测试连通性。
    /// </summary>
    /// <param name="connectionString">完整连接串（服务端自动识别类型）</param>
    /// <returns>sessionId + 类型 + 服务端版本</returns>
    public Task<string> DbBrowseConnect(string connectionString)
    {
        return Task.Run(() =>
        {
            try
            {
                DatabaseConnectionConfig cfg = DatabaseBrowseService.ResolveConnection(connectionString);
                using ISqlSugarClient db = DatabaseBrowseService.CreateClient(cfg);
                string version = SafeVersion(db);
                string id = Guid.NewGuid().ToString("N");

                lock (DbBrowseGate)
                {
                    DbBrowseSessions[id] = cfg;
                }

                return BridgeResult.OkJson(new
                {
                    sessionId = id,
                    databaseType = cfg.DatabaseType.ToString(),
                    serverVersion = version,
                    tableCount = SafeTableCount(db),
                });
            }
            catch (Exception ex)
            {
                return BridgeResult.FailJsonFromException("QueryFailed", ex);
            }
        });
    }

    /// <summary>
    /// 释放一条连接登记。
    /// </summary>
    /// <param name="sessionId">连接会话标识。</param>
    /// <returns>固定返回 <c>{ ok: true }</c>（会话本就不存在也算释放成功）。</returns>
    public Task<string> DbBrowseDisconnect(string sessionId)
    {
        lock (DbBrowseGate)
        {
            DbBrowseSessions.Remove(sessionId);
        }
        return Task.FromResult(BridgeResult.OkJson(new { ok = true }));
    }

    /// <summary>
    /// 列出全部表与视图。
    /// </summary>
    /// <param name="sessionId">连接会话标识。</param>
    /// <returns>返回 <c>{ tables }</c>；会话失效回 <c>NoSession</c>，查询失败回 <c>QueryFailed</c>。</returns>
    public Task<string> DbBrowseTables(string sessionId)
    {
        return Task.Run(() =>
        {
            if (!TryGetDbSession(sessionId, out DatabaseConnectionConfig? cfg, out string? err))
            {
                return BridgeResult.FailJson("NoSession", err!, "pages.dbBrowse.errors.noSession", new { detail = err });
            }

            try
            {
                using ISqlSugarClient db = DatabaseBrowseService.CreateClient(cfg!);
                var svc = new DatabaseBrowseService();
                List<TableBrief> tables = svc.ListTables(db);
                return BridgeResult.OkJson(new { tables });
            }
            catch (Exception ex)
            {
                return BridgeResult.FailJsonFromException("QueryFailed", ex);
            }
        });
    }

    /// <summary>
    /// 列出某表的字段。
    /// </summary>
    /// <param name="sessionId">连接会话标识。</param>
    /// <param name="table">表名或视图名（原样拼进元数据查询）。</param>
    /// <returns>返回 <c>{ table, columns }</c>；会话失效回 <c>NoSession</c>，查询失败回 <c>QueryFailed</c>。</returns>
    public Task<string> DbBrowseColumns(string sessionId, string table)
    {
        return Task.Run(() =>
        {
            if (!TryGetDbSession(sessionId, out DatabaseConnectionConfig? cfg, out string? err))
            {
                return BridgeResult.FailJson("NoSession", err!, "pages.dbBrowse.errors.noSession", new { detail = err });
            }

            try
            {
                using ISqlSugarClient db = DatabaseBrowseService.CreateClient(cfg!);
                var svc = new DatabaseBrowseService();
                List<ColumnBrief> columns = svc.ListColumns(db, table);
                return BridgeResult.OkJson(new { table, columns });
            }
            catch (Exception ex)
            {
                return BridgeResult.FailJsonFromException("QueryFailed", ex);
            }
        });
    }

    /// <summary>
    /// 执行 SQL。桥接层只做转发 + 闸门，SQL 本体由服务校验。
    /// </summary>
    /// <param name="sessionId">连接会话</param>
    /// <param name="sql">待执行 SQL</param>
    /// <param name="maxRows">查询语句的最大返回行数</param>
    /// <param name="allowWrite">是否读写模式。由前端「读写模式」开关显式打开（带二次确认弹窗）。<c>"1"</c>/<c>"true"</c> 为开，其余为只读。即使开启，<c>DROP</c>/<c>TRUNCATE</c>/ <c>GRANT</c> 等毁灭级语句仍被服务层无条件拒绝。</param>
    /// <returns>查询结果（列名 + 行数据 + 耗时等）；会话失效回 <c>NoSession</c>，被只读闸门拦下或执行出错回 <c>QueryFailed</c>。</returns>
    public Task<string> DbBrowseQuery(string sessionId, string sql, string maxRows, string allowWrite)
    {
        return Task.Run(() =>
        {
            if (!TryGetDbSession(sessionId, out DatabaseConnectionConfig? cfg, out string? err))
            {
                return BridgeResult.FailJson("NoSession", err!, "pages.dbBrowse.errors.noSession", new { detail = err });
            }

            bool write = allowWrite is "1" || string.Equals(allowWrite, "true", StringComparison.OrdinalIgnoreCase);

            DatabaseBrowseService.SqlReject? reject = DatabaseBrowseService.CheckReadOnly(sql, write);
            if (reject is not null)
            {
                // 只读边界的拒绝理由也只回词条键与参数
                return BridgeResult.FailJson(
                    "QueryFailed",
                    reject.Detail ?? string.Empty,
                    reject.MessageKey,
                    reject.MessageParams);
            }

            try
            {
                using ISqlSugarClient db = DatabaseBrowseService.CreateClient(cfg!);
                var svc = new DatabaseBrowseService();
                int limit = int.TryParse(maxRows, out int v) && v > 0 ? v : 500;
                QueryResult result = svc.RunQuery(db, sql, limit, write);
                return BridgeResult.OkJson(result);
            }
            catch (Exception ex)
            {
                return BridgeResult.FailJsonFromException("QueryFailed", ex);
            }
        });
    }

    /// <summary>
    /// 浏览某表前 N 行（拼方言分页 SQL，避免 SELECT * 拖全表）。
    /// </summary>
    /// <param name="sessionId">连接会话标识。</param>
    /// <param name="table">表名或视图名。</param>
    /// <param name="skip">跳过的行数（非整数或负数按 0 处理）。</param>
    /// <param name="take">最多返回的行数（非整数按 200 处理）。</param>
    /// <returns>返回 <c>{ sql, result }</c>（附带实际执行的 SQL 便于排查）；会话失效回 <c>NoSession</c>，查询失败回 <c>QueryFailed</c>。</returns>
    public Task<string> DbBrowsePreview(string sessionId, string table, string skip, string take)
    {
        return Task.Run(() =>
        {
            if (!TryGetDbSession(sessionId, out DatabaseConnectionConfig? cfg, out string? err))
            {
                return BridgeResult.FailJson("NoSession", err!, "pages.dbBrowse.errors.noSession", new { detail = err });
            }

            try
            {
                int s = int.TryParse(skip, out int sv) ? sv : 0;
                int t = int.TryParse(take, out int tv) ? tv : 200;
                string sql = DatabaseBrowseService.BuildPreviewSql(cfg!.DatabaseType, table, s, t);
                using ISqlSugarClient db = DatabaseBrowseService.CreateClient(cfg);
                var svc = new DatabaseBrowseService();
                QueryResult result = svc.RunQuery(db, sql, t);
                return BridgeResult.OkJson(new { sql, result });
            }
            catch (Exception ex)
            {
                return BridgeResult.FailJsonFromException("QueryFailed", ex);
            }
        });
    }

    /// <summary>
    /// 取会话配置；不存在时给统一错误文案。
    /// </summary>
    /// <param name="sessionId">连接会话标识；<c>null</c> 视作空串。</param>
    /// <param name="cfg">命中时输出连接配置，未命中为 <c>null</c>。</param>
    /// <param name="error">未命中时的诊断信息（英文，供 <c>detail</c> 字段使用）；命中为 <c>null</c>。</param>
    /// <returns>会话存在返回 <c>true</c>。</returns>
    private static bool TryGetDbSession(string sessionId, out DatabaseConnectionConfig? cfg, out string? error)
    {
        lock (DbBrowseGate)
        {
            if (DbBrowseSessions.TryGetValue(sessionId ?? string.Empty, out cfg))
            {
                error = null;
                return true;
            }
        }

        error = "The connection has expired, please reconnect";
        return false;
    }

    /// <summary>
    /// 读取数据库服务端版本号（执行 <c>SELECT VERSION()</c>）。
    /// </summary>
    /// <param name="db">已创建的客户端连接。</param>
    /// <returns>版本字符串；非 MySQL 系方言或查询失败时为空串。</returns>
    private static string SafeVersion(ISqlSugarClient db)
    {
        try
        {
            return db.Ado.GetString("SELECT VERSION()");
        }
        catch
        {
            return string.Empty;
        }
    }

    /// <summary>
    /// 统计库中表数量。
    /// </summary>
    /// <param name="db">已创建的客户端连接。</param>
    /// <returns>表数量；读取失败时返回 <c>-1</c>。</returns>
    private static int SafeTableCount(ISqlSugarClient db)
    {
        try
        {
            return db.DbMaintenance.GetTableInfoList(false).Count;
        }
        catch
        {
            return -1;
        }
    }
}
