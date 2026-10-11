using System.IO;
using System.Text.Json;
using SqlSugar;

namespace Yuandl.DevTools.Services.Data;

/// <summary>
/// 应用级数据库访问点 —— 全应用**唯一**的 <see cref="SqlSugarScope"/> 来源。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么要有这一层</b>：旧工程把连接串硬编码在 <c>SqlSugarSetup.cs</c> 里（含明文口令），
/// 且由 DI 单例供给所有页面的 <c>ISqlSugarClient</c>；新工程的
/// <see cref="Services.Network.PortProxyStore"/> 与
/// <see cref="Services.DatabaseSync.DatabaseSyncTaskStore"/> 则各自 <c>new SqlSugarScope(DbType.Sqlite)</c>，
/// 落到了本地 <c>mydatabase.db</c>。按 **D2 决策（回归远程 DB，与旧完全一致）**，
/// 这里把「连接从哪来」与「客户端怎么建」收拢到一处（DRY），各 Store 只依赖注入进来的客户端
/// （面向接口/依赖倒置，新增页面不必再复制连接逻辑）。
/// </para>
/// <para>
/// <b>真实落点</b>：远程 TiDB（MySQL 协议），已由 <c>tools/probe-remote-db.py</c> 只读探测证实 ——
/// 25 张表齐全，且用户历史数据（书签 597 行、剪贴板 140、CheckedItem 131…）仍在其中。
/// </para>
/// <para>
/// <b>配置解析顺序</b>（先命中者生效）：
/// <list type="number">
///   <item>环境变量 <c>YUANDL_DB_CONNECTION</c>（配套 <c>YUANDL_DB_TYPE</c> 指定 provider）—— 便于 CI / 排障 /
///         临时指向测试库，**不改盘上文件**；</item>
///   <item>与 exe 同目录（或当前工作目录）的 <c>appsettings.json</c> 的
///         <c>Database:ConnectionString</c>（可选 <c>Database:Provider</c>）。</item>
/// </list>
/// 两者都没有时**不抛异常**，而是把原因记在 <see cref="Problem"/>，由调用方回
/// <c>{ok:false, code:"DbNotConfigured"}</c> —— 应用要能照常启动，
/// 只有真正用到数据的页面才报错（与"启动不得白屏"这条硬约束同源）。
/// </para>
/// <para>
/// 🔴 <b>不对远程生产库执行 DDL</b>：<see cref="AllowsSchemaInit"/> 只有在 provider 是
/// <c>Sqlite</c>（即测试/离线覆盖模式）时才为 <see langword="true"/>。
/// 表在远程本就存在，客户端不该对用户数据做结构变更。
/// </para>
/// </remarks>
internal sealed class AppDatabase : IDisposable
{
    /// <summary>覆盖连接串的环境变量名。</summary>
    public const string ConnectionEnvVar = "YUANDL_DB_CONNECTION";

    /// <summary>覆盖 provider 的环境变量名（<c>MySql</c> / <c>Sqlite</c> / <c>SqlServer</c> / <c>Oracle</c> / <c>PostgreSQL</c>）。</summary>
    public const string ProviderEnvVar = "YUANDL_DB_TYPE";

    /// <summary>
    /// 配置文件名（与 exe 同目录，或当前工作目录）。
    /// </summary>
    /// <remarks>
    /// 定位与读取逻辑已抽到 <see cref="Services.Config.AppSettingsFile"/> —— AI 平台密钥要读同一个
    /// 文件、同一批目录，两处各写一份迟早分叉。
    /// </remarks>
    public const string ConfigFileName = Services.Config.AppSettingsFile.FileName;

    /// <summary>缺少配置时的错误码（桥接层直接透传给前端）。</summary>
    public const string NotConfiguredCode = "DbNotConfigured";

    /// <summary>连接标识（与旧 <c>SqlSugarSetup</c> 的 DI 单例一致，便于多库场景扩展）。</summary>
    public const string DefaultConfigId = "MainDb";

    private static readonly Lazy<AppDatabase> LazyShared = new(() => new AppDatabase());

    private readonly object _gate = new();
    private SqlSugarScope? _client;
    private bool _disposed;

    private AppDatabase()
    {
        (string? connection, string? providerName, string? problem) = ResolveConfiguration();

        ConnectionString = connection;
        Problem = problem;
        Provider = ParseProvider(providerName, connection);
        Description = BuildDescription(Provider, connection);
        Source = problem is null ? DescribeSource() : "未配置";
    }

