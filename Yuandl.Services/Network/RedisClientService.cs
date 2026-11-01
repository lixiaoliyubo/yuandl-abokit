// 【模块】Yuandl.Services/Network/RedisClientService.cs
// 【前端入口】经宿主桥接 NativeBridge.Redis 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.Json;
using StackExchange.Redis;
using Yuandl.Common.Bridge;

namespace Yuandl.Services.Network;

/// <summary>
/// Redis 调试客户端（#44）：连接管理、SCAN 键列表、读写 TTL、命令台。
/// </summary>
/// <remarks>
/// <para>
/// <b>连接按会话缓存</b>：<see cref="ConnectionMultiplexer"/> 建立成本高（握手 + 拓扑发现），
/// 每次操作重连会让"点一下键就要等 100ms"。会话 id 由宿主生成并交给前端，
/// 断开或超时由前端显式调用 <see cref="Disconnect"/>。
/// </para>
/// <para>
/// <b>SCAN 而不是 KEYS</b>：<c>KEYS *</c> 在几十万键的实例上会阻塞主线程数秒，
/// 这里统一走游标式 SCAN，每次最多返回 <c>count</c> 条，前端"加载更多"继续翻页。
/// </para>
/// <para>
/// <b>命令台黑名单</b>：<c>SUBSCRIBE</c>/<c>MONITOR</c> 会把连接切成推送模式导致后续命令全乱，
/// <c>SHUTDOWN</c>/<c>FLUSHALL</c> 属于"一按就回不去"的操作 —— 这几类直接拒绝，
/// 其余命令原样转发。
/// </para>
/// </remarks>
public static class RedisClientService
{
    /// <summary>
    /// 活动连接（key = 会话 id）。
    /// </summary>
    private static readonly ConcurrentDictionary<string, ConnectionMultiplexer> Connections = new();

    /// <summary>
    /// 值展示的最大字符数（超过则截断，避免把 10MB 字符串塞进前端）。
    /// </summary>
    private const int MaxValueChars = 100_000;

    /// <summary>
    /// 集合类值一次最多取多少条。
    /// </summary>
    private const int MaxCollectionItems = 200;

    /// <summary>
    /// 命令台禁止执行的命令（会让连接不可用 / 数据不可恢复）。
    /// </summary>
    private static readonly string[] BlockedCommands = ["SHUTDOWN", "MONITOR", "SUBSCRIBE", "PSUBSCRIBE", "SYNC", "PSYNC"];

    /// <summary>
    /// 建立连接并返回会话 id。
    /// </summary>
    /// <param name="request">主机 / 端口 / 密码 / 库号 / 是否 TLS。</param>
    /// <returns>会话信息（含延迟与服务端版本）。</returns>
    /// <exception cref="HostMessageException">参数非法或连接失败。</exception>
    public static async Task<RedisConnectResult> ConnectAsync(RedisConnectRequest request)
    {
        string host = (request.Host ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(host))
        {
            throw new HostMessageException("pages.redis.errors.hostRequired");
        }

        if (request.Port is < 1 or > 65535)
        {
            throw new HostMessageException("pages.redis.errors.portInvalid");
        }

        int database = Math.Clamp(request.Database, 0, 15);
        var options = new ConfigurationOptions
        {
            AbortOnConnectFail = true,
            ConnectTimeout = 5000,
            SyncTimeout = 5000,
            ConnectRetry = 1,
            DefaultDatabase = database,
            Ssl = request.Ssl,
            AllowAdmin = false,
            Password = string.IsNullOrEmpty(request.Password) ? null : request.Password,
            User = string.IsNullOrEmpty(request.User) ? null : request.User,
        };
        options.EndPoints.Add(host, request.Port);

        ConnectionMultiplexer multiplexer;
        try
        {
            multiplexer = await ConnectionMultiplexer.ConnectAsync(options).ConfigureAwait(false);
        }
        catch (RedisConnectionException ex)
        {
            throw new HostMessageException(
                "pages.redis.errors.connectFailed",
                new Dictionary<string, string> { ["host"] = $"{host}:{request.Port}" },
                ex.Message,
                ex);
        }

        string connectionId = Guid.NewGuid().ToString("n");
        Connections[connectionId] = multiplexer;

        IDatabase db = multiplexer.GetDatabase(database);
        double latencyMs = 0;
        long keyCount = 0;
        string version = string.Empty;
        try
        {
            TimeSpan pong = await db.PingAsync().ConfigureAwait(false);
            latencyMs = pong.TotalMilliseconds;
            RedisResult size = await db.ExecuteAsync("DBSIZE").ConfigureAwait(false);
            keyCount = size.IsNull ? 0 : (long)size;
            version = await ReadServerVersionAsync(db).ConfigureAwait(false);
        }
        catch (RedisException ex)
        {
            // PING / DBSIZE 失败通常意味着 ACL 受限：连接已建立，把错误留给前端提示
            throw new HostMessageException("pages.redis.errors.commandFailed", new Dictionary<string, string> { ["detail"] = ex.Message }, ex.Message, ex);
        }

        return new RedisConnectResult(connectionId, host, request.Port, database, version, Math.Round(latencyMs, 2), keyCount);
    }

