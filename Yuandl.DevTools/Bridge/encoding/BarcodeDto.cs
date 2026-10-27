namespace Yuandl.DevTools.Bridge;

/// <summary>
/// 生成条码的入参（<c>native.BarcodeGenerate</c>）。
/// </summary>
/// <remarks>
/// 颜色一律用 WPF <c>Color.ToString()</c> 的 <c>#AARRGGBB</c> 形态（如 <c>#FF000000</c>）——
/// 「历史行回填 → 重新生成」这条路上不需要任何额外的颜色转换。
/// </remarks>
internal sealed class BarcodeGenerateInput
{
    /// <summary>
    /// 条码内容。
    /// </summary>
    public string Content { get; init; } = string.Empty;

    /// <summary>
    /// 条码格式名（如 <c>QR_CODE</c> / <c>CODE_128</c>）。
    /// </summary>
    public string Format { get; init; } = string.Empty;

    /// <summary>
    /// 前景色（<c>#AARRGGBB</c>）。
    /// </summary>
    public string Foreground { get; init; } = string.Empty;

    /// <summary>
    /// 背景色（<c>#AARRGGBB</c>）。
    /// </summary>
    public string Background { get; init; } = string.Empty;

    /// <summary>
    /// 图片宽度（像素）。
    /// </summary>
    public int Width { get; init; } = 240;

    /// <summary>
    /// 图片高度（像素）。
    /// </summary>
    public int Height { get; init; } = 240;

    /// <summary>
    /// 静区边距。
    /// </summary>
    public int Margin { get; init; }

    /// <summary>
    /// 纠错级别名（<c>M</c>/<c>L</c>/<c>H</c>/<c>Q</c>）；空或缺失表示不写该 Hint。
    /// </summary>
    /// <remarks>
    /// 🔴 <b>条形码页必须传空</b>：AZTEC 格式一旦带上 <c>ERROR_CORRECTION</c> Hint
    /// 就必抛 <c>InvalidCastException</c>，
    /// 前端按"当前标签页是条形码就传空"处理，端到端用例里有专门一条盯着它。
    /// </remarks>
    public string? ErrorLevel { get; init; }

    /// <summary>
    /// Logo 图片路径；空表示不带 Logo。
    /// </summary>
    public string? LogoPath { get; init; }
}

/// <summary>
/// 识别条码的入参（<c>native.BarcodeDecode</c>）。
/// </summary>
/// <remarks>
/// <see cref="Path"/> 与 <see cref="Base64"/> 二选一（<see cref="Path"/> 优先）。
/// 用显式字段而不是"字符串里有没有 <c>\</c>"之类的启发式判断：Base64 也可能含 <c>/</c>、<c>+</c>，
/// 靠内容猜来源不可靠。
/// </remarks>
internal sealed class BarcodeDecodeInput
{
    /// <summary>
    /// 待识别图片的绝对路径。
    /// </summary>
    public string? Path { get; init; }

    /// <summary>
    /// 待识别图片的 Base64（PNG/JPG 均可）。
    /// </summary>
    public string? Base64 { get; init; }
}

/// <summary>
/// 条码图片结果（<c>native.BarcodeGenerate</c> 的返回）。
/// </summary>
/// <remarks>
/// 除 Base64 外还回**实际像素尺寸**：ZXing 的某些格式（如 PLESSEY）会无视请求宽度自行加宽，
/// 前端要按真实尺寸算预览缩放，否则缩略图会被拉伸。该值同时被端到端用例用来核对"出图尺寸"。
/// </remarks>
internal sealed class BarcodeImageResult
{
    /// <summary>
    /// PNG 的 Base64。
    /// </summary>
    public string Base64 { get; init; } = string.Empty;

    /// <summary>
    /// 实际出图宽度（像素）。
    /// </summary>
    public int Width { get; init; }

    /// <summary>
    /// 实际出图高度（像素）。
    /// </summary>
    public int Height { get; init; }
}

/// <summary>
/// 条码识别结果（<c>native.BarcodeDecode</c> 的返回）。
/// </summary>
/// <remarks>
/// 🔴 <b>识别失败必须显式表达</b>：ZXing 返回 <c>null</c> 时本实现以
/// <see cref="Found"/>=false 正常返回（预览图照旧回传），由页面明确提示"未能识别出条码"，
/// 绝不允许抛异常走全局处理器的静默吞掉路径（用户会看到"图出来了、结果栏空着、什么提示都没有"）。
/// </remarks>
internal sealed class BarcodeDecodeResult
{
    /// <summary>
    /// 是否识别成功。
    /// </summary>
    public bool Found { get; init; }

    /// <summary>
    /// 识别出的条码格式名；未识别出时为空串（不用 null，免得被序列化设置忽略掉）。
    /// </summary>
    public string Format { get; init; } = string.Empty;

    /// <summary>
    /// 识别出的文本；未识别出时为空串。
    /// </summary>
    public string Text { get; init; } = string.Empty;

    /// <summary>
    /// 源图的 PNG Base64（无论识别成功与否都回，页面用它刷新左侧预览）。
    /// </summary>
    public string Base64 { get; init; } = string.Empty;

    /// <summary>
    /// 源图宽度（像素）。
    /// </summary>
    public int Width { get; init; }

    /// <summary>
    /// 源图高度（像素）。
    /// </summary>
    public int Height { get; init; }
}

/// <summary>
/// 格式清单（<c>native.BarcodeFormats</c> 的返回）。
/// </summary>
/// <remarks>
/// 由宿主提供而不是写死在前端：这两张清单的<b>唯一来源</b>是所引 ZXing 版本的
/// <c>MultiFormatWriter.SupportedWriters</c>。写死在前端的话，某天升级 ZXing 就会出现
/// "页面给了个生成不了的格式、点生成才报错"的静默漂移。
/// </remarks>
internal sealed class BarcodeFormatCatalog
{
    /// <summary>
    /// 可选条码格式名（已排除 <c>QR_CODE</c> —— 它由二维码页签独占）。
    /// </summary>
    public IReadOnlyList<string> Formats { get; init; } = [];

    /// <summary>
    /// 可选纠错级别名，顺序为 <c>M → L → H → Q</c>（不是 L→M→Q→H 的自然序）。
    /// </summary>
    /// <remarks>
    /// 顺序与前端下拉框的填充顺序一致 —— 用户看到的默认选项与列表次序都不能变。
    /// </remarks>
    public IReadOnlyList<string> ErrorLevels { get; init; } = [];
}