    /// <summary>进程内共享实例（<see cref="SqlSugarScope"/> 本身即设计为单例使用）。</summary>
    public static AppDatabase Shared => LazyShared.Value;

    /// <summary>
    /// 可选的 AOP 配置器，**必须在首次取客户端之前设置**（宿主启动时挂
    /// <c>Services.DatabaseSync.AopConfig.SetDbAop</c>）。
    /// </summary>
    /// <remarks>
    /// 用静态注入而不是让本类直接引用 <c>AopConfig</c>，是为了保持「数据访问」不反向依赖
    /// 「数据库同步」特性；AOP 挂不挂对当前实体**没有功能影响**（详见
    /// <c>AopConfig</c> 注释：它只改写跨库函数、按<b>下划线字段名</b>填充行级字段、
    /// 给 <c>long</c> 主键补雪花 ID，而本应用的实体是 PascalCase + <c>int</c> 主键），
    /// 保留只为与旧版 DI 单例一致并便于排障看 SQL。
    /// </remarks>
    public static Action<SqlSugarClient>? AopConfigurator { get; set; }

    /// <summary>解析出的连接串；未配置时为 <see langword="null"/>。</summary>
    public string? ConnectionString { get; }

    /// <summary>数据库类型。</summary>
    public DbType Provider { get; }

    /// <summary>未配置/解析失败时的原因；配置正常时为 <see langword="null"/>。</summary>
    public string? Problem { get; }

    /// <summary>配置来源（排障用，不含口令）。</summary>
    public string Source { get; }

    /// <summary>是否已完成配置（<see cref="Problem"/> 为 null）。</summary>
    public bool IsConfigured => Problem is null && !string.IsNullOrWhiteSpace(ConnectionString);

    /// <summary>
    /// 是否允许客户端建表。**只有本地文件库（Sqlite）为真**，远程库一律不执行 DDL。
    /// </summary>
    public bool AllowsSchemaInit => Provider == DbType.Sqlite;

    /// <summary>脱敏后的目标描述（去掉口令段），用于日志与界面提示。</summary>
    public string Description { get; }

    /// <summary>
    /// 取共享客户端；未配置时返回 <see langword="false"/> 并给出 <paramref name="problem"/>。
    /// </summary>
    public bool TryGetClient(out SqlSugarScope? client, out string? problem)
    {
        if (!IsConfigured)
        {
            client = null;
            problem = Problem ?? "数据库连接未配置";
            return false;
        }

        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _client ??= new SqlSugarScope(new ConnectionConfig
            {
                ConfigId = DefaultConfigId,
                DbType = Provider,
                ConnectionString = ConnectionString!,
                IsAutoCloseConnection = true,
                InitKeyType = InitKeyType.Attribute,
                MoreSettings = new ConnMoreSettings
                {
                    IsAutoRemoveDataCache = true,
                    // 与旧 SqlSugarSetup 的 DI 单例一致（该处理把参数全转 varchar 模式）。
                    DisableNvarchar = true,
                },
            }, AopConfigurator);
        }