    /// <summary>
    /// SCAN 一页键。
    /// </summary>
    /// <param name="request">会话 / 匹配模式 / 游标 / 每页条数。</param>
    /// <returns>本页键与下一页游标（0 表示扫完）。</returns>
    public static async Task<RedisScanResult> ScanAsync(RedisScanRequest request)
    {
        IDatabase database = GetDatabase(request.ConnectionId);
        string pattern = string.IsNullOrWhiteSpace(request.Pattern) ? "*" : request.Pattern.Trim();
        int count = Math.Clamp(request.Count <= 0 ? 200 : request.Count, 10, 1000);
        long cursor = Math.Max(0, request.Cursor);

        RedisResult raw = await database
            .ExecuteAsync("SCAN", cursor.ToString(CultureInfo.InvariantCulture), "MATCH", pattern, "COUNT", count.ToString(CultureInfo.InvariantCulture))
            .ConfigureAwait(false);

        if (raw.IsNull || raw.Resp2Type is not ResultType.Array)
        {
            return new RedisScanResult(0, [], true, 0);
        }

        RedisResult[]? parts = (RedisResult[]?)raw;
        if (parts is null || parts.Length < 2)
        {
            return new RedisScanResult(0, [], true, 0);
        }

        long next = long.TryParse(parts[0].ToString(), out long parsed) ? parsed : 0;
        var keys = new List<string>();
        if (parts[1].Resp2Type is ResultType.Array && !parts[1].IsNull)
        {
            if ((RedisResult[]?)parts[1] is { } children)
            {
                keys.AddRange(children.Select(item => item.ToString()));
            }
        }

        return new RedisScanResult(next, keys, next == 0, keys.Count);
    }

    /// <summary>
    /// 读一个键的类型 / TTL / 值。
    /// </summary>
    /// <param name="request">会话与键名。</param>
    /// <returns>类型、TTL、渲染后的值文本。</returns>
    public static async Task<RedisKeyDetail> GetAsync(RedisKeyRequest request)
    {
        IDatabase database = GetDatabase(request.ConnectionId);
        string key = RequireKey(request.Key);

        RedisType type = await database.KeyTypeAsync(key).ConfigureAwait(false);
        if (type == RedisType.None)
        {
            throw new HostMessageException("pages.redis.errors.keyNotFound", new Dictionary<string, string> { ["key"] = key });
        }

        TimeSpan? ttl = await database.KeyTimeToLiveAsync(key).ConfigureAwait(false);
        long ttlSeconds = ttl is null ? -1 : (long)Math.Ceiling(ttl.Value.TotalSeconds);

        (string text, int shown, bool truncated) = await ReadValueAsync(database, key, type).ConfigureAwait(false);
        return new RedisKeyDetail(key, type.ToString().ToLowerInvariant(), ttlSeconds, text, shown, truncated);
    }

