using SqlSugar;
using Yuandl.Entity.RootTkey;

namespace Yuandl.Entity.Models;

/// <summary>
/// 剪贴板历史记录表 —— 存储剪贴板的文本与图片历史。
/// </summary>
/// <remarks>
/// <para>
/// 逐行搬运自旧工程 <c>E:\Yuandl.Entity\Models\ClipboardHistoryInfo.cs</c>。
/// 远程库现有 **140 行**；新工程早期版本曾改用浏览器 <c>localStorage</c>，
/// 按 D2 决策已回归远程库。
/// </para>
/// <para>
/// <b>旧版有一个「运行期真建表」的例外</b>：旧 <c>ClipboardManagerPageViewModel</c>
/// 会自行 <c>InitTables</c> 本表（全工程唯一一处）—— 也因此 <c>Content</c> / <c>ImageData</c>
/// 的 <c>IsNullable = true</c> 是真正生效过的标注。远程 DDL 与之一致（两列均可空）。
/// </para>
/// </remarks>
[SugarTable("ClipboardHistory_Info")]
public class ClipboardHistoryInfo : DateEntityTkey<int>
{
    /// <summary>内容类型（<c>Text</c> = 文本，<c>Image</c> = 图片）。</summary>
    [SugarColumn(ColumnDataType = "nvarchar", Length = 20, IsNullable = false, ColumnDescription = "内容类型")]
    public string ContentType { get; set; } = "Text";

    /// <summary>文本内容（文本类型时使用）。</summary>
    [SugarColumn(ColumnDataType = "text", IsNullable = true, ColumnDescription = "文本内容")]
    public string? Content { get; set; }

    /// <summary>图片 Base64 数据（图片类型时使用）。</summary>
    [SugarColumn(ColumnDataType = "text", IsNullable = true, ColumnDescription = "图片Base64数据")]
    public string? ImageData { get; set; }
}
