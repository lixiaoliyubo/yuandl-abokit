// 【模块】Yuandl.Entity/Models/RdpConnection_Info.cs
// 【性质】数据实体层（数据库/服务共用模型）
using SqlSugar;
using Yuandl.Entity.RootTkey;

namespace Yuandl.Entity.Models;

/// <summary>
/// 远程桌面连接信息模型 —— 存储 RDP 连接的详细配置。
/// </summary>
/// <remarks>
/// <para>
/// 远程库现有 **4 行**（分组 1 行），是真实的用户连接配置。
/// </para>
/// <para>
/// 🔴 <b>远程列几乎全为 <c>NOT NULL</c></b>（<c>Name</c> / <c>Remark</c> / <c>Host</c> /
/// <c>Port</c> / <c>Domain</c> / <c>PassWord</c> / <c>UserName</c>），
/// 写入前须把空值归一为 <c>""</c>（<c>Port</c> 用 <c>3389</c> 兜底），不能写 null。
/// </para>
/// </remarks>
public class RdpConnection_Info : DateEntityTkey<int>
{
    /// <summary>
    /// 连接名称，用于标识和描述连接。
    /// </summary>
    [SugarColumn(IsNullable = false, ColumnDataType = "nvarchar", Length = 200, ColumnDescription = "名称")]
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// 所属分组 ID。
    /// </summary>
    [SugarColumn(IsNullable = false)]
    public int GroupId { get; set; }

    /// <summary>
    /// 备注信息。
    /// </summary>
    [SugarColumn(ColumnDataType = "nvarchar", Length = 255, IsNullable = false)]
    public string Remark { get; set; } = string.Empty;

    /// <summary>
    /// 远程计算机的主机名或 IP 地址。
    /// </summary>
    [SugarColumn(ColumnDataType = "nvarchar", Length = 255, IsNullable = false)]
    public string Host { get; set; } = string.Empty;

    /// <summary>
    /// 远程桌面服务端口号，默认为 3389。
    /// </summary>
    [SugarColumn(IsNullable = false)]
    public int Port { get; set; } = 3389;

    /// <summary>
    /// 远程计算机的域名，用于域环境下的身份验证。
    /// </summary>
    [SugarColumn(ColumnDataType = "nvarchar", Length = 255, IsNullable = false)]
    public string Domain { get; set; } = string.Empty;

    /// <summary>
    /// 登录远程计算机的用户名。
    /// </summary>
    [SugarColumn(ColumnDataType = "nvarchar", Length = 255, IsNullable = false)]
    public string UserName { get; set; } = string.Empty;

    /// <summary>
    /// 登录远程计算机的密码。
    /// </summary>
    [SugarColumn(ColumnDataType = "nvarchar", Length = 255, IsNullable = false)]
    public string PassWord { get; set; } = string.Empty;

    /// <summary>
    /// 是否收藏（首页/列表的「收藏」筛选依据）。
    /// </summary>
    /// <remarks>
    /// 远程库需先执行 <c>docs/sql/2026-11-16-rdp-favorite.sql</c> 加列；
    /// 列默认 0，既有连接不受影响。
    /// </remarks>
    [SugarColumn(IsNullable = false, ColumnDescription = "是否收藏")]
    public bool Favorite { get; set; }

    /// <summary>
    /// 分组名称（非数据库字段，用于显示）。
    /// </summary>
    [SugarColumn(IsIgnore = true)]
    public string? GroupName { get; set; }
}

/// <summary>
/// 远程桌面连接分组信息模型 —— 用于管理和组织 RDP 连接。
/// </summary>
/// <remarks>
/// 远程 DDL：<c>Id / Name / Rank</c> + 审计列（<c>CreateBy</c>/<c>ModifyBy</c> 可空，
/// <c>CreateTime</c> 非空，<c>ModifyTime</c> 可空）→ 与 <see cref="DateEntityTkey{Tkey}"/> 一致。
/// </remarks>
public class RdpConnectionGroup_Info : DateEntityTkey<int>
{
    /// <summary>
    /// 分组名称。
    /// </summary>
    [SugarColumn(ColumnDataType = "nvarchar", Length = 255, IsNullable = false)]
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// 分组排序序号，用于控制显示顺序。
    /// </summary>
    [SugarColumn(IsNullable = false)]
    public int Rank { get; set; }

    /// <summary>
    /// 是否处于编辑状态（非数据库字段）。
    /// </summary>
    [SugarColumn(IsIgnore = true)]
    public bool IsEditing { get; set; }
}
