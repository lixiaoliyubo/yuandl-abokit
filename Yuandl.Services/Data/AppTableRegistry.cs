// 【模块】Yuandl.Services/Data/AppTableRegistry.cs
// 【前端入口】经宿主桥接 NativeBridge.Duplicate、NativeBridge.Data、NativeBridge.Hosts.Profiles 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
using SqlSugar;
using Yuandl.Entity.Models;

namespace Yuandl.Services.Data;

/// <summary>
/// 表查找结果。
/// </summary>
/// <param name="Table">解析出的表包装；失败时为 <see langword="null"/>。</param>
/// <param name="Code">失败时的机器可读错误码（直接回给前端）。</param>
/// <param name="Problem">失败时面向用户的说明。</param>
/// <returns>解析成功时 <c>Table</c> 非空且 <c>Ok</c> 为 <see langword="true"/>；失败时 <c>Table</c> 为 null，<c>Code</c>/<c>Problem</c> 给出原因。</returns>
internal readonly record struct AppTableLookup(IAppTable? Table, string? Code, string? Problem)
{
    /// <summary>
    /// 是否解析成功。
    /// </summary>
    public bool Ok => Table is not null;
}

/// <summary>
/// 应用表注册表 —— 桥接层按**表名**取到泛型 CRUD 包装的唯一入口。
/// </summary>
/// <remarks>
/// <para>
/// 🔴 <b>白名单是安全边界</b>：桥接方法接收的是前端传来的表名字符串，
/// 若直接拼进 SqlSugar 就等于把「任意表读写」暴露给页面。这里用一张固定字典
/// 把表名收敛到 11 张页面领域表，未登记的表名一律 <c>UnknownTable</c> 拒绝。
/// </para>
/// <para>
/// <b>为什么要它</b>：按 D2 决策（README §6.47），书签 / 剪贴板历史 / 常用颜色 /
/// 文件搜索过滤目录 / 远程桌面连接这 5 个页面此前把数据放在浏览器 <c>localStorage</c>，
/// 现改回远程库。若为每张表各写一套 Store + 桥接，就是 9 份几乎相同的 CRUD 复制；
/// 收拢到「泛型实现 + 白名单注册」后，**新增一张表只需在 <see cref="TableTypes"/> 里加一行**
/// （开闭原则），桥接方法一个都不用改。
/// </para>
/// <para>
/// <b>建表</b>：只在本地 SQLite 覆盖模式（<see cref="AppDatabase.AllowsSchemaInit"/>）下执行，
/// 远程生产库一律**不做建表**。
/// </para>
/// <para>
/// 🔴 <b>例外：允许"最小加列"</b>。§6.50 的 API 客户端两张表（<c>RequestGroup_info</c> /
/// <c>Request_info</c>）的 <c>Raw</c> / <c>Url</c> 只有
/// <c>varchar(255)</c>，放不下 POST 请求体；不做扩展就只能把整包请求塞进 255 字符。
/// 因此经确认后只做**加列**（不改类型、不删列、不动既有行），脚本是
/// <c>tools/migrate-apiclient-ddl.py</c>（幂等 + 默认 dry-run + 执行前备份）。
/// 除此之外的远程库仍然禁 DDL。
/// </para>
/// </remarks>
internal static class AppTableRegistry
{
    /// <summary>
    /// 表名 → 实体类型（**白名单**，顺序即诊断输出顺序）。
    /// </summary>
    private static readonly Dictionary<string, Type> TableTypes = new(StringComparer.Ordinal)
    {
        ["Bookmark_Info"] = typeof(BookmarkInfo),
        ["BookmarkCategory_Info"] = typeof(BookmarkCategoryInfo),
        ["ClipboardHistory_Info"] = typeof(ClipboardHistoryInfo),
        ["Color_Info"] = typeof(Color_Info),
        ["CheckedItem"] = typeof(CheckedItem),
        ["RdpConnection_Info"] = typeof(RdpConnection_Info),
        ["RdpConnectionGroup_Info"] = typeof(RdpConnectionGroup_Info),
        // API 客户端（§6.50）：资源树节点与请求。两张表经最小 DDL 扩列
        // （见 tools/migrate-apiclient-ddl.py），其余不做 DDL。
        ["RequestGroup_info"] = typeof(RequestGroup_info),
        ["Request_info"] = typeof(Request_info),
        // AI 助手（§6.53）：会话与消息。复用既有表，不做 DDL。
        ["ChatSession_Info"] = typeof(ChatSessionInfo),
        ["ChatMessage_Info"] = typeof(ChatMessageInfo),
        // 二维码/条形码（§6.54）：复用既有表；此前做过两处最小 DDL
        // （见 tools/migrate-barcode-ddl.py：三列 varchar→text、补 BarcodeType 列）。
        ["BarCode_Info"] = typeof(BarCode_Info),
        // 音乐播放器（§6.56）：歌库与播放状态。复用既有表，不做 DDL。
        // SongPlay / SongPlayList 两列是 varchar(4000) 的 IsJson 列，写入整包 JSON 由实体层负责。
        ["Music_Info"] = typeof(Music_Info),
        ["Music_Config"] = typeof(Music_Config),
        // 鼠标键盘录制（§6.58）：脚本表与页面快捷键表。复用既有表，不做 DDL。
        // ⚠️ Mock_Acttion 的拼写（Acttion）是既有错误，刻意保留以兼容既有数据。
        ["Mock_Acttion"] = typeof(MockActtion),
        ["Keyboard_Info"] = typeof(KeyboardInfo),
        // hosts 方案（§3.11 #69）：一套命名的 hosts 快照。
        // 🔴 远程库需先执行 docs/sql/2026-10-29-hosts-profile.sql（新工程不对生产库做 DDL）。
        ["HostsProfile_Info"] = typeof(HostsProfile_Info),
        // AI 提示词模板（§3.7 #47）：一段可复用的提示词。
        // 🔴 远程库需先执行 docs/sql/2026-10-29-ai-prompt.sql（新工程不对生产库做 DDL）。
        ["AiPrompt_Info"] = typeof(AiPrompt_Info),
    };