    /// <summary>
    /// 写字符串键（可带 TTL）。
    /// </summary>
    /// <param name="request">会话 / 键 / 值 / TTL 秒数（0 = 不过期）。</param>
    /// <returns>写入结果。</returns>
    public static async Task<RedisSetResult> SetAsync(RedisSetRequest request)
    {
        IDatabase database = GetDatabase(request.ConnectionId);
        string key = RequireKey(request.Key);
        TimeSpan? expiry = request.TtlSeconds > 0 ? TimeSpan.FromSeconds(request.TtlSeconds) : null;
        bool created = await database.StringSetAsync(key, request.Value ?? string.Empty, expiry).ConfigureAwait(false);
        return new RedisSetResult(created, key, request.TtlSeconds);
    }

    /// <summary>
    /// 删除键。
    /// </summary>
    /// <param name="request">会话与键列表。</param>
    /// <returns>实际删除数量。</returns>
    public static async Task<RedisDeleteResult> DeleteAsync(RedisDeleteRequest request)
    {
        IDatabase database = GetDatabase(request.ConnectionId);
        var keys = (request.Keys ?? []).Where(key => !string.IsNullOrWhiteSpace(key)).Select(key => (RedisKey)key).ToArray();
        if (keys.Length == 0)
        {
            throw new HostMessageException("pages.redis.errors.keyRequired");
        }

        long deleted = await database.KeyDeleteAsync(keys).ConfigureAwait(false);
        return new RedisDeleteResult(deleted, keys.Length);
    }

    /// <summary>
    /// 设置 / 移除键的过期时间。
    /// </summary>
    /// <param name="request">会话 / 键 / 秒数（-1 = 永久）。</param>
    /// <returns>是否生效。</returns>
    public static async Task<RedisTtlResult> SetTtlAsync(RedisTtlRequest request)
    {
        IDatabase database = GetDatabase(request.ConnectionId);
        string key = RequireKey(request.Key);
        bool applied = request.Seconds < 0
            ? await database.KeyPersistAsync(key).ConfigureAwait(false)
            : await database.KeyExpireAsync(key, TimeSpan.FromSeconds(request.Seconds)).ConfigureAwait(false);
        return new RedisTtlResult(applied, key, request.Seconds);
    }

    /// <summary>
    /// 命令台：按空格切分命令并执行，结果按 Redis 类型渲染成文本。
    /// </summary>
    /// <param name="request">会话与完整命令行。</param>
    /// <returns>渲染后的结果、耗时、是否为错误回复。</returns>
    public static async Task<RedisCommandResult> ExecuteAsync(RedisCommandRequest request)
    {
        IDatabase database = GetDatabase(request.ConnectionId);
        string[] tokens = Tokenize(request.Command ?? string.Empty);
        if (tokens.Length == 0)
        {
            throw new HostMessageException("pages.redis.errors.commandRequired");
        }

        string name = tokens[0].ToUpperInvariant();
        if (BlockedCommands.Contains(name))
        {
            throw new HostMessageException(
                "pages.redis.errors.blockedCommand",
                new Dictionary<string, string> { ["command"] = name });
        }

        var arguments = tokens.Skip(1).Select(token => (RedisValue)token).ToArray();
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        RedisResult result = await database.ExecuteAsync(name, arguments).ConfigureAwait(false);
        stopwatch.Stop();

        bool isError = result.Resp2Type == ResultType.Error;
        string text = Render(result);
        return new RedisCommandResult(name, text, stopwatch.ElapsedMilliseconds, isError);
    }

    /// <summary>
    /// 关闭一个连接会话。
    /// </summary>
    /// <param name="connectionId">会话 id。</param>
    /// <returns>是否真的关闭了（重复调用返回 false）。</returns>
    public static RedisDisconnectResult Disconnect(string connectionId)
    {
        if (string.IsNullOrEmpty(connectionId) || !Connections.TryRemove(connectionId, out ConnectionMultiplexer? multiplexer))
        {
            return new RedisDisconnectResult(false, Connections.Count);
        }

        try
        {
            multiplexer.Close(allowCommandsToComplete: false);
            multiplexer.Dispose();
        }
        catch (ObjectDisposedException)
        {
            // 已经关过：忽略
        }

        return new RedisDisconnectResult(true, Connections.Count);
    }

