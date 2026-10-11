using SqlSugar;
using Yuandl.Entity.Enums;
using Yuandl.Entity.RootTkey;

namespace Yuandl.Entity.Models;

/// <summary>
/// 导航卡片表 —— 「概览」页卡片墙的配置来源（图标 / 标题 / 描述 / 全局快捷键）。
/// </summary>
/// <remarks>
/// <para>
/// 逐行搬运自旧工程 <c>E:\开发工具集\Yuandl.Entity\Models\NavigationCard.cs</c>，
/// 表名（<c>NavigationCard</c>）、列名与列类型逐项保留 —— 远程库实测 <b>16 行</b>存量配置，
/// 列类型见 <c>DESC NavigationCard</c>。
/// </para>
/// <para>
/// 🔴 <b>两处刻意的结构保留，不要「顺手统一」</b>：
/// </para>
/// <list type="number">
/// <item>
/// <b><c>isSystem</c> 首字母小写</b>：远程列名就是 <c>isSystem</c>（不是 <c>IsSystem</c>）。
/// 属性名即列名（SqlSugar 默认策略），改成大写会让映射落空。
/// </item>
/// <item>
/// <b><c>Shortcut</c> 用 <see cref="string"/> 而非 <c>object</c> + <c>IsJson</c></b>：
/// 旧实体是 <c>[SugarColumn(IsJson = true)] object</c>，页面 VM 拿到后再做
/// <c>item.Shortcut.ToJson().ToObject&lt;HotkeyCode&gt;()</c> —— <b>先反序列化再序列化再反序列化</b>，
/// 属旧实现的冗余怪癖（已在需求账 <c>03-management-node.md</c> §4 功能点 13 登记）。
/// 这里直接以**原始 JSON 文本**读写该列，语义等价且少两次转换；
/// 文本 → <c>HotkeyCode</c> 的解析由宿主侧 <c>HotkeyCode.Parse</c> 负责
/// （该类型需要 WPF 的 <c>KeyInterop</c>，而 <c>Yuandl.Entity</c> 是 net8.0 无 WPF）。
/// </item>
/// </list>
/// <para>
/// <b>列中 JSON 的真实形态</b>（远程库实测，不要想当然）：
/// <c>{"Win":false,"Ctrl":true,"Alt":false,"Shift":false,"Code":68,"Key":""}</c>
/// —— <b>PascalCase</b>，与旧 <c>HotkeyCode</c> 上那些 <c>[JsonPropertyName("win")]</c>
/// 属性名**不一致**（说明旧写入路径没用 STJ 默认策略）。空值写作 <c>{}</c>。
/// 因此读取端必须大小写不敏感，写入端必须产出 PascalCase，否则会污染同一列里两种写法。
/// </para>
/// </remarks>
[SugarTable("NavigationCard")]
public class NavigationCard : DateEntityTkey<int>
{
    /// <summary>
    /// 导航卡片对应的**旧页面类名**（如 <c>Base64Page</c>）—— 同时也是导航键。
    /// </summary>
    /// <remarks>
    /// 🔴 这是与「新前端路由」之间的唯一桥梁：旧 <c>IWindow.Navigate(Name)</c> 用的是它，
    /// 新架构靠宿主 <c>Services/Home/LegacyPageRoutes</c> 把它翻成路由路径。
    /// 允许为 <see langword="null"/>（远程库该列虽为 NOT NULL，但历史行里存在空串）。
    /// </remarks>
    [SugarColumn(ColumnDataType = "nvarchar", Length = 255, IsNullable = false)]
    public string? Name { get; set; }

    /// <summary>
    /// 卡片图标 —— 存的是**旧工程 Fluent 图标名**（如 <c>Bug24</c>、<c>Certificate24</c>）。
    /// </summary>
    /// <remarks>
    /// 与原生导航栏一样，新壳用的是 Segoe MDL2 Assets；因此需要一层
    /// 「Fluent 名 → MDL2 码位」的换算（宿主 <c>Services/Home/NavCardIcons</c>）。
    /// 换算表覆盖远程库现有 16 个取值，未命中给兜底字形而不是豆腐块。
    /// </remarks>
    [SugarColumn(ColumnDataType = "nvarchar", Length = 255, IsNullable = false)]
    public string Icon { get; set; } = string.Empty;

    /// <summary>卡片标题。</summary>
    [SugarColumn(ColumnDataType = "nvarchar", Length = 255, IsNullable = false)]
    public string Title { get; set; } = string.Empty;

    /// <summary>卡片描述（旧页两行省略显示）。</summary>
    [SugarColumn(ColumnDataType = "nvarchar", Length = 255, IsNullable = false)]
    public string Description { get; set; } = string.Empty;

    /// <summary>是否启用。旧页只捞 <c>Status = true</c> 的行（实测 16 行全为 1）。</summary>
    [SugarColumn(IsNullable = false)]
    public bool Status { get; set; }

    /// <summary>是否关注/收藏。旧页 HomePage 未使用该列。</summary>
    [SugarColumn(IsNullable = false)]
    public bool IsFollow { get; set; }

    /// <summary>所属工具组。</summary>
    [SugarColumn(IsNullable = false)]
    public PageToolEnum ToolType { get; set; }

    /// <summary>
    /// 是否为系统默认卡片。
    /// </summary>
    /// <remarks>
    /// 🔴 属性名保持小写开头 —— 远程列名就是 <c>isSystem</c>，改名即映射落空。
    /// </remarks>
    [SugarColumn(IsNullable = false)]
    public bool isSystem { get; set; }

    /// <summary>
    /// 快捷键配置的**原始 JSON 文本**（列 <c>varchar(4000) NOT NULL</c>，空值写作 <c>{}</c>）。
    /// </summary>
    /// <remarks>
    /// 解析与生成统一走宿主 <c>HotkeyCode</c>，保证与旧实现产出**逐字一致**的
    /// <see cref="KeyboardValue"/>（如 <c>Ctrl + NumPad5</c>）。
    /// </remarks>
    [SugarColumn(ColumnDataType = "varchar", Length = 4000, IsNullable = false)]
    public string Shortcut { get; set; } = "{}";

    /// <summary>
    /// 全局快捷键的文本键（如 <c>Ctrl + D</c>）—— 全局热键按它匹配。
    /// </summary>
    /// <remarks>
    /// 可空，且**允许与 <see cref="Shortcut"/> 不一致**：远程库实测第 6、9 行
    /// <c>Shortcut</c> 有值（<c>Code=70</c>）而 <c>KeyboardValue</c> 为 NULL —— 照留，
    /// 即「卡片上显示了组合键、但没有生效的全局热键」，旧版行为如此。
    /// </remarks>
    [SugarColumn(ColumnDataType = "varchar", Length = 200, IsNullable = true)]
    public string? KeyboardValue { get; set; }
}