    private static readonly object Gate = new();
    private static readonly Dictionary<string, IAppTable> Cache = new(StringComparer.Ordinal);
    private static SqlSugarScope? _cachedClient;

    /// <summary>
    /// 已登记的表名（诊断与前端提示用）。
    /// </summary>
    public static IReadOnlyCollection<string> KnownTables => TableTypes.Keys;

    /// <summary>
    /// 解析表名并返回可用的 CRUD 包装。
    /// </summary>
    /// <param name="table">表名（必须命中白名单）。</param>
    /// <returns>解析成功时含 CRUD 包装；表名未登记或数据库未配置时返回带 <c>Code</c> 与 <c>Problem</c> 的失败结果。</returns>
    public static AppTableLookup Resolve(string? table)
    {
        if (string.IsNullOrWhiteSpace(table) || !TableTypes.TryGetValue(table.Trim(), out Type? entityType))
        {
            return new AppTableLookup(
                null,
                "UnknownTable",
                $"Unregistered table: {(string.IsNullOrWhiteSpace(table) ? "(empty)" : table)}; " +
                $"available tables: {string.Join(", ", TableTypes.Keys)}");
        }

        if (!AppDatabase.Shared.TryGetClient(out SqlSugarScope? client, out string? problem) || client is null)
        {
            return new AppTableLookup(null, AppDatabase.NotConfiguredCode, problem);
        }

        lock (Gate)
        {
            // 客户端换过（如配置热改）就丢掉缓存，避免用旧连接操作新库
            if (!ReferenceEquals(_cachedClient, client))
            {
                Cache.Clear();
                _cachedClient = client;
            }

            if (!Cache.TryGetValue(table, out IAppTable? wrapper))
            {
                wrapper = (IAppTable)Activator.CreateInstance(
                    typeof(AppTable<>).MakeGenericType(entityType), client)!;
                Cache[table] = wrapper;
            }

            // 本地覆盖模式才建表；远程生产库不动 DDL
            AppDatabase.Shared.InitTablesIfLocal(client, entityType);

            return new AppTableLookup(wrapper, null, null);
        }
    }
}