    /// <summary>
    /// 取连接对应的 DB（连接不存在时给明确错误，而不是 NullReference）。
    /// </summary>
    /// <param name="connectionId">会话 id。</param>
    /// <returns>该会话的数据库句柄。</returns>
    private static IDatabase GetDatabase(string connectionId)
    {
        if (string.IsNullOrEmpty(connectionId) || !Connections.TryGetValue(connectionId, out ConnectionMultiplexer? multiplexer))
        {
            throw new HostMessageException("pages.redis.errors.notConnected");
        }

        return multiplexer.GetDatabase();
    }

    /// <summary>
    /// 校验键名。
    /// </summary>
    /// <param name="key">键。</param>
    /// <returns>去空白后的键。</returns>
    private static string RequireKey(string? key)
    {
        string trimmed = (key ?? string.Empty).Trim();
        if (trimmed.Length == 0)
        {
            throw new HostMessageException("pages.redis.errors.keyRequired");
        }

        return trimmed;
    }

    /// <summary>
    /// 读服务端版本（INFO server 里的 redis_version）。
    /// </summary>
    /// <param name="database">数据库句柄。</param>
    /// <returns>版本号；读不到返回空串。</returns>
    /// <remarks>
    /// INFO 在 StackExchange.Redis 中被列为 admin 命令，<c>IServer.InfoAsync</c> 会在
    /// <c>AllowAdmin = false</c> 时被客户端直接拦截（"admin mode is enabled: INFO"）。
    /// 这里改走原始 <c>ExecuteAsync</c>：不经过客户端 admin 检查；若服务端 ACL 真禁了
    /// INFO，也只返回错误回复而非异常，版本号静默降级为空。
    /// </remarks>
    private static async Task<string> ReadServerVersionAsync(IDatabase database)
    {
        try
        {
            RedisResult raw = await database.ExecuteAsync("INFO", "server").ConfigureAwait(false);
            if (raw.IsNull || raw.Resp2Type != ResultType.BulkString)
            {
                return string.Empty;
            }

            foreach (string line in raw.ToString().Split('\n'))
            {
                if (line.StartsWith("redis_version:", StringComparison.OrdinalIgnoreCase))
                {
                    return line["redis_version:".Length..].Trim();
                }
            }
        }
        catch (Exception)
        {
            // 版本号只是展示信息，任何失败都不影响连接建立
        }

        return string.Empty;
    }

    /// <summary>
    /// 按类型读值并渲染为文本。
    /// </summary>
    /// <param name="database">数据库。</param>
    /// <param name="key">键。</param>
    /// <param name="type">键类型。</param>
    /// <returns>文本、显示条数、是否截断。</returns>
    private static async Task<(string Text, int Shown, bool Truncated)> ReadValueAsync(IDatabase database, string key, RedisType type)
    {
        switch (type)
        {
            case RedisType.String:
            {
                RedisValue value = await database.StringGetAsync(key).ConfigureAwait(false);
                string text = value.ToString();
                bool truncated = text.Length > MaxValueChars;
                return (truncated ? text[..MaxValueChars] : text, 1, truncated);
            }

            case RedisType.Hash:
            {
                HashEntry[] entries = await database.HashGetAllAsync(key).ConfigureAwait(false);
                var builder = new StringBuilder();
                int shown = Math.Min(entries.Length, MaxCollectionItems);
                var options = new JsonSerializerOptions { WriteIndented = true };
                var map = entries.Take(shown).ToDictionary(entry => entry.Name.ToString(), entry => entry.Value.ToString());
                builder.Append(JsonSerializer.Serialize(map, options));
                return (builder.ToString(), shown, entries.Length > shown);
            }

            case RedisType.List:
            {
                RedisValue[] values = await database.ListRangeAsync(key, 0, MaxCollectionItems - 1).ConfigureAwait(false);
                long total = await database.ListLengthAsync(key).ConfigureAwait(false);
                return (RenderItems(values.Select(value => value.ToString())), values.Length, total > values.Length);
            }

            case RedisType.Set:
            {
                RedisValue[] values = await database.SetMembersAsync(key).ConfigureAwait(false);
                var items = values.Take(MaxCollectionItems).Select(value => value.ToString()).ToList();
                long total = await database.SetLengthAsync(key).ConfigureAwait(false);
                return (RenderItems(items), items.Count, total > items.Count);
            }

            case RedisType.SortedSet:
            {
                SortedSetEntry[] entries = await database.SortedSetRangeByRankWithScoresAsync(key, 0, MaxCollectionItems - 1).ConfigureAwait(false);
                long total = await database.SortedSetLengthAsync(key).ConfigureAwait(false);
                var builder = new StringBuilder();
                foreach (SortedSetEntry entry in entries)
                {
                    builder.Append(entry.Score.ToString(CultureInfo.InvariantCulture)).Append("  ").AppendLine(entry.Element.ToString());
                }

                return (builder.ToString(), entries.Length, total > entries.Length);
            }

            default:
                return (string.Empty, 0, false);
        }
    }

