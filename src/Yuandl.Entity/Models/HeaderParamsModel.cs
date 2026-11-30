// 【模块】src/Yuandl.Entity/Models/HeaderParamsModel.cs
// 【性质】数据实体层（数据库/服务共用模型）
using Yuandl.Entity.Enums;

namespace Yuandl.Entity.Models;

/// <summary>
/// 键值参数行 —— Params / Headers / form-data 三个表格共用同一个形状。
/// </summary>
/// <remarks>
/// <para>
/// 🔴 <b>这里是普通 POCO 而非可观察对象</b>：
/// 它的唯一持久化形态是被 <c>[SugarColumn(IsJson = true)]</c> 序列化成 JSON
/// 存进 <c>Request_info</c> 的四个列里，**宿主侧不需要变更通知**
/// （变更通知是视图层的需求，本工程视图层在 Vue，改用 Pinia/ref 驱动）。
/// SqlSugar 的 <c>IsJson</c> 默认走 Newtonsoft.Json，按**声明顺序 + PascalCase**
/// 输出，故下面属性名与顺序必须保持严格一致：
/// <c>{"Key":..,"IsCheck":..,"Value":..,"ValueType":..,"Description":..}</c>。
/// </para>
/// <para>
/// 🔴 <b>默认值不可改</b>：<c>IsCheck = true</c>（新增行默认启用）与
/// <c>ValueType = Text</c> 是既有行为，前端"加一行"直接沿用，
/// 改了会让新建参数行的默认勾选状态不一致。
/// </para>
/// </remarks>
public class HeaderParamsModel
{
    /// <summary>
    /// 键名。
    /// </summary>
    public string Key { get; set; } = string.Empty;

    /// <summary>
    /// 该行是否参与本次请求（界面上是行首复选框）。
    /// </summary>
    public bool IsCheck { get; set; } = true;

    /// <summary>
    /// 值；<see cref="ValueType"/> 为 File 时是文件绝对路径。
    /// </summary>
    public string Value { get; set; } = string.Empty;

    /// <summary>
    /// 取值形态（仅 form-data 表格可改）。
    /// </summary>
    public ValueTypeEnum ValueType { get; set; } = ValueTypeEnum.Text;

    /// <summary>
    /// 备注，不参与请求组装。
    /// </summary>
    public string Description { get; set; } = string.Empty;
}
