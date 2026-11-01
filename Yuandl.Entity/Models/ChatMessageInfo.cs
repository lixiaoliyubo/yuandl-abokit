// 【模块】Yuandl.Entity/Models/ChatMessageInfo.cs
// 【性质】数据实体层（数据库/服务共用模型）
using SqlSugar;
using Yuandl.Entity.RootTkey;

namespace Yuandl.Entity.Models;

/// <summary>
/// 聊天消息信息 —— 「AI 助手」页的消息表。
/// </summary>
/// <remarks>
/// <para>
/// 运行时落点：**远程 TiDB** 的 <c>ChatMessage_Info</c>。
/// </para>
/// <para>
/// 🔴 列宽按远程 DDL 对齐：<c>SessionId varchar(50) NOT NULL</c>、
/// <c>Role varchar(20) NOT NULL</c>、<c>Content varchar(4000) NOT NULL</c>、<c>Sort int NOT NULL</c>。
/// </para>
/// <para>
/// ⚠️ <c>Content</c> 上限 4000 **字符**（不是字节）。本工程同样受此限制且未做截断，
/// 超长回复会被远程拒收（1406）；仅在 README §6.53 登记风险。
/// </para>
/// <para>
/// ⚠️ <b><see cref="Sort"/> 在一问一答之间会取到同一个值</b>：AI 占位模型先取
/// <c>Sort = Messages.Count</c>，随后用户消息也取 <c>Messages.Count</c>（此时占位模型尚未入列），
/// 故两条记录 Sort 相同。读取端只按 <c>Sort</c> 排序、靠自增主键兜底顺序，
/// **等价保留**（见 README §6.53 保留怪癖表）。
/// </para>
/// </remarks>
[SugarTable("ChatMessage_Info")]
public class ChatMessageInfo : DateEntityTkey<int>
{
    /// <summary>
    /// 所属会话的 <see cref="ChatSessionInfo.SessionId"/>。
    /// </summary>
    [SugarColumn(ColumnDataType = "nvarchar", Length = 50, IsNullable = false)]
    public string SessionId { get; set; } = string.Empty;

    /// <summary>
    /// 角色：<c>user</c> / <c>assistant</c> / <c>system</c>。
    /// </summary>
    /// <remarks>
    /// <c>system</c> 在本页不是「系统提示词」，而是**流式异常的落点**：
    /// 流式过程抛异常时把消息角色改成 <c>system</c>，
    /// 已流出的部分正文照旧落库。
    /// <para>
    /// ⚠️ <b>用户点「停止」通常不会落到 <c>system</c></b>：`ChatStreamAsync` 的
    /// <c>while (!reader.EndOfStream &amp;&amp; !token.IsCancellationRequested)</c> 在两次读取
    /// **之间**看到令牌已取消就直接退出（不抛异常），于是 <c>catch</c> 不执行、角色保持
    /// <c>assistant</c>。读线程几乎总是阻塞在不感知令牌的 <c>EndOfStream</c> 上，所以这是取消的常态
    /// —— 只有取消恰好落在令牌感知的读取期间才抛 <c>OperationCanceledException</c>。
    /// 这条不规律已用 <c>tools/verify-chat.mjs</c> 两边分别取证（README §6.53）。
    /// </para>
    /// </remarks>
    [SugarColumn(ColumnDataType = "nvarchar", Length = 20, IsNullable = false)]
    public string Role { get; set; } = string.Empty;

    /// <summary>
    /// 消息正文。
    /// </summary>
    [SugarColumn(ColumnDataType = "nvarchar", Length = 4000, IsNullable = false)]
    public string Content { get; set; } = string.Empty;

    /// <summary>
    /// 会话内排序值（见类注释的「一问一答同值」说明）。
    /// </summary>
    [SugarColumn(IsNullable = false)]
    public int Sort { get; set; }
}
