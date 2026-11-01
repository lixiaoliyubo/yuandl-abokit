// 【模块】Yuandl.Entity/Models/ChatSessionInfo.cs
// 【性质】数据实体层（数据库/服务共用模型）
using SqlSugar;
using Yuandl.Entity.RootTkey;

namespace Yuandl.Entity.Models;

/// <summary>
/// 聊天会话信息 —— 「AI 助手」页的会话主表。
/// </summary>
/// <remarks>
/// <para>
/// 运行时落点：**远程 TiDB** 的 <c>ChatSession_Info</c>。
/// </para>
/// <para>
/// 🔴 <b>列宽/可空性按远程 DDL 对齐</b>
/// （口径见 <c>docs/_ledger/07-remote-baseline.md</c> §3）：
/// 远程 <c>Name</c> 是 <c>varchar(50) NOT NULL</c>。新工程不对生产库做 DDL
/// （<c>AppDatabase.AllowsSchemaInit</c>），此处的 Length
/// 只在本地 SQLite 覆盖模式下才影响建表，按远程值写可避免两套 DDL 分叉。
/// </para>
/// <para>
/// ⚠️ <b>NOT NULL 列必须在写入前给值</b>：新增一行时若漏传 <c>Name</c> / <c>SessionId</c> /
/// <c>Provider</c> / <c>Model</c> / <c>Content</c>，远程会直接拒收
/// （<c>Column 'xxx' cannot be null</c>）。故这里一律给非 null 默认值 + <c>IsNullable = false</c>。
/// </para>
/// <para>
/// ⚠️ <c>Name</c> 只有 <b>50</b> 个字符：默认命名
/// <c>$"新会话 {DateTime.Now:yyyy-MM-dd HH:mm:ss}"</c>（4 + 19 = 23 字符），刚好放得下；
/// 若将来改成更长的命名，会撞 1406（Data too long）。
/// </para>
/// </remarks>
[SugarTable("ChatSession_Info")]
public class ChatSessionInfo : DateEntityTkey<int>
{
    /// <summary>
    /// 会话名称（远程 <c>varchar(50) NOT NULL</c>）。
    /// </summary>
    [SugarColumn(ColumnDataType = "nvarchar", Length = 50, IsNullable = false)]
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// 会话唯一标识（<see cref="Guid"/> 的 32 位无连字符形态），用于关联消息。
    /// </summary>
    [SugarColumn(ColumnDataType = "nvarchar", Length = 50, IsNullable = false)]
    public string SessionId { get; set; } = string.Empty;

    /// <summary>
    /// AI 服务提供商。
    /// </summary>
    /// <remarks>
    /// ⚠️ 发送消息时会把 <c>Model</c> 写进这一列（等价保留既有行为 —— 见 README §6.53）。
    /// 该列在本页只读不显。
    /// </remarks>
    [SugarColumn(ColumnDataType = "nvarchar", Length = 250, IsNullable = false)]
    public string Provider { get; set; } = string.Empty;

    /// <summary>
    /// AI 模型名（如 <c>deepseek-chat</c>）。
    /// </summary>
    [SugarColumn(ColumnDataType = "nvarchar", Length = 250, IsNullable = false)]
    public string Model { get; set; } = string.Empty;

    /// <summary>
    /// 会话内容摘要 —— 页面上就是「最后一条用户输入」，展示为会话列表第二行。
    /// </summary>
    [SugarColumn(ColumnDataType = "nvarchar", Length = 2000, IsNullable = false)]
    public string Content { get; set; } = string.Empty;
}
