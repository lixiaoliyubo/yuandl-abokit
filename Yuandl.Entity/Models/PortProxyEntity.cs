using SqlSugar;
using Yuandl.Entity.RootTkey;

namespace Yuandl.Entity.Models;

/// <summary>
/// 端口转发规则表 - 存储端口转发（本地端口 → 远程主机:端口）的配置。
/// </summary>
/// <remarks>
/// <para>
/// 逐行搬运自旧工程 <c>E:\开发工具集\Yuandl.Entity\Models\PortProxyEntity.cs</c>，
/// 表名（<c>PortProxy</c>）、列名与列类型**逐项保留**。
/// </para>
/// <para>
/// <b>本表是真实存在的行为基线</b>（与 <c>DatabaseSyncInfo</c> 相反，见其类头说明）：
/// 实测旧工程 <c>bin\Debug\net8.0-windows\mydatabase.db</c> 里 <c>PortProxy</c> 表存在且有数据。
/// 旧表 DDL：
/// </para>
/// <code>
/// CREATE TABLE "PortProxy"(
///   "Id" integer NOT NULL PRIMARY KEY AUTOINCREMENT,
///   "LocalPort" varchar(255) NOT NULL,
///   "RemoteHost" varchar(255) NOT NULL,
///   "RemotePort" varchar(255) NOT NULL,
///   "IsEnabled" bit NOT NULL,
///   "CreateBy" nvarchar(100) NULL,
///   "CreateTime" datetime NOT NULL,
///   "ModifyBy" nvarchar(100) NULL,
///   "ModifyTime" datetime NULL, `Remark` varchar(255), `Status` varchar(255))
/// </code>
/// <para>
/// <b>差异一（已登记，必需）：<see cref="Remark"/> 补 <c>IsNullable = true</c>。</b>
/// 实体上原本没有任何 <c>SugarColumn</c> 标注，而 SqlSugar 对「未显式标注 <c>IsNullable</c>」的列
/// 一律按 <c>NOT NULL</c> 建表 —— 新架构的 <c>PortProxyStore</c> 会 CodeFirst 建表，
/// 若不补标注会建出 <c>Remark NOT NULL</c>，而页面允许备注留空（旧版亦然），
/// 一保存就 <c>SQLite Error 19: NOT NULL constraint failed</c>（与 §6.45 同一类坑）。
/// 旧库的 <c>Remark</c> 本身是 <c>NULL</c> 可空（DDL 里无 NOT NULL），故补标注只是
/// <b>让新库 DDL 与旧库实际结构一致</b>，不改业务语义。
/// </para>
/// <para>
/// <b>差异二（已登记）：不迁入旧库的历史死列 <c>Status</c>（varchar(255)）。</b>
/// 旧实体类里并没有 <c>Status</c> 属性，该列是更早版本的实体残留（旧库样例数据里存着
/// <c>'已停止'</c> 这样的文本）。旧版运行期从不读写它（页面的运行状态是
/// <c>PortProxyItem.Status</c> 这个内存字段，从不落库），因此新库 CodeFirst 不会建该列。
/// 由于 SqlSugar 的查询会显式列出列名，指向旧库时多出的这一列会被忽略，双向兼容。
/// </para>
/// </remarks>
[SugarTable("PortProxy")]
public class PortProxyEntity : DateEntityTkey<int>
{
    /// <summary>
    /// 本地端口，监听的端口号
    /// </summary>
    [SugarColumn(ColumnName = "LocalPort", IsNullable = false)]
    public string LocalPort { get; set; } = string.Empty;

    /// <summary>
    /// 远程主机地址，目标服务器IP或域名
    /// </summary>
    [SugarColumn(ColumnName = "RemoteHost", IsNullable = false)]
    public string RemoteHost { get; set; } = string.Empty;

    /// <summary>
    /// 远程端口，目标服务器端口号
    /// </summary>
    [SugarColumn(ColumnName = "RemotePort", IsNullable = false)]
    public string RemotePort { get; set; } = string.Empty;

    /// <summary>
    /// 是否启用该端口代理规则
    /// </summary>
    [SugarColumn(ColumnName = "IsEnabled", IsNullable = false)]
    public bool IsEnabled { get; set; }

    /// <summary>
    /// 备注信息，用于描述该代理规则的用途
    /// </summary>
    /// <remarks>差异：补 <c>IsNullable = true</c>（旧版未标注 → DDL 生成 NOT NULL，无法写入 null）。</remarks>
    [SugarColumn(IsNullable = true)]
    public string? Remark { get; set; }
}
