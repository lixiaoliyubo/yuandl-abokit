using System.Drawing;
using System.IO;
using System.Text.Json;
using Yuandl.Common.Helper;
using Yuandl.Services.Barcode;
using Yuandl.Services.Desktop.Barcode;
using ZXing;
using ZXing.QrCode.Internal;
using DrawingColor = System.Drawing.Color;
// 🔴 ZXing 自带一个同名的 ZXing.FormatException，与本文件同时 using 会撞 CS0104。
//    凡"同时引 ZXing 与 System"的文件都要显式消歧，这里统一用别名钉死。
using FormatException = System.FormatException;
using MediaColor = System.Windows.Media.Color;
using MediaColorConverter = System.Windows.Media.ColorConverter;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>native</c> 域宿主对象 —— 二维码 / 条形码的生成、识别与图片存取（§6.54）。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么整体落在宿主</b>：生成要拿到像素级控制（宽高 / 边距 / 前景背景 / Logo 居中合成），
/// 识别要吃 GDI+ 位图；更关键的是<b>可验证性</b>—— ZXing 的 .NET 实现已被
/// <c>tools/oracle-qrcode</c> 固化为基准，端到端能做"出图 SHA256 逐字节比对"。
/// 换成前端 wasm 版就同时失去像素控制与这条比对链。
/// </para>
/// <para>
/// <b>留在前端的部分</b>：长度校验与提示文案（纯逻辑）、三种格式模型与默认值、
/// <c>#AARRGGBB</c> 颜色串的组装、历史行的筛选排序、拖拽缩放数学。判据仍是
/// "是否触碰系统边界"。
/// </para>
/// <para>
/// 🔴 <b>线程</b>：宿主对象方法由 WebView2 在线程池线程上调用，而生成/识别是纯 CPU 的
/// GDI+/ZXing 计算，**绝不能在 UI 线程上跑**（1024 像素的二维码能明显卡界面）。
/// 这里统一包一层 <see cref="RunJob"/> 再进线程池 —— 不阻塞调用者。
/// </para>
/// <para>
/// 🔴 <b>持久化</b>：本类只负责"图 → 本地文件 → 相对路径"，入库仍走通用表桥接
/// （<c>data.insertBarCode</c>）。PNG 的 Base64 不能直接写进 <c>varchar(255)</c> 的
/// <c>ImgSource</c> 列 —— 在 <c>STRICT_TRANS_TABLES</c> 下 100% 抛 1406，又会被全局异常处理器
/// <c>e.Handled = true</c> 静默吞掉。处置见 <see cref="BarcodeImageStore"/>。
/// </para>
/// </remarks>
public sealed partial class NativeBridge
{
    /// <summary>
    /// 纠错级别清单（顺序与前端下拉框一致：M → L → H → Q）。
    /// </summary>
    private static readonly string[] ErrorLevelNames = ["M", "L", "H", "Q"];

    /// <summary>
    /// 取可选条码格式与纠错级别清单（供页面初始化下拉框）。
    /// </summary>
    /// <remarks>
    /// 走 <c>MultiFormatWriter.SupportedWriters</c> 而不是在前端写死：清单的唯一来源是
    /// 所引 ZXing 版本，写死会在升级时静默漂移。与旧 VM 构造函数同样排除 <c>QR_CODE</c>
    /// （它由二维码页签独占，混进条形码下拉框就会生成出"二维码样子的条形码"）。
    /// </remarks>
    public Task<string> BarcodeFormats()
    {
        List<string> formats = MultiFormatWriter.SupportedWriters
            .Where(format => format != BarcodeFormat.QR_CODE)
            .Select(format => format.ToString())
            .ToList();

        return Task.FromResult(BridgeResult.OkJson(new BarcodeFormatCatalog
        {
            Formats = formats,
            ErrorLevels = ErrorLevelNames,
        }));
    }

    /// <summary>
    /// 生成二维码 / 条形码，返回 PNG 的 Base64 与实际像素尺寸。
    /// </summary>
    /// <param name="inputJson">
    /// <see cref="BarcodeGenerateInput"/> 的 JSON。
    /// </param>
    public Task<string> BarcodeGenerate(string inputJson)
    {
        if (!TryDeserialize(inputJson, out BarcodeGenerateInput? input) || input is null)
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidParams", string.Empty, "pages.host.errors.InvalidParams"));
        }

