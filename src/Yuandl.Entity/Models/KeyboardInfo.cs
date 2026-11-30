// 【模块】src/Yuandl.Entity/Models/KeyboardInfo.cs
// 【性质】数据实体层（数据库/服务共用模型）
using SqlSugar;
using Yuandl.Entity.RootTkey;

namespace Yuandl.Entity.Models;

/// <summary>
/// 页面快捷键表 —— 存放各页面可自定义的全局快捷键。
/// </summary>
/// <remarks>
/// <para>
/// 与远程库基线 DDL 一致（见 <c>docs/_ledger/07-remote-baseline.md</c>）。
/// </para>
/// <para>
/// <b>当前唯一消费者是 MouseKeyPage</b>：它按
/// <c>PageType = "MouseKeyPage" &amp; KeyType = Page</c> 查出「开始/停止录制」两个快捷键，
/// 首次进页面若无记录就**自动写入默认值**（Alt+Win+虚码 60 / 64）—— 这是既有的副作用语义。
/// </para>
/// <para>
/// 🔴 <b>NOT NULL 的列</b>：<see cref="Value"/> / <see cref="DefaultValue"/> /
/// <see cref="PageTitle"/> / <see cref="PageType"/> / <see cref="ActionType"/> /
/// <see cref="IsSystem"/> / <see cref="Status"/> / <see cref="KeyType"/>，
/// 插入时一个都不能少。
/// </para>
/// </remarks>
[SugarTable("Keyboard_Info")]
public class KeyboardInfo : DateEntityTkey<int>
{
    /// <summary>
    /// 当前绑定的快捷键值（<c>HotkeyCode</c> 的 JSON 串）。
    /// </summary>
    [SugarColumn(ColumnDataType = "nvarchar", Length = 255, IsNullable = false, ColumnDescription = "当前快捷键")]
    public string Value { get; set; } = string.Empty;

    /// <summary>
    /// 出厂默认快捷键值（用于「重置」）。
    /// </summary>
    [SugarColumn(ColumnDataType = "nvarchar", Length = 255, IsNullable = false, ColumnDescription = "默认快捷键")]
    public string DefaultValue { get; set; } = string.Empty;

    /// <summary>
    /// 所属页面标题（诊断用）。
    /// </summary>
    [SugarColumn(ColumnDataType = "nvarchar", Length = 255, IsNullable = false, ColumnDescription = "页面标题")]
    public string PageTitle { get; set; } = string.Empty;

    /// <summary>
    /// 所属页面标识（如 <c>MouseKeyPage</c>）。
    /// </summary>
    [SugarColumn(ColumnDataType = "nvarchar", Length = 255, IsNullable = false, ColumnDescription = "页面标识")]
    public string PageType { get; set; } = string.Empty;

    /// <summary>
    /// 动作标识（如 <c>Start</c> / <c>Stop</c>）。
    /// </summary>
    [SugarColumn(ColumnDataType = "nvarchar", Length = 255, IsNullable = false, ColumnDescription = "动作标识")]
    public string ActionType { get; set; } = string.Empty;

    /// <summary>
    /// 是否为系统内置（内置项不允许删除）。
    /// </summary>
    [SugarColumn(IsNullable = false, ColumnDescription = "是否系统内置")]
    public bool IsSystem { get; set; }

    /// <summary>
    /// 启用状态。
    /// </summary>
    [SugarColumn(IsNullable = false, ColumnDescription = "状态")]
    public bool Status { get; set; } = true;

    /// <summary>
    /// 快捷键归属类型（<c>0 = Page</c>）。
    /// </summary>
    [SugarColumn(IsNullable = false, ColumnDescription = "键类型")]
    public int KeyType { get; set; }
}
