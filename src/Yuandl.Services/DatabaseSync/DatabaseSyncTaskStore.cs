// 【模块】src/Yuandl.Services/DatabaseSync/DatabaseSyncTaskStore.cs
// 【前端入口】经宿主桥接 NativeBridge.DatabaseSync 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
using System.IO;
using SqlSugar;
using Yuandl.Services.Data;
using Yuandl.Entity.Models;

namespace Yuandl.Services.DatabaseSync;

/// <summary>
/// 数据库同步任务的持久化。
/// </summary>
/// <remarks>
/// <para>
/// 任务清单是<b>要落盘的领域数据</b>，收拢到本类，
/// 由桥接层统一暴露增删改查。
/// </para>
/// <para>
/// <b>连接来源</b>：默认走 <see cref="AppDatabase"/>（远程 TiDB）。
/// 若设置了环境变量 <c>YUANDL_DBSYNC_DB</c>，则改用该路径的本地 SQLite
/// （<b>测试 / 离线覆盖模式</b>，e2e 借此隔离，绝不往用户生产库写数据）。
/// </para>
/// <para>
/// <b>建表策略</b>：只有本地覆盖模式才 <c>InitTables</c>；远程库的
/// <c>DatabaseSync_Info</c> 表本就存在且已有数据（只读探测：1 行），**不对生产库做 DDL**。
/// </para>
/// </remarks>
public sealed class DatabaseSyncTaskStore : IDisposable
{
    /// <summary>
    /// 覆盖库文件路径的环境变量名（测试 / 离线模式）。
    /// </summary>
    public const string DatabaseFileEnvVar = "YUANDL_DBSYNC_DB";

    /// <summary>
    /// 默认库文件名（本地覆盖模式的兜底）。
    /// </summary>
    public const string DefaultDatabaseFile = "mydatabase.db";

    /// <summary>
    /// 任务库客户端（远程共享或本地覆盖之一）。
    /// </summary>
    private readonly SqlSugarScope _db;

    /// <summary>
    /// 客户端是否由本实例创建（决定 <see cref="Dispose"/> 时是否释放）。
    /// </summary>
    private readonly bool _ownsClient;

    /// <summary>
    /// 串行化本实例全部数据库访问的锁对象。
    /// </summary>
    private readonly object _gate = new();

    /// <summary>
    /// 用已解析的客户端构造任务库。
    /// </summary>
    /// <param name="client">数据库客户端。</param>
    /// <param name="target">目标描述（脱敏，排障用）。</param>
    /// <param name="ownsClient">该客户端是否归本实例所有（自有才在释放时 Dispose）。</param>
    private DatabaseSyncTaskStore(SqlSugarScope client, string target, bool ownsClient)
    {
        _db = client;
        Target = target;
        _ownsClient = ownsClient;
    }

    /// <summary>
    /// 本地覆盖模式下的库文件绝对路径；远程模式下为 <see langword="null"/>。
    /// </summary>
    public string? DatabaseFile { get; private init; }

    /// <summary>
    /// 目标描述（脱敏，排障用）。
    /// </summary>
    public string Target { get; }

    /// <summary>
    /// 解析连接并创建任务库。
    /// </summary>
    /// <returns>成功时 <c>Store</c> 非空；失败（数据库未配置）时返回 <c>null</c> 与原因，由调用方回 <c>{ok:false, code:"DbNotConfigured"}</c>。</returns>
    public static (DatabaseSyncTaskStore? Store, string? Error) Create()
    {
        string? overrideFile = Environment.GetEnvironmentVariable(DatabaseFileEnvVar);
        if (!string.IsNullOrWhiteSpace(overrideFile))
        {
            string full = Path.GetFullPath(overrideFile);
            SqlSugarScope local = AppDatabase.OpenLocalSqlite(full, db => AopConfig.SetDbAop(db));
            var localStore = new DatabaseSyncTaskStore(local, $"Sqlite {full}", ownsClient: true)
            {
                DatabaseFile = full,
            };
            localStore.InitTable();
            return (localStore, null);
        }

        if (!AppDatabase.Shared.TryGetClient(out SqlSugarScope? client, out string? problem))
        {
            return (null, problem);
        }

        // 远程库：表已存在，**不建表**；本地 SQLite 覆盖模式下则建表（见 PortProxyStore 同类注释）
        AppDatabase.Shared.InitTablesIfLocal(client!, typeof(DatabaseSyncInfo));
        return (new DatabaseSyncTaskStore(client!, AppDatabase.Shared.Description, ownsClient: false), null);
    }

    /// <summary>
    /// 建表（仅本地覆盖模式调用；SqlSugar 的 <c>InitTables</c> 幂等：已存在则只做结构比对）。
    /// </summary>
    private void InitTable()
    {
        lock (_gate)
        {
            _db.CodeFirst.InitTables(typeof(DatabaseSyncInfo));
        }
    }

    /// <summary>
    /// 按创建时间升序取全部任务（与旧 VM <c>LoadSyncTasks</c> 同序）。
    /// </summary>
    /// <returns>按创建时间升序的任务列表；库中无任务时为空列表。</returns>
    public List<DatabaseSyncInfo> QueryAll()
    {
        lock (_gate)
        {
            return _db.Queryable<DatabaseSyncInfo>().OrderBy(a => a.CreateTime).ToList();
        }
    }

    /// <summary>
    /// 插入任务并回填自增主键（对应旧 VM 的 <c>ExecuteReturnIdentityAsync</c>）。
    /// </summary>
    /// <param name="info">任务实体。</param>
    /// <returns>新主键；失败返回 0。</returns>
    public int Insert(DatabaseSyncInfo info)
    {
        lock (_gate)
        {
            return _db.Insertable(info).ExecuteReturnIdentity();
        }
    }

    /// <summary>
    /// 按主键更新任务（对应旧 VM 的 <c>Updateable(info).Where(a =&gt; a.Id == …)</c>）。
    /// </summary>
    /// <param name="info">任务实体。</param>
    /// <returns>受影响行数。</returns>
    public int Update(DatabaseSyncInfo info)
    {
        lock (_gate)
        {
            return _db.Updateable(info).Where(a => a.Id == info.Id).ExecuteCommand();
        }
    }

    /// <summary>
    /// 按主键删除任务（对应旧 VM 的 <c>Deleteable&lt;DatabaseSyncInfo&gt;()</c>）。
    /// </summary>
    /// <param name="id">任务主键。</param>
    /// <returns>受影响行数。</returns>
    public int Delete(int id)
    {
        lock (_gate)
        {
            return _db.Deleteable<DatabaseSyncInfo>().Where(a => a.Id == id).ExecuteCommand();
        }
    }

    /// <summary>
    /// 释放客户端（共享客户端不在此处释放，它随应用存活）。
    /// </summary>
    public void Dispose()
    {
        if (_ownsClient)
        {
            _db.Dispose();
        }
    }
}