        // 旧 GenerateQRCode 对空内容是"返回空串"，而旧页面在调用前已挡掉空内容，
        // 所以这里给一个明确的失败码：万一前端的守卫将来失效，用户会看到原因而不是一张空白图。
        if (input.Content.IsNullOrEmpty())
        {
            return Task.FromResult(BridgeResult.FailJson("EmptyContent", string.Empty, "pages.qrCode.err.contentRequired"));
        }

        if (!Enum.TryParse(input.Format, ignoreCase: true, out BarcodeFormat format))
        {
            return Task.FromResult(BridgeResult.FailJson("UnknownFormat", string.Empty, "pages.host.errors.UnknownFormat"));
        }

        if (!TryParseColor(input.Foreground, "Foreground", out DrawingColor foreground, out string? colorProblem))
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidColor", colorProblem!, "pages.host.detail.failed", new { detail = colorProblem }));
        }

        if (!TryParseColor(input.Background, "Background", out DrawingColor background, out colorProblem))
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidColor", colorProblem!, "pages.host.detail.failed", new { detail = colorProblem }));
        }

        // 只有非空才带上纠错等级 Hint（AZTEC 一旦带上就抛 InvalidCastException）
        ErrorCorrectionLevel? level = FromLevelName(input.ErrorLevel);

        return RunJob(() =>
        {
            using Bitmap? image = BarcodeHelper.CreateBitmap(
                input.Content,
                format,
                foreground,
                background,
                input.Width,
                input.Height,
                input.Margin,
                level,
                input.LogoPath);

            if (image is null)
            {
                // 与旧 GenerateQRCode 的"内容为空 → 返回空串"对应（正常路径下前端已挡掉空内容）
                return BridgeResult.OkJson(new BarcodeImageResult());
            }

            return BridgeResult.OkJson(new BarcodeImageResult
            {
                Base64 = BarcodeImageCodec.ToPngBase64(image),
                Width = image.Width,
                Height = image.Height,
            });
        });
    }

    /// <summary>
    /// 识别图片中的二维码 / 条形码。
    /// </summary>
    /// <param name="inputJson">
    /// <see cref="BarcodeDecodeInput"/> 的 JSON。
    /// </param>
    /// <remarks>
    /// 🔴 识别不出<b>不是</b>调用失败：返回 <c>ok:true</c> + <c>found:false</c>，
    /// 并把源图的 Base64 一并回传（页面照旧刷新预览）。
    /// 绝不能在此时抛 <c>NullReferenceException</c> —— 那会被全局处理器静默吞掉，
    /// 用户既看不到结果也看不到原因。
    /// </remarks>
    public Task<string> BarcodeDecode(string inputJson)
    {
        if (!TryDeserialize(inputJson, out BarcodeDecodeInput? input) || input is null)
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidParams", string.Empty, "pages.host.errors.InvalidParams"));
        }

        bool fromPath = !string.IsNullOrWhiteSpace(input.Path);
        if (!fromPath && string.IsNullOrWhiteSpace(input.Base64))
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidParams", string.Empty, "pages.qrCode.err.imageSourceRequired"));
        }

        return RunJob(() =>
        {
            using Bitmap? image = fromPath ? LoadBitmap(input.Path!) : LoadBitmapFromBase64(input.Base64!);
            if (image is null)
            {
                return BridgeResult.FailJson(
                    "ImageLoadFailed",
                    string.Empty,
                    "pages.host.errors.ImageLoadFailed");
            }

            Result? result = BarcodeHelper.ParseBarCode(image);
            return BridgeResult.OkJson(new BarcodeDecodeResult
            {
                Found = result is not null,
                // 🔴 result 为 null 时绝不能访问其成员（会抛 NRE）；
                //    "识别不出"表达成 found:false（见 BarcodeDecodeResult 的备注）。
                Format = result?.BarcodeFormat.ToString() ?? string.Empty,
                Text = result?.Text ?? string.Empty,
                Base64 = BarcodeImageCodec.ToPngBase64(image),
                Width = image.Width,
                Height = image.Height,
            });
        });
    }

    /// <summary>
    /// 把生成/识别出的图落进本地图片仓库，返回**入库用的相对路径**。
    /// </summary>
    /// <param name="imageBase64">
    /// PNG 的 Base64。
    /// </param>
    /// <remarks>
    /// 需要两处都写：<c>BarCode_Info.ImgSource</c> 列存这个相对路径（<c>BarCode\xxx.png</c>），
    /// 历史行的缩略图再由 <see cref="BarcodeReadImage"/> 按路径读回。
    /// </remarks>
    public Task<string> BarcodeStoreImage(string imageBase64)
    {
        if (string.IsNullOrWhiteSpace(imageBase64))
        {
            return Task.FromResult(BridgeResult.FailJson("EmptyImage", string.Empty, "pages.host.errors.EmptyImage"));
        }

        return RunJob(() => BridgeResult.OkJson(new { path = BarcodeImageStore.Save(imageBase64) }));
    }

    /// <summary>
    /// 按入库的相对路径读回 PNG 的 Base64（历史行缩略图用）。
    /// </summary>
    /// <param name="storedPath">
    /// 入库值（<c>BarCode\xxx.png</c>）。
    /// </param>
    /// <remarks>
    /// 文件不存在**不是**错误：库里是共享的，别台机器写的行在本机就没有文件。
    /// 此时回 <c>ok:true</c> + 空 Base64，由前端回退到"按参数重新生成缩略图"。
    /// </remarks>
    public Task<string> BarcodeReadImage(string storedPath)
    {
        if (string.IsNullOrWhiteSpace(storedPath))
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidParams", string.Empty, "pages.qrCode.err.imagePathRequired"));
        }

        return RunJob(() =>
        {
            string base64 = BarcodeImageStore.ReadBase64(storedPath);
            return BridgeResult.OkJson(new { base64, found = base64.Length > 0 });
        });
    }

    /// <summary>
    /// 删除本地图片仓库里的一张图（历史行被删时顺手清理）。
    /// </summary>
    /// <param name="storedPath">
    /// 入库值（<c>BarCode\xxx.png</c>）。
    /// </param>
    public Task<string> BarcodeDeleteImage(string storedPath)
    {
        if (string.IsNullOrWhiteSpace(storedPath))
        {
            return Task.FromResult(BridgeResult.OkJson(new { removed = false }));
        }

        return RunJob(() => BridgeResult.OkJson(new { removed = BarcodeImageStore.Delete(storedPath) }));
    }

    /// <summary>
    /// 把 Base64 图另存到用户选定的路径。
    /// </summary>
    /// <param name="imageBase64">
    /// PNG 的 Base64。
    /// </param>
    /// <param name="filePath">
    /// 目标路径（来自 <c>file.PickSave</c>）。
    /// </param>
    /// <remarks>
    /// 🔴 <b>编码器怪癖</b>：只有 <c>.png</c> 落成 PNG，其余扩展名（含对话框默认的
    /// <c>.bmp</c>）都会落成 <b>JPEG</b> 字节。保持既有行为而非修正 —— 详见
    /// <see cref="BarcodeWpfCodec.SaveImageToFile"/> 的备注。
    /// </remarks>
    public Task<string> BarcodeSaveToFile(string imageBase64, string filePath)
    {
        if (string.IsNullOrWhiteSpace(imageBase64))
        {
            return Task.FromResult(BridgeResult.FailJson("EmptyImage", string.Empty, "pages.host.errors.EmptyImage"));
        }

        if (string.IsNullOrWhiteSpace(filePath))
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidPath", string.Empty, "pages.qrCode.err.savePathRequired"));
        }

        return RunJob(() =>
        {
            BarcodeWpfCodec.SaveImageToFile(BarcodeWpfCodec.Base64ToBitmapSource(imageBase64), filePath);
            return BridgeResult.OkJson(new { path = Path.GetFullPath(filePath) });
        });
    }

    // ---------------------------------------------------------------------
    // 内部辅助
    // ---------------------------------------------------------------------

    /// <summary>
    /// 在线程池上执行生成/识别作业，并把意外异常收敛成统一失败结果。
    /// </summary>
    /// <param name="job">
    /// 作业（内部已把可预期的失败表达成 <c>ok:false</c>）。
    /// </param>
    /// <remarks>
    /// 这里只兜"意外"（GDI+ 的 <c>OutOfMemoryException</c>、损坏图片的 <c>ArgumentException</c> 等）：
    /// 跨 COM 边界抛异常会被包成无法辨识的 HRESULT，前端拿不到可读原因。
    /// </remarks>
    private static Task<string> RunJob(Func<string> job) => Task.Run(() =>
    {
        try
        {
            return job();
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson("BarcodeError", ex.Message, "pages.host.detail.failed", new { detail = ex.Message });
        }
    });

    /// <summary>
    /// 反序列化入参（失败时统一回 <c>InvalidParams</c>）。
    /// </summary>
    private static bool TryDeserialize<T>(string json, out T? value)
    {
        try
        {
            value = BridgeJson.Deserialize<T>(json);
            return true;
        }
        catch (JsonException)
        {
            value = default;
            return false;
        }
    }

    /// <summary>
    /// 解析 <c>#AARRGGBB</c> / <c>#RRGGBB</c> / 色名，并转成 GDI+ 颜色。
    /// </summary>
    /// <param name="text">
    /// 颜色文本（入库格式就是 WPF <c>Color.ToString()</c> 的 <c>#AARRGGBB</c>）。
    /// </param>
    /// <param name="label">
    /// 用于错误文案的字段名（Foreground / Background）。
    /// </param>
    /// <param name="color">
    /// 解析结果。
    /// </param>
    /// <param name="problem">
    /// 失败原因。
    /// </param>
    /// <remarks>
    /// 用 WPF 的 <c>ColorConverter</c> 而不是自己切字符串：它接受 6 位/8 位十六进制与色名，
    /// 与旧 <c>BarCodeModelConverter</c> 回填历史行时的解析器<b>是同一个</b>，
    /// 因此"页面选的颜色 → 生成"和"库里的颜色串 → 生成"两条路得到完全一致的结果。
    /// </remarks>
    private static bool TryParseColor(string? text, string label, out DrawingColor color, out string? problem)
    {
        color = DrawingColor.Black;
        if (string.IsNullOrWhiteSpace(text))
        {
            problem = $"{label} cannot be empty";
            return false;
        }

        try
        {
            if (MediaColorConverter.ConvertFromString(text) is not MediaColor parsed)
            {
                problem = $"Unrecognized {label}: {text}";
                return false;
            }

            color = DrawingColor.FromArgb(parsed.A, parsed.R, parsed.G, parsed.B);
            problem = null;
            return true;
        }
        catch (Exception ex) when (ex is FormatException or NotSupportedException)
        {
            problem = $"Unrecognized {label}: {text}";
            return false;
        }
    }

    /// <summary>
    /// 纠错级别名 → ZXing 枚举。
    /// </summary>
    /// <param name="level">
    /// 级别名（大小写不敏感）。
    /// </param>
    /// <returns>
    /// 对应枚举；空值或无法识别时为 <see langword="null"/>。
    /// </returns>
    /// <remarks>
    /// 🔴 <b>宽松</b>语义：<b>认不出就当没有</b>（返回 null → 不写 Hint），
    /// 而不是报错；空输入直接返回 null，不进入枚举匹配。
    /// </remarks>
    private static ErrorCorrectionLevel? FromLevelName(string? level) =>
        string.IsNullOrWhiteSpace(level)
            ? null
            : level.ToUpperInvariant() switch
            {
                "L" => ErrorCorrectionLevel.L,
                "M" => ErrorCorrectionLevel.M,
                "Q" => ErrorCorrectionLevel.Q,
                "H" => ErrorCorrectionLevel.H,
                _ => null,
            };

    /// <summary>
    /// 从文件路径加载位图；路径不存在或不是图片时返回 <see langword="null"/>。
    /// </summary>
    private static Bitmap? LoadBitmap(string path)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            return new Bitmap(path);
        }
        catch (Exception ex) when (ex is ArgumentException or OutOfMemoryException or IOException or UnauthorizedAccessException)
        {
            // GDI+ 对"不是图片 / 已损坏"统一抛 ArgumentException（文案是含糊的"参数无效"）
            return null;
        }
    }

    /// <summary>
    /// 从 Base64 加载位图；数据非法时返回 <see langword="null"/>。
    /// </summary>
    private static Bitmap? LoadBitmapFromBase64(string base64)
    {
        try
        {
            return BarcodeImageCodec.FromBase64(base64);
        }
        catch (Exception ex) when (ex is FormatException or ArgumentException or OutOfMemoryException)
        {
            return null;
        }
    }
}
