// 【模块】Yuandl.Services/Data/AppDatabase.cs
// 【前端入口】经宿主桥接 NativeBridge、NativeBridge.Settings 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
using System.IO;
using System.Text.Json;
using SqlSugar;
using Yuandl.Services.Config;

namespace Yuandl.Services.Data;

/// <summary>
/// 应用级数据库访问点 —— 全应用**唯一**的 <see cref="SqlSugarScope"/> 来源。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么要有这一层</b>：把「连接从哪来」与「客户端怎么建」收拢到一处（DRY），
/// 各 Store 只依赖注入进来的客户端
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
    /// <summary>
    /// 覆盖连接串的环境变量名。
    /// </summary>
    public const string ConnectionEnvVar = "YUANDL_DB_CONNECTION";

    /// <summary>
    /// 覆盖 provider 的环境变量名（<c>MySql</c> / <c>Sqlite</c> / <c>SqlServer</c> / <c>Oracle</c> / <c>PostgreSQL</c>）。
    /// </summary>
    public const string ProviderEnvVar = "YUANDL_DB_TYPE";

    /// <summary>
    /// 配置文件名（与 exe 同目录，或当前工作目录）。
    /// </summary>
    /// <remarks>
    /// 定位与读取逻辑已抽到 <see cref="AppSettingsFile"/> —— AI 平台密钥要读同一个
    /// 文件、同一批目录，两处各写一份迟早分叉。
    /// </remarks>
    public const string ConfigFileName = AppSettingsFile.FileName;

    /// <summary>
    /// 缺少配置时的错误码（桥接层直接透传给前端）。
    /// </summary>
    public const string NotConfiguredCode = "DbNotConfigured";

    /// <summary>
    /// 连接标识（便于多库场景扩展）。
    /// </summary>
    public const string DefaultConfigId = "MainDb";

    /// <summary>
    /// 延迟创建的单例持有者，保证进程内只有一个实例。
    /// </summary>
    private static readonly Lazy<AppDatabase> LazyShared = new(() => new AppDatabase());

    /// <summary>
    /// 保护客户端创建与释放的互斥锁。
    /// </summary>
    private readonly object _gate = new();

    /// <summary>
    /// 延迟创建的 SqlSugar 作用域；未取用前为 <c>null</c>。
    /// </summary>
    private SqlSugarScope? _client;

    /// <summary>
    /// 是否已释放。
    /// </summary>
    private bool _disposed;

    /// <summary>
    /// 解析配置并初始化实例（仅供 <see cref="LazyShared"/> 调用）。
    /// </summary>
    private AppDatabase()
    {
        (string? connection, string? providerName, string? problem, string? problemKey, Dictionary<string, string>? problemParams) = ResolveConfiguration();

        (DbType provider, string? warning) = ParseProvider(providerName, connection);

        ConnectionString = connection;
        Problem = problem;
        ProblemKey = problemKey;
        ProblemParams = problemParams;
        Provider = provider;
        Warning = warning;
        Description = BuildDescription(provider, connection);
        Source = problem is null ? DescribeSource() : "";
    }

    /// <summary>
    /// 进程内共享实例（<see cref="SqlSugarScope"/> 本身即设计为单例使用）。
    /// </summary>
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
    /// 保留只为便于排障看 SQL。
    /// </remarks>
    public static Action<SqlSugarClient>? AopConfigurator { get; set; }

    /// <summary>
    /// 解析出的连接串；未配置时为 <see langword="null"/>。
    /// </summary>
    public string? ConnectionString { get; }

    /// <summary>
    /// 数据库类型。
    /// </summary>
    public DbType Provider { get; }

    /// <summary>
    /// 未配置/解析失败时的原因原文（仅写启动诊断日志，不上屏）。
    /// </summary>
    public string? Problem { get; }

    /// <summary>
    /// 未配置/解析失败时给用户看的词条键（界面文案由前端渲染）。
    /// </summary>
    public string? ProblemKey { get; }

    /// <summary>
    /// 未配置词条的占位符参数。
    /// </summary>
    public Dictionary<string, string>? ProblemParams { get; }

    /// <summary>
    /// 配置**能用但可疑**时的说明（当前只有一种：声明值与连接串形状矛盾，已被纠正）。
    /// </summary>
    /// <remarks>
    /// 与 <see cref="Problem"/> 的区别：<see cref="Problem"/> 非空代表"用不了"，
    /// 本属性非空代表"能用，但盘上的配置是错的，建议改"。启动诊断会把它写进
    /// <c>startup-status.txt</c>。
    /// </remarks>
    public string? Warning { get; }

    /// <summary>
    /// 配置来源（排障用，不含口令）。
    /// </summary>
    public string Source { get; }

    /// <summary>
    /// 是否已完成配置（<see cref="Problem"/> 为 null）。
    /// </summary>
    public bool IsConfigured => Problem is null && !string.IsNullOrWhiteSpace(ConnectionString);

    /// <summary>
    /// 是否允许客户端建表。**只有本地文件库（Sqlite）为真**，远程库一律不执行 DDL。
    /// </summary>
    public bool AllowsSchemaInit => Provider == DbType.Sqlite;

    /// <summary>
    /// 脱敏后的目标描述（去掉口令段），用于日志与界面提示。
    /// </summary>
    public string Description { get; }

    /// <summary>
    /// 取共享客户端；未配置时返回 <see langword="false"/> 并给出 <paramref name="problem"/>。
    /// </summary>
    /// <param name="client">成功时输出共享客户端；失败时为 <c>null</c>。</param>
    /// <param name="problem">失败时的原因原文；成功时为 <c>null</c>。</param>
    /// <returns>配置可用且客户端就绪返回 true。</returns>
    public bool TryGetClient(out SqlSugarScope? client, out string? problem)
    {
        if (!IsConfigured)
        {
            client = null;
            problem = Problem ?? string.Empty;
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
                    // 参数全转 varchar 模式。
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
    /// <returns>指向该本地库文件的 SqlSugar 作用域，由调用方负责释放。</returns>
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
    /// <para>
    /// 远程库的表本就存在且带着用户数据，客户端**不得**对它做结构变更；
    /// 本地覆盖模式的建表语义为 <c>SetStringDefaultLength(200)</c> + <c>InitTables</c>。
    /// </para>
    /// <para>
    /// 🔴 <b>失败时补上真正的原因</b>：SqlSugar 的 <c>CodeFirst</c> 报错固定是
    /// "创建表 X 失败,请认真检查 1、属性需要get set 2、特殊类型需要加Ignore 具体错误内容：…"，
    /// 前半句与病因**毫无关系** —— 连不上库、provider 与连接串不匹配都套这一句。
    /// 2026-10-12 就因此把一个 provider 配置错误排成了"实体属性有问题"。这里把
    /// provider / 脱敏目标 / 常见病因补在前面，原始异常照旧挂在 <c>InnerException</c> 上。
    /// </para>
    /// </remarks>
    /// <param name="client">目标客户端。</param>
    /// <param name="entityTypes">要确保存在的实体类型。</param>
    /// <exception cref="InvalidOperationException">建表失败（附 provider、脱敏目标与常见病因）。</exception>
    public void InitTablesIfLocal(SqlSugarScope client, params Type[] entityTypes)
    {
        if (!AllowsSchemaInit || entityTypes.Length == 0)
        {
            return;
        }

        try
        {
            client.CodeFirst.SetStringDefaultLength(200).InitTables(entityTypes);
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException(
                $"建表失败（provider={Provider}，目标={Description}，来自 {Source}）。" +
                "常见病因：① Database:Provider 与 ConnectionString 不匹配（如 Sqlite 配了 server=…）；" +
                "② 库不可达 / 口令错；③ 实体确有特殊类型需要 Ignore。" +
                $"原始错误：{ex.Message}",
                ex);
        }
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

    // 配置解析

    /// <summary>
    /// 按「环境变量 → appsettings.json」顺序解析配置。
    /// </summary>
    /// <returns>连接串、provider 名、失败原因原文、失败词条键与占位参数。</returns>
    private static (string? Connection, string? Provider, string? Problem, string? ProblemKey, Dictionary<string, string>? ProblemParams) ResolveConfiguration()
    {
        string? envConnection = TrimToNull(Environment.GetEnvironmentVariable(ConnectionEnvVar));
        string? envProvider = TrimToNull(Environment.GetEnvironmentVariable(ProviderEnvVar));
        if (envConnection is not null)
        {
            return (envConnection, envProvider, null, null, null);
        }

        foreach (string dir in AppSettingsFile.CandidateDirectories())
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

                return (connection, envProvider ?? provider, null, null, null);
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
            {
                return (null, envProvider,
                    $"读取 {path} 失败：{ex.Message}",
                    "pages.settings.db.problem.readConfigFailed",
                    new Dictionary<string, string> { ["file"] = path, ["reason"] = ex.Message });
            }
        }

        return (null, envProvider,
            $"未找到数据库配置。请在 exe 同目录的 {ConfigFileName} 里填写 Database:ConnectionString，" +
            $"或设置环境变量 {ConnectionEnvVar}。",
            "pages.settings.db.problem.notFound",
            new Dictionary<string, string> { ["file"] = ConfigFileName, ["env"] = ConnectionEnvVar });
    }

    /// <summary>
    /// 定 provider：显式声明优先，缺省按连接串形状推断。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 🔴 <b>唯一会推翻声明的例外：<c>Sqlite</c> 配了带 <c>server=</c>/<c>host=</c> 的连接串。</b>
    /// 本地 SQLite 的库是一个**文件**，既没有服务器也没有主机；<c>Microsoft.Data.Sqlite</c> 遇到
    /// 这两个关键字会直接抛 <c>Connection string keyword 'server' is not supported</c>。
    /// 这个组合**没有任何配置方式能跑通**，所以按连接串纠正成 MySql 不会把"本来能用"的配置改坏，
    /// 而放着不管只会换来一个看不出原因的启动失败 —— 2026-10-12 用户就是这样撞上的：
    /// <c>appsettings.json</c> 里 <c>Provider: "Sqlite"</c>（从 example 模板带过来的默认值）
    /// 配着一条 TiDB 连接串，报出来却是"创建表 NavigationCard 失败，请检查属性 get set"。
    /// </para>
    /// <para>
    /// 🔴 <b>反方向故意不纠正</b>：<c>MySql</c> 配 <c>Data Source=…</c> 是**合法**的
    /// （MySQL 连接串允许用 <c>Data Source</c> 当 <c>Server</c> 的别名），判不出对错，乱改才危险。
    /// </para>
    /// </remarks>
    /// <param name="name">声明的 provider 名（可为空）。</param>
    /// <param name="connection">连接串（可为空）。</param>
    /// <returns>最终采用的 <see cref="DbType"/> 与可选的纠正提示。</returns>
    private static (DbType Provider, string? Warning) ParseProvider(string? name, string? connection)
    {
        DbType declared = DbType.MySql;
        bool hasDeclared = false;
        if (!string.IsNullOrWhiteSpace(name) && Enum.TryParse(name, ignoreCase: true, out DbType parsed))
        {
            declared = parsed;
            hasDeclared = true;
        }

        bool looksRemote =
            connection is not null &&
            (connection.Contains("server=", StringComparison.OrdinalIgnoreCase) ||
             connection.Contains("host=", StringComparison.OrdinalIgnoreCase));

        if (hasDeclared && declared == DbType.Sqlite && looksRemote)
        {
            return (DbType.MySql,
                "Database:Provider 写的是 Sqlite，但 ConnectionString 里有 server=/host= —— " +
                "本地库文件不可能有这两项。已按连接串改用 MySql；请把 appsettings.json 里的 " +
                "Provider 改成 MySql，否则配置看起来仍然是坏的。");
        }

        if (hasDeclared)
        {
            return (declared, null);
        }

        // 未显式指定时按连接串形状推断：SQLite 只有 Data Source，其它库必有 server/host。
        if (connection is not null &&
            connection.Contains("Data Source=", StringComparison.OrdinalIgnoreCase) &&
            !connection.Contains("server=", StringComparison.OrdinalIgnoreCase) &&
            !connection.Contains("host=", StringComparison.OrdinalIgnoreCase))
        {
            return (DbType.Sqlite, null);
        }

        return (DbType.MySql, null);
    }

    /// <summary>
    /// 给出配置来源标识（环境变量名或配置文件名）。
    /// </summary>
    /// <returns>环境变量名 <c>YUANDL_DB_CONNECTION</c> 或配置文件名。</returns>
    private static string DescribeSource()
    {
        if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(ConnectionEnvVar)))
        {
            // 只回标识符（环境变量名），"环境变量"这类说明由前端词条渲染
            return ConnectionEnvVar;
        }

        return ConfigFileName;
    }

    /// <summary>
    /// 构造脱敏描述：只保留 provider 与 host/database，**丢弃一切口令字段**。
    /// </summary>
    /// <param name="provider">数据库类型。</param>
    /// <param name="connection">原始连接串，可为 <c>null</c>。</param>
    /// <returns>形如 <c>MySql server=…;database=…</c> 的脱敏描述。</returns>
    private static string BuildDescription(DbType provider, string? connection)
    {
        if (string.IsNullOrWhiteSpace(connection))
        {
            // 未配置时只回 provider 标识，"未配置"由前端词条补充
            return provider.ToString();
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

    /// <summary>
    /// 去掉首尾空白；结果为空时返回 <c>null</c>。
    /// </summary>
    /// <param name="value">原始字符串，可为 <c>null</c>。</param>
    /// <returns>修剪后的非空字符串，或 <c>null</c>。</returns>
    private static string? TrimToNull(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
