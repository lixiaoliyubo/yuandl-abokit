// 【模块】src/Yuandl.Entity/Models/MockActtion.cs
// 【性质】数据实体层（数据库/服务共用模型）
using SqlSugar;
using Yuandl.Entity.RootTkey;

namespace Yuandl.Entity.Models;

/// <summary>
/// 鼠标键盘录制脚本表 —— 存放 MouseKeyPage 录制的动作脚本。
/// </summary>
/// <remarks>
/// <para>
/// 与远程库基线 DDL 一致（见 <c>docs/_ledger/07-remote-baseline.md</c>）。
/// </para>
/// <para>
/// 🔴 <b>四列全部 NOT NULL</b>（远程 DDL 无 DEFAULT）：插入时
/// <see cref="ActionName"/> / <see cref="CurrentScript"/> / <see cref="StartTime"/> /
/// <see cref="Count"/> 都**必须**显式赋值，漏一个就是插入失败。
/// </para>
/// <para>
/// 表名 <c>Mock_Acttion</c> 是历史拼写错误（Acttion），**刻意照留** ——
/// 远程库已有该表，改名会破坏既有数据兼容。
/// </para>
/// </remarks>
[SugarTable("Mock_Acttion")]
public class MockActtion : DateEntityTkey<int>
{
    /// <summary>
    /// 脚本名称。
    /// </summary>
    [SugarColumn(ColumnDataType = "nvarchar", Length = 255, IsNullable = false, ColumnDescription = "脚本名称")]
    public string ActionName { get; set; } = string.Empty;

    /// <summary>
    /// 脚本内容（逐行：<c>Mouse,{按钮},{Delta},{X},{Y}</c> / <c>Keyboard,{按键}</c>）。
    /// </summary>
    [SugarColumn(ColumnDataType = "nvarchar", Length = 255, IsNullable = false, ColumnDescription = "脚本内容")]
    public string CurrentScript { get; set; } = string.Empty;

    /// <summary>
    /// 开始执行前的倒计时（秒）。
    /// </summary>
    [SugarColumn(IsNullable = false, ColumnDescription = "倒计时秒")]
    public int StartTime { get; set; }

    /// <summary>
    /// 循环执行次数。
    /// </summary>
    [SugarColumn(IsNullable = false, ColumnDescription = "循环次数")]
    public int Count { get; set; } = 1;
}