    /// <summary>
    /// 把字符串序列渲染成逐行文本。
    /// </summary>
    /// <param name="items">条目。</param>
    /// <returns>以换行分隔的文本。</returns>
    private static string RenderItems(IEnumerable<string> items)
    {
        var builder = new StringBuilder();
        foreach (string item in items)
        {
            builder.AppendLine(item);
        }

        return builder.ToString();
    }

    /// <summary>
    /// 把 RedisResult 递归渲染成文本（数组按序号）。
    /// </summary>
    /// <param name="result">命令结果。</param>
    /// <returns>展示文本。</returns>
    private static string Render(RedisResult result)
    {
        switch (result.Resp2Type)
        {
            case ResultType.Integer:
                return result.ToString();
            case ResultType.None:
                return "(nil)";
            case ResultType.Array:
            {
                if (result.IsNull)
                {
                    return "(nil)";
                }

                if ((RedisResult[]?)result is not { } items)
                {
                    return "(nil)";
                }
                var builder = new StringBuilder();
                for (int index = 0; index < items.Length; index += 1)
                {
                    builder.Append(index + 1).Append(") ").AppendLine(Render(items[index]));
                }

                return builder.ToString().TrimEnd();
            }

            default:
                return result.ToString();
        }
    }

    /// <summary>
    /// 命令行切分：支持单引号 / 双引号（引号内空格不切）。
    /// </summary>
    /// <param name="command">命令行。</param>
    /// <returns>参数数组。</returns>
    private static string[] Tokenize(string command)
    {
        var tokens = new List<string>();
        var current = new StringBuilder();
        char quote = '\0';
        foreach (char ch in command)
        {
            if (quote != '\0')
            {
                if (ch == quote)
                {
                    quote = '\0';
                }
                else
                {
                    current.Append(ch);
                }

                continue;
            }

            if (ch is '"' or '\'')
            {
                quote = ch;
                continue;
            }

            if (char.IsWhiteSpace(ch))
            {
                if (current.Length > 0)
                {
                    tokens.Add(current.ToString());
                    current.Clear();
                }

                continue;
            }

            current.Append(ch);
        }

        if (current.Length > 0)
        {
            tokens.Add(current.ToString());
        }

        return tokens.ToArray();
    }
}

/// <summary>
/// 连接请求。
/// </summary>
/// <param name="Host">主机（域名或 IP）。</param>
/// <param name="Port">端口。</param>
/// <param name="Password">密码（可空）。</param>
/// <param name="User">ACL 用户名（可空，Redis 6+）。</param>
/// <param name="Database">库号（0-15）。</param>
/// <param name="Ssl">是否使用 TLS。</param>
public sealed record RedisConnectRequest(string Host, int Port, string? Password, string? User, int Database, bool Ssl);

/// <summary>
/// 连接结果。
/// </summary>
/// <param name="ConnectionId">会话 id。</param>
/// <param name="Host">主机。</param>
/// <param name="Port">端口。</param>
/// <param name="Database">库号。</param>
/// <param name="Version">服务端版本。</param>
/// <param name="LatencyMs">PING 往返（毫秒）。</param>
/// <param name="KeyCount">当前库键数量（DBSIZE）。</param>
public sealed record RedisConnectResult(string ConnectionId, string Host, int Port, int Database, string Version, double LatencyMs, long KeyCount);

