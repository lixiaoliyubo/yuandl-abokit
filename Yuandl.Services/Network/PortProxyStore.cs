// 【模块】Yuandl.Services/Network/PortProxyStore.cs
// 【前端入口】经宿主桥接 NativeBridge.PortProxy 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
using System.IO;
using SqlSugar;
using Yuandl.Services.Data;
using Yuandl.Entity.Models;

namespace Yuandl.Services.Network;

/// <summary>
/// 端口转发规则的持久化。
/// </summary>
/// <remarks>
/// <para>
/// 规则是<b>要落盘的领域数据</b>，收拢到本类，由桥接层统一暴露增删改查。
/// </para>
/// <para>
/// <b>连接来源</b>：默认走 <see cref="AppDatabase"/>（远程 TiDB）。
/// 若设置了环境变量 <c>YUANDL_PORTPROXY_DB</c>，则改用该路径的本地 SQLite
/// （<b>测试 / 离线覆盖模式</b>，e2e 借此隔离，绝不往用户生产库写数据）。
/// </para>
/// <para>
/// <b>建表策略</b>：只有本地覆盖模式才 <c>InitTables</c>；远程库的
/// <c>PortProxy</c> 表本就存在（已只读探测证实），**不对生产库做 DDL**。
/// </para>
/// <para>
/// <b>列口径以远程库为准</b>（本机遗留库与远程库不一致，见 README §6.47）：
/// 远程 <c>Remark</c> 是 <c>varchar(255) NOT NULL</c>，因此调用方写入前必须把
/// <see cref="PortProxyEntity.Remark"/> 归一为非 null（本地遗留库反而是可空的）。
/// </para>
/// </remarks>
internal sealed class PortProxyStore : IDisposable
{
    /// <summary>
    /// 覆盖库文件路径的环境变量名（测试 / 离线模式）。
    /// </summary>
    public const string DatabaseFileEnvVar = "YUANDL_PORTPROXY_DB";

    /// <summary>
    /// 默认库文件名（与旧 <c>DbContext</c> 的连接串一致，仅本地覆盖模式兜底用）。
    /// </summary>
    public const string DefaultDatabaseFile = "mydatabase.db";

    private readonly SqlSugarScope _db;
    private readonly bool _ownsClient;
    private readonly object _gate = new();

    /// <summary>
    /// 创建规则库访问对象（请经 <see cref="Create"/> 获取实例）。
    /// </summary>
    /// <param name="client">SqlSugar 客户端。</param>
    /// <param name="target">目标描述（脱敏后的连接标识）。</param>
    /// <param name="ownsClient">是否由本实例负责释放客户端。</param>
    private PortProxyStore(SqlSugarScope client, string target, bool ownsClient)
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
    /// 目标描述（脱敏，排障与 e2e 断言用）。
    /// </summary>
    public string Target { get; }

    /// <summary>
    /// 解析连接并创建规则库。
    /// </summary>
    /// <returns>成功时 <c>Store</c> 非空；失败（数据库未配置）时返回 <c>null</c> 与原因，由调用方回 <c>{ok:false, code:"DbNotConfigured"}</c>。</returns>
    public static (PortProxyStore? Store, string? Error) Create()
    {
        string? overrideFile = Environment.GetEnvironmentVariable(DatabaseFileEnvVar);
        if (!string.IsNullOrWhiteSpace(overrideFile))
        {
            string full = Path.GetFullPath(overrideFile);
            SqlSugarScope local = AppDatabase.OpenLocalSqlite(full);
            var localStore = new PortProxyStore(local, $"Sqlite {full}", ownsClient: true)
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

        // 远程库：表已存在，**不建表**；但若整个应用被重定向到本地 SQLite（YUANDL_DB_CONNECTION +
        // YUANDL_DB_TYPE=Sqlite 的 e2e 隔离模式），则允许建表。
        AppDatabase.Shared.InitTablesIfLocal(client!, typeof(PortProxyEntity));
        return (new PortProxyStore(client!, AppDatabase.Shared.Description, ownsClient: false), null);
    }

    /// <summary>
    /// 建表（仅本地覆盖模式调用；SqlSugar 的 <c>InitTables</c> 幂等）。
    /// </summary>
    private void InitTable()
    {
        lock (_gate)
        {
            _db.CodeFirst.InitTables(typeof(PortProxyEntity));
        }
    }

    /// <summary>
    /// 取全部规则（与旧 VM <c>OnReload</c> 一致：默认按主键序）。
    /// </summary>
    /// <returns>规则列表；表为空时返回空列表。</returns>
    public List<PortProxyEntity> QueryAll()
    {
        lock (_gate)
        {
            return _db.Queryable<PortProxyEntity>().ToList();
        }
    }

    /// <summary>
    /// 插入规则并回填自增主键（对应旧 VM 的 <c>ExecuteReturnIdentityAsync</c>）。
    /// </summary>
    /// <param name="entity">规则实体。</param>
    /// <returns>新主键；失败返回 0。</returns>
    public int Insert(PortProxyEntity entity)
    {
        lock (_gate)
        {
            return _db.Insertable(entity).ExecuteReturnIdentity();
        }
    }

    /// <summary>
    /// 按主键更新规则（对应旧 VM 的 <c>Updateable(entity).ExecuteCommandAsync</c>）。
    /// </summary>
    /// <param name="entity">规则实体。</param>
    /// <returns>受影响行数。</returns>
    public int Update(PortProxyEntity entity)
    {
        lock (_gate)
        {
            return _db.Updateable(entity).ExecuteCommand();
        }
    }

    /// <summary>
    /// 按主键删除规则（对应旧 VM 的 <c>Deleteable&lt;PortProxyEntity&gt;()</c>）。
    /// </summary>
    /// <param name="id">规则主键。</param>
    /// <returns>受影响行数。</returns>
    public int Delete(int id)
    {
        lock (_gate)
        {
            return _db.Deleteable<PortProxyEntity>().Where(a => a.Id == id).ExecuteCommand();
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

