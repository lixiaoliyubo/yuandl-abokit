// 【模块】Yuandl.Services/System/EventLogService.cs
// 【前端入口】经宿主桥接 NativeBridge.EventLog 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace Yuandl.Services.SystemLogs;

/// <summary>
/// Windows 事件日志查看服务（§2.2）：列日志 → 过滤 → 分页取条目。
/// </summary>
/// <remarks>
/// <para>
/// 🔴 <b>过滤在内存做、分页在过滤结果上做</b>：事件日志 API 没有"按级别 + 关键字"的
/// 服务端过滤（那是 EventLogQuery/CLR 安全组的领域，引包与提权复杂度不划算）。
/// 常见日志量级（几万条）全量扫一遍在亚秒级，先把命中的**索引**收集起来再按页取，
/// 同一页反复翻动不会重复扫。
/// </para>
/// <para>
/// 🔴 <b>Security 日志要提权</b>：非管理员打开会抛
/// <see cref="System.Security.SecurityException"/>，原样上抛给桥接层转稳定错误码，
/// **不静默降级**（用户需要知道"为什么看不到"）。
/// </para>
/// </remarks>
public sealed class EventLogService
{
    /// <summary>
    /// 默认列出的日志名（Windows 三大常规日志）。
    /// </summary>
    public static readonly string[] DefaultLogs = ["Application", "System", "Security"];

    /// <summary>
    /// 单条消息的最大长度（防个别异常条目把响应撑爆；超出截断并加省略标记）。
    /// </summary>
    private const int MaxMessageLength = 4000;

    /// <summary>
    /// 单个日志名的可读性探测：能打开（哪怕 0 条）才算"可用"。
    /// </summary>
    /// <param name="logName">日志名（Application / System / Security / 自定义）。</param>
    /// <returns>是否可读；不可读的原因码（accessDenied / notExist）。</returns>
    public (bool Ok, string Reason) Probe(string logName)
    {
        try
        {
            using EventLog log = new(logName);
            _ = log.Entries.Count;
            return (true, string.Empty);
        }
        catch (System.Security.SecurityException)
        {
            return (false, "accessDenied");
        }
        catch (Exception)
        {
            return (false, "notExist");
        }
    }

    /// <summary>
    /// 过滤并分页取条目。
    /// </summary>
    /// <param name="logName">日志名。</param>
    /// <param name="levels">级别白名单（Error/Warning/Information/SuccessAudit/FailureAudit）；空 = 全部。</param>
    /// <param name="source">来源子串（忽略大小写；空 = 不过滤）。</param>
    /// <param name="keywords">消息关键字（忽略大小写；空 = 不过滤）。</param>
    /// <param name="sinceIso">起始时间（ISO；空 = 不过滤）。</param>
    /// <param name="page">页码（1 起）。</param>
    /// <param name="pageSize">页大小。</param>
    /// <returns>命中总数 + 当前页条目（时间倒序）。</returns>
    public EventLogPage Query(
        string logName,
        string[] levels,
        string source,
        string keywords,
        string sinceIso,
        int page,
        int pageSize)
    {
        using EventLog log = new(logName);
        EventLogEntryCollection all = log.Entries;

        DateTime? since = null;
        if (DateTime.TryParse(sinceIso, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out DateTime parsed))
        {
            since = parsed;
        }

        var levelSet = new HashSet<string>(levels ?? [], StringComparer.OrdinalIgnoreCase);
        var hitIndexes = new List<int>(all.Count);
        for (int index = 0; index < all.Count; index++)
        {
            EventLogEntry entry = all[index];
            if (levelSet.Count > 0 && !levelSet.Contains(entry.EntryType.ToString()))
            {
                continue;
            }

            if (!string.IsNullOrWhiteSpace(source)
                && entry.Source?.IndexOf(source, StringComparison.OrdinalIgnoreCase) < 0)
            {
                continue;
            }

            if (since.HasValue && entry.TimeWritten < since.Value.ToLocalTime())
            {
                continue;
            }

            if (!string.IsNullOrWhiteSpace(keywords))
            {
                string message = SafeMessage(entry);
                if (message.IndexOf(keywords, StringComparison.OrdinalIgnoreCase) < 0)
                {
                    continue;
                }
            }

            hitIndexes.Add(index);
        }

        // 时间倒序 = 索引倒序（EventLogEntries 按写入顺序追加）
        hitIndexes.Reverse();
        int totalPages = (int)Math.Ceiling(hitIndexes.Count / (double)pageSize);
        int skip = (Math.Max(1, page) - 1) * pageSize;
        var items = new List<EventLogEntryDto>(Math.Min(pageSize, hitIndexes.Count));
        foreach (int index in hitIndexes.Skip(skip).Take(pageSize))
        {
            items.Add(ToDto(index, all[index]));
        }

        return new EventLogPage(logName, hitIndexes.Count, page, totalPages, items);
    }