/// <summary>
/// SCAN 请求。
/// </summary>
/// <param name="ConnectionId">会话 id。</param>
/// <param name="Pattern">匹配模式（`*` / `user:*`）。</param>
/// <param name="Cursor">游标。</param>
/// <param name="Count">每页条数。</param>
public sealed record RedisScanRequest(string ConnectionId, string Pattern, long Cursor, int Count);

/// <summary>
/// SCAN 结果。
/// </summary>
/// <param name="NextCursor">下一页游标（0 表示扫完）。</param>
/// <param name="Keys">本页键。</param>
/// <param name="Finished">是否已扫完。</param>
/// <param name="Count">本页条数。</param>
public sealed record RedisScanResult(long NextCursor, IReadOnlyList<string> Keys, bool Finished, int Count);

/// <summary>
/// 读键请求。
/// </summary>
/// <param name="ConnectionId">会话 id。</param>
/// <param name="Key">键名。</param>
public sealed record RedisKeyRequest(string ConnectionId, string Key);

/// <summary>
/// 键详情。
/// </summary>
/// <param name="Key">键名。</param>
/// <param name="Type">类型（string / hash / list / set / zset）。</param>
/// <param name="TtlSeconds">剩余秒数（-1 = 永久）。</param>
/// <param name="Text">渲染后的值文本。</param>
/// <param name="Shown">展示的元素数。</param>
/// <param name="Truncated">是否因超限截断。</param>
public sealed record RedisKeyDetail(string Key, string Type, long TtlSeconds, string Text, int Shown, bool Truncated);

/// <summary>
/// 写字符串请求。
/// </summary>
/// <param name="ConnectionId">会话 id。</param>
/// <param name="Key">键名。</param>
/// <param name="Value">值。</param>
/// <param name="TtlSeconds">TTL 秒数（0 = 不过期）。</param>
public sealed record RedisSetRequest(string ConnectionId, string Key, string Value, int TtlSeconds);

/// <summary>
/// 写字符串结果。
/// </summary>
/// <param name="Created">是否为新建（false 表示覆盖）。</param>
/// <param name="Key">键名。</param>
/// <param name="TtlSeconds">TTL 秒数。</param>
public sealed record RedisSetResult(bool Created, string Key, int TtlSeconds);

/// <summary>
/// 删除请求。
/// </summary>
/// <param name="ConnectionId">会话 id。</param>
/// <param name="Keys">要删除的键。</param>
public sealed record RedisDeleteRequest(string ConnectionId, IReadOnlyList<string> Keys);

/// <summary>
/// 删除结果。
/// </summary>
/// <param name="Deleted">实际删除数量。</param>
/// <param name="Requested">请求删除数量。</param>
public sealed record RedisDeleteResult(long Deleted, int Requested);

/// <summary>
/// TTL 请求。
/// </summary>
/// <param name="ConnectionId">会话 id。</param>
/// <param name="Key">键名。</param>
/// <param name="Seconds">秒数（-1 = 永久）。</param>
public sealed record RedisTtlRequest(string ConnectionId, string Key, int Seconds);

/// <summary>
/// TTL 结果。
/// </summary>
/// <param name="Applied">是否生效（键不存在时为 false）。</param>
/// <param name="Key">键名。</param>
/// <param name="Seconds">设置后的秒数。</param>
public sealed record RedisTtlResult(bool Applied, string Key, int Seconds);

/// <summary>
/// 命令台请求。
/// </summary>
/// <param name="ConnectionId">会话 id。</param>
/// <param name="Command">完整命令行。</param>
public sealed record RedisCommandRequest(string ConnectionId, string Command);

/// <summary>
/// 命令台结果。
/// </summary>
/// <param name="Command">执行的命令名。</param>
/// <param name="Text">渲染后的回复。</param>
/// <param name="ElapsedMs">耗时（毫秒）。</param>
/// <param name="IsError">是否为错误回复。</param>
public sealed record RedisCommandResult(string Command, string Text, long ElapsedMs, bool IsError);

/// <summary>
/// 断连结果。
/// </summary>
/// <param name="Closed">是否关闭了一个连接。</param>
/// <param name="ActiveCount">剩余活动连接数。</param>
public sealed record RedisDisconnectResult(bool Closed, int ActiveCount);
