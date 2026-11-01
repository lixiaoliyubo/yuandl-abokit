// 【模块】Yuandl.Entity/Models/BarCode_Info.cs
// 【性质】数据实体层（数据库/服务共用模型）
using SqlSugar;
using Yuandl.Entity.Enums;
using Yuandl.Entity.RootTkey;

namespace Yuandl.Entity.Models;

/// <summary>
/// 条码/二维码记录表 —— 生成与识别的历史。
/// </summary>
/// <remarks>
/// <para>
/// 类名带下划线是历史遗留（默认表名 = 类名 = <c>BarCode_Info</c>），<b>不要重命名</b> ——
/// 一改表名就找不到远程已有表。
/// </para>
/// <para>
/// 对该表做了<b>两处最小 DDL</b>
/// （脚本 <c>tools/migrate-barcode-ddl.py</c>，幂等 + 默认 dry-run + 执行前备份）：
/// </para>
/// <list type="number">
/// <item>
/// <c>Content</c> / <c>LogoSource</c> / <c>PicUrl</c>：<c>varchar(255)</c> → <c>text</c>。
/// 前两者是"长文本/长路径放不下"的硬约束，<c>PicUrl</c> 与 <c>LogoSource</c> 同源同风险故一并放宽。
/// </item>
/// <item>
/// <b>新增</b> <c>BarcodeType</c> 列。
/// 之前同名成员写成<b>字段</b>（<c>public string BarcodeType = "CODE_128";</c>）而非属性，
/// SqlSugar 只映射属性，导致这一列在库里根本不存在，属漏写 <c>{ get; set; }</c> 的笔误，故按缺陷修复。
/// </item>
/// </list>
/// <para>
/// 🔴 <b>ImgSource 的语义</b>：图落本地盘、本列只存<b>相对路径</b>
/// （形如 <c>BarCode\ab12….png</c>），避免 Base64 超出 <c>varchar(255)</c>。
/// </para>
/// </remarks>
public class BarCode_Info : DateEntityTkey<int>
{
    /// <summary>
    /// 条码内容（二维码里可以是很长的文本/URL，故列类型为 <c>text</c>）。
    /// </summary>
    [SugarColumn(ColumnDataType = "text", IsNullable = false)]
    public string Content { get; set; } = string.Empty;

    /// <summary>
    /// 待识别图片的文件地址（「识别」页签选的原图路径）。
    /// </summary>
    [SugarColumn(ColumnDataType = "text", IsNullable = true)]
    public string? PicUrl { get; set; }

    /// <summary>
    /// 记录类型：条形码 / 二维码 / 识别结果。
    /// </summary>
    /// <remarks>
    /// 落库为 <c>int</c>，对应 <see cref="CodeTypeEnum"/> 的序号。
    /// </remarks>
    [SugarColumn(ColumnDataType = "int", IsNullable = false, ColumnDescription = "0=None 1=BarCode 2=QrCode")]
    public CodeTypeEnum CodeType { get; set; } = CodeTypeEnum.None;

    /// <summary>
    /// 条码宽度（像素）。
    /// </summary>
    [SugarColumn(ColumnDataType = "int", IsNullable = false, ColumnDescription = "条码宽度")]
    public int Width { get; set; } = 300;

    /// <summary>
    /// 条码高度（像素）。
    /// </summary>
    [SugarColumn(ColumnDataType = "int", IsNullable = false, ColumnDescription = "条码高度")]
    public int Height { get; set; } = 100;

    /// <summary>
    /// 静区边距。
    /// </summary>
    [SugarColumn(ColumnDataType = "int", IsNullable = false, ColumnDescription = "边距")]
    public int Margin { get; set; } = 2;

    /// <summary>
    /// 前景色，WPF <c>Color.ToString()</c> 的 <c>#AARRGGBB</c> 形态（如 <c>#FF000000</c>）。
    /// </summary>
    /// <remarks>
    /// 初值取 <c>BarCodeModel</c> 的默认前景色（<c>Colors.Black</c>），与页面新建时的取值一致。
    /// </remarks>
    [SugarColumn(ColumnDataType = "nvarchar", Length = 255, IsNullable = false, ColumnDescription = "前景色")]
    public string Foreground { get; set; } = "#FF000000";

    /// <summary>
    /// 背景色，<c>#AARRGGBB</c> 形态（如 <c>#FFFFFFFF</c>）。
    /// </summary>
    [SugarColumn(ColumnDataType = "nvarchar", Length = 255, IsNullable = false, ColumnDescription = "背景色")]
    public string Background { get; set; } = "#FFFFFFFF";

    /// <summary>
    /// 纠错级别（<c>L</c>/<c>M</c>/<c>Q</c>/<c>H</c>）。
    /// </summary>
    /// <remarks>
    /// 可空：识别得到的记录不设级别。
    /// </remarks>
    [SugarColumn(ColumnDataType = "nvarchar", Length = 255, IsNullable = true, ColumnDescription = "纠错级别")]
    public string? ErrorLevel { get; set; }

    /// <summary>
    /// Logo 图片的本地路径（「上传Logo」选择的原图路径）。
    /// </summary>
    [SugarColumn(ColumnDataType = "text", IsNullable = true)]
    public string? LogoSource { get; set; }

    /// <summary>
    /// 生成/识别的图片在本地仓库中的<b>相对路径</b>（<c>BarCode\&lt;hash&gt;.png</c>）。
    /// </summary>
    /// <remarks>
    /// 相对 <c>%LOCALAPPDATA%\Yuandl.DevTools\</c>，由 <c>BarcodeImageStore</c> 解析。
    /// 刻意不用绝对路径：远程库是多机共享的，绝对路径在别的机器上可能指向另一个用户的目录。
    /// <see langword="null"/> 或空串表示"没有本地图"，页面回退到按参数实时重生成缩略图。
    /// </remarks>
    [SugarColumn(ColumnDataType = "nvarchar", Length = 255, IsNullable = true, ColumnDescription = "本地图片相对路径")]
    public string? ImgSource { get; set; }

    /// <summary>
    /// 条码格式名（<c>BarcodeFormat</c> 的字符串形态，如 <c>CODE_128</c> / <c>QR_CODE</c>）。
    /// </summary>
    /// <remarks>
    /// 本成员为属性并已补上对应的库列。
    /// </remarks>
    [SugarColumn(ColumnDataType = "nvarchar", Length = 50, IsNullable = false, ColumnDescription = "条码格式名")]
    public string BarcodeType { get; set; } = "CODE_128";
}