    /// <summary>
    /// 把一条事件转成桥接 DTO（消息超长截断；异常字段不致命）。
    /// </summary>
    /// <param name="index">该条目在原始日志集合中的下标（前端翻页定位用）。</param>
    /// <param name="entry">原始事件条目。</param>
    /// <returns>供前端渲染的条目 DTO。</returns>
    private static EventLogEntryDto ToDto(int index, EventLogEntry entry)
    {
        string raw = SafeMessage(entry);
        string message = raw.Length > MaxMessageLength ? Truncate(raw, MaxMessageLength) : raw;

        return new EventLogEntryDto(
            index,
            // 🔴 展示用格式统一 yyyy-MM-dd HH:mm:ss（与 NativeBridge/DiskUsage 一致）；
            //    "o"（ISO 8601）会带 T 与小数秒，直接上表格非常难读。
            entry.TimeWritten.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
            entry.EntryType.ToString(),
            entry.Source ?? string.Empty,
            entry.InstanceId,
            message);
    }

    /// <summary>
    /// 读消息文本：个别条目（提供程序被卸载等）读 Message 会抛异常，按空串处理。
    /// </summary>
    /// <param name="entry">原始事件条目。</param>
    /// <returns>消息正文；读取抛异常或为 <c>null</c> 时返回空串。</returns>
    private static string SafeMessage(EventLogEntry entry)
    {
        try
        {
            return entry.Message ?? string.Empty;
        }
        catch (Exception)
        {
            return string.Empty;
        }
    }

    /// <summary>
    /// 截断超长消息（UTF-16 码元级截断，末尾加省略标记）。
    /// </summary>
    /// <param name="text">原文。</param>
    /// <param name="maxLength">保留的最大字符数。</param>
    /// <returns>不超过 <paramref name="maxLength"/> 的原文，或截断后追加 <c>…[truncated]</c> 的文本。</returns>
    private static string Truncate(string text, int maxLength) =>
        text.Length <= maxLength ? text : string.Concat(text.AsSpan(0, maxLength), "…[truncated]");
}

/// <summary>
/// 单条事件 DTO。
/// </summary>
/// <param name="Index">该条目在原始日志集合中的下标。</param>
/// <param name="Time">写入时间，格式 <c>yyyy-MM-dd HH:mm:ss</c>。</param>
/// <param name="Level">级别名（Error/Warning/Information/SuccessAudit/FailureAudit）。</param>
/// <param name="Source">事件来源（提供程序名）。</param>
/// <param name="InstanceId">事件实例 ID。</param>
/// <param name="Message">消息正文（超长时已截断）。</param>
public sealed record EventLogEntryDto(
    int Index,
    string Time,
    string Level,
    string Source,
    long InstanceId,
    string Message);

/// <summary>
/// 分页结果 DTO。
/// </summary>
/// <param name="LogName">日志名。</param>
/// <param name="TotalHits">过滤后的命中总条数（不是当前页条数）。</param>
/// <param name="Page">当前页码（1 起）。</param>
/// <param name="TotalPages">总页数。</param>
/// <param name="Items">当前页条目，时间倒序。</param>
public sealed record EventLogPage(
    string LogName,
    int TotalHits,
    int Page,
    int TotalPages,
    List<EventLogEntryDto> Items);
