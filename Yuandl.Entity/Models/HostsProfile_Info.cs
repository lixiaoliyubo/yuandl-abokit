// 【模块】Yuandl.Entity/Models/HostsProfile_Info.cs
// 【性质】数据实体层（数据库/服务共用模型）
using SqlSugar;
using Yuandl.Entity.RootTkey;

namespace Yuandl.Entity.Models;

/// <summary>
/// hosts 方案（清单 ⑧.69）—— 一套命名的 hosts 快照。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么存库</b>：方案内容就是一份 hosts 全文，前端 <c>data</c> 域的通用 CRUD
/// 能直接存取，宿主只需要负责「写 hosts + flushdns」这一件提权相关的事
/// （见 <c>NativeBridge.Hosts.Profiles.cs</c>）。
/// </para>
/// <para>
/// 🔴 <b>本表不在 <c>AppTableRegistry</c> 之外的任何地方建</b>：远程库需先执行
/// <c>docs/sql/2026-10-29-hosts-profile.sql</c>（新工程不对生产库做 DDL）。
/// 本地覆盖模式（SQLite）由 <c>InitTablesIfLocal</c> 自动建表。
/// </para>
/// <para>
/// <b>同名方案视为同一个</b>：保存时先按 <see cref="Name"/> 查现成行，命中则改内容
/// （保留原 <see cref="DateEntityTkey{Tkey}.Id"/>），否则插入新行 —— 名字是用户识别方案的唯一依据。
/// </para>
/// </remarks>
public class HostsProfile_Info : DateEntityTkey<int>
{
    /// <summary>
    /// 方案名（用户可读，全局唯一由应用层保证）。
    /// </summary>
    [SugarColumn(ColumnDataType = "nvarchar", Length = 100, IsNullable = false)]
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// hosts 全文（CRLF 原样保存，应用时原样写回）。
    /// </summary>
    [SugarColumn(IsNullable = false, ColumnDataType = "text")]
    public string Content { get; set; } = string.Empty;

    /// <summary>
    /// 备注（可空，便于记住「这套是指向测试环境还是本地」）。
    /// </summary>
    [SugarColumn(ColumnDataType = "nvarchar", Length = 500, IsNullable = false)]
    public string Description { get; set; } = string.Empty;

    /// <summary>
    /// 保存时的生效映射条数（列表直接显示，不必把全文取回前端算）。
    /// </summary>
    [SugarColumn(IsNullable = false)]
    public int ActiveCount { get; set; }
}