        client = _client;
        problem = null;
        return true;
    }

    /// <summary>
    /// 打开一个**本地 SQLite** 客户端（测试/离线覆盖模式）。
    /// </summary>
    /// <remarks>
    /// e2e 用环境变量把库落到临时目录，避免往用户的远程生产库写数据；
    /// 本地文件库允许建表（<see cref="AllowsSchemaInit"/> 为真）。
    /// </remarks>
    /// <param name="file">库文件路径（相对路径按当前工作目录解析）。</param>
    /// <param name="aop">可选的 AOP 配置回调。</param>
    public static SqlSugarScope OpenLocalSqlite(string file, Action<SqlSugarClient>? aop = null)
    {
        string fullPath = Path.GetFullPath(file);
        var scope = new SqlSugarScope(new ConnectionConfig
        {
            DbType = DbType.Sqlite,
            ConnectionString = $"Data Source={fullPath};",
            IsAutoCloseConnection = true,
            InitKeyType = InitKeyType.Attribute,
            MoreSettings = new ConnMoreSettings
            {
                IsAutoRemoveDataCache = true,
                DisableNvarchar = true,
            },
        }, aop);

        return scope;
    }

    /// <summary>
    /// 按需建表 —— <b>只在本地 SQLite 覆盖模式（<see cref="AllowsSchemaInit"/>）下执行</b>。
    /// </summary>
    /// <remarks>
    /// 远程库的表本就存在且带着用户数据，客户端**不得**对它做结构变更；
    /// 本地覆盖模式的建表语义与旧版一致（<c>SetStringDefaultLength(200)</c> + <c>InitTables</c>）。
    /// </remarks>
    /// <param name="client">目标客户端。</param>
    /// <param name="entityTypes">要确保存在的实体类型。</param>
    public void InitTablesIfLocal(SqlSugarScope client, params Type[] entityTypes)
    {
        if (!AllowsSchemaInit || entityTypes.Length == 0)
        {
            return;
        }

        client.CodeFirst.SetStringDefaultLength(200).InitTables(entityTypes);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _client?.Dispose();
            _client = null;
        }
    }

    // ---------------------------------------------------------------------
    // 配置解析
    // ---------------------------------------------------------------------

    private static (string? Connection, string? Provider, string? Problem) ResolveConfiguration()
    {
        string? envConnection = TrimToNull(Environment.GetEnvironmentVariable(ConnectionEnvVar));
        string? envProvider = TrimToNull(Environment.GetEnvironmentVariable(ProviderEnvVar));
        if (envConnection is not null)
        {
            return (envConnection, envProvider, null);
        }

        foreach (string dir in Services.Config.AppSettingsFile.CandidateDirectories())
        {
            string path = Path.Combine(dir, ConfigFileName);
            if (!File.Exists(path))
            {
                continue;
            }

            try
            {
                using FileStream stream = File.OpenRead(path);
                using JsonDocument doc = JsonDocument.Parse(stream);
                if (!doc.RootElement.TryGetProperty("Database", out JsonElement db) ||
                    db.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                string? connection = db.TryGetProperty("ConnectionString", out JsonElement cs)
                    ? TrimToNull(cs.GetString())
                    : null;
                if (connection is null)
                {
                    continue;
                }

                string? provider = db.TryGetProperty("Provider", out JsonElement p)
                    ? TrimToNull(p.GetString())
                    : null;

                return (connection, envProvider ?? provider, null);
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
            {
                return (null, envProvider, $"读取 {path} 失败：{ex.Message}");
            }
        }

        return (null, envProvider,
            $"未找到数据库配置。请在 exe 同目录的 {ConfigFileName} 里填写 Database:ConnectionString，" +
            $"或设置环境变量 {ConnectionEnvVar}。");
    }

    private static DbType ParseProvider(string? name, string? connection)
    {
        if (!string.IsNullOrWhiteSpace(name) && Enum.TryParse(name, ignoreCase: true, out DbType parsed))
        {
            return parsed;
        }

        // 未显式指定时按连接串形状推断：SQLite 只有 Data Source，其它库必有 server/host。
        if (connection is not null &&
            connection.Contains("Data Source=", StringComparison.OrdinalIgnoreCase) &&
            !connection.Contains("server=", StringComparison.OrdinalIgnoreCase) &&
            !connection.Contains("host=", StringComparison.OrdinalIgnoreCase))
        {
            return DbType.Sqlite;
        }

        return DbType.MySql;
    }

    private static string DescribeSource()
    {
        if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(ConnectionEnvVar)))
        {
            return $"环境变量 {ConnectionEnvVar}";
        }

        return ConfigFileName;
    }

    /// <summary>构造脱敏描述：只保留 provider 与 host/database，**丢弃一切口令字段**。</summary>
    private static string BuildDescription(DbType provider, string? connection)
    {
        if (string.IsNullOrWhiteSpace(connection))
        {
            return $"{provider}（未配置）";
        }

        var parts = new List<string>();
        foreach (string segment in connection.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            int eq = segment.IndexOf('=');
            if (eq <= 0)
            {
                continue;
            }

            string key = segment[..eq].Trim();
            string value = segment[(eq + 1)..].Trim();
            if (key.Equals("pwd", StringComparison.OrdinalIgnoreCase) ||
                key.Equals("password", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (key.Equals("server", StringComparison.OrdinalIgnoreCase) ||
                key.Equals("host", StringComparison.OrdinalIgnoreCase) ||
                key.Equals("port", StringComparison.OrdinalIgnoreCase) ||
                key.Equals("database", StringComparison.OrdinalIgnoreCase) ||
                key.Equals("data source", StringComparison.OrdinalIgnoreCase))
            {
                parts.Add($"{key}={value}");
            }
        }

        return parts.Count == 0 ? provider.ToString() : $"{provider} {string.Join(";", parts)}";
    }

    private static string? TrimToNull(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
