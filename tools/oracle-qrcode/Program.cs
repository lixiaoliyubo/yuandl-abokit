/*
 * QrCode 加密/解密（QRCodePage）：参考预言机
 * ----------------------------------------------------------------------------
 * 基准 = 旧实现本人：
 *   · tools/oracle-qrcode/legacyext/  原样编译 `BarcodeHelper.cs` / `ImageHelper.cs`
 *   · 本工程原样编译 `BarCodeModel.cs` / `BarCodeModelConverter.cs` / `NumberValidationRule.cs`
 *     / `BarCode_Info.cs` / `DateEntityTkey.cs` / `CodeTypeEnum.cs`
 *
 * 用法（三个参数）：
 *   QrCodeOracle <fixtures.json> <reference.json> <workDir>
 *
 * 产出（写 reference.json，UTF-8 无 BOM）：
 *   formats              —— MultiFormatWriter.SupportedWriters 去掉 QR_CODE 后的名字序列（下拉框权威顺序）
 *   errorLevelNames      —— 四个 ErrorCorrectionLevel 的 ToString
 *   colorToString        —— System.Windows.Media.Color.ToString() 与 System.Drawing.Color.ToString()
 *   vmDefaults           —— 三个 BarCodeModel 的默认值（前端默认值以此为准）
 *   entityShape          —— BarCode_Info 的「公开属性 / 公开字段」（证明 BarcodeType 是字段、不是属性）
 *   encode[]             —— GenerateQRCode 出图的 base64 长度 / SHA256 / 像素尺寸（逐字节判据）
 *   decode[]             —— ParseBarCode 的命中情况（含"图里没有码"返回 null、文件不存在抛异常）
 *   toInfo[]             —— BarCode_Info → BarCodeModel → BarCode_Info 往返（转换器逐字段）
 *   numberValidation[]   —— NumberValidationRule 的判定与错误文案
 *   saveProbe[]          —— ImageHelper.SaveImageToFile 的编码器选择怪癖（.png→PNG，其余→JPEG）
 */

using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Yuandl.Entity.Enums;
using Yuandl.Entity.Models;
using Yuandl.Extensions;
using Yuandl.Extensions.Helpers;
using Yuandl.ToolsApp.Converters;
using Yuandl.ToolsApp.Models;
using Yuandl.ToolsApp.Validation;
using ZXing;
using ZXing.QrCode.Internal;

if (args.Length < 3)
{
    Console.Error.WriteLine("用法: QrCodeOracle <fixtures.json> <reference.json> <workDir>");
    return 2;
}

string fixturesPath = args[0];
string referencePath = args[1];
string workDir = args[2];

Directory.CreateDirectory(workDir);

Fixtures fx = JsonSerializer.Deserialize<Fixtures>(
    File.ReadAllText(fixturesPath, Encoding.UTF8),
    new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;

Dictionary<string, ColorDef> colorMap = fx.Colors.ToDictionary(c => c.Name, StringComparer.Ordinal);

Dictionary<string, string> encodeFiles = new();   // fixture name -> 产出 PNG 的磁盘路径
string firstNonEmptyEncode = null;

// ---------------------------------------------------------------- 编码（生成）

List<object> encodes = new();
foreach (EncodeCase c in fx.Encodes)
{
    BarcodeFormat format;
    try
    {
        format = (BarcodeFormat)Enum.Parse(typeof(BarcodeFormat), c.Format);
    }
    catch (Exception ex)
    {
        encodes.Add(new { name = c.Name, ok = false, error = Desc(ex) });
        continue;
    }

    System.Drawing.Color fg = ToDrawingColor(colorMap[c.Foreground]);
    System.Drawing.Color bg = ToDrawingColor(colorMap[c.Background]);
    ErrorCorrectionLevel level = c.ErrorLevel == null ? null : FromStringStrict(c.ErrorLevel);

    string logoPath = "";
    if (c.Logo)
    {
        // 落在 fixtures 目录里（而不是临时 workDir）—— 它是**两侧共用的固定夹具**，
        // 新宿主做同样的 Logo 出图时必须拿同一份像素，所以它会被提交进仓库。
        logoPath = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(fixturesPath)), "qrcode-logo.png");
        EnsureLogo(logoPath);
    }

    string base64;
    try
    {
        base64 = BarcodeHelper.GenerateQRCode(
            c.Content ?? "", format, fg, bg, c.Width, c.Height, c.Margin, level, logoPath);
    }
    catch (Exception ex)
    {
        encodes.Add(new { name = c.Name, ok = false, error = Desc(ex) });
        continue;
    }

    if (string.IsNullOrEmpty(base64))
    {
        encodes.Add(new { name = c.Name, ok = true, empty = true });
        continue;
    }

    byte[] png = Convert.FromBase64String(base64);
    string file = Path.Combine(workDir, c.Name + ".png");
    File.WriteAllBytes(file, png);
    encodeFiles[c.Name] = file;
    if (firstNonEmptyEncode == null) firstNonEmptyEncode = c.Name;

    int w, h;
    using (MemoryStream ms = new(png))
    using (Bitmap bmp = new(ms))
    {
        w = bmp.Width;
        h = bmp.Height;
    }

    encodes.Add(new
    {
        name = c.Name,
        ok = true,
        empty = false,
        base64Len = base64.Length,
        sha256 = Sha256(png),
        pngWidth = w,
        pngHeight = h,
    });
}

// ---------------------------------------------------------------- 解码（识别）

List<object> decodes = new();
foreach (DecodeCase c in fx.Decodes)
{
    string path;
    if (!string.IsNullOrEmpty(c.FromEncode))
    {
        if (!encodeFiles.TryGetValue(c.FromEncode, out path))
        {
            decodes.Add(new { name = c.Name, ok = false, error = "前置 encode 未产出图片：" + c.FromEncode });
            continue;
        }
    }
    else if (c.Kind == "solid")
    {
        path = Path.Combine(workDir, c.Name + ".png");
        using Bitmap solid = new(c.Width, c.Height, PixelFormat.Format32bppArgb);
        using (Graphics gfx = Graphics.FromImage(solid))
        {
            gfx.Clear(System.Drawing.Color.FromArgb(c.Argb[0], c.Argb[1], c.Argb[2], c.Argb[3]));
        }
        solid.Save(path, ImageFormat.Png);
    }
    else
    {
        // 复刻 `new Bitmap(AzModel.PicUrl)` 对不存在路径的行为
        path = Path.Combine(workDir, "definitely-missing-file.png");
        if (File.Exists(path)) File.Delete(path);
    }

    Bitmap bitmap;
    try
    {
        bitmap = new Bitmap(path);
    }
    catch (Exception ex)
    {
        decodes.Add(new { name = c.Name, ok = false, error = Desc(ex) });
        continue;
    }

    using (bitmap)
    {
        // 旧实现先算 `AzModel.ImgSource = ImageHelper.BitmapToBase64(bitmap)`，再 `ParseBarCode`
        string imgBase64 = ImageHelper.BitmapToBase64(bitmap);
        Result result;
        try
        {
            result = BarcodeHelper.ParseBarCode(bitmap);
        }
        catch (Exception ex)
        {
            decodes.Add(new
            {
                name = c.Name,
                ok = false,
                imgSourceLen = imgBase64.Length,
                imgSourceSha256 = Sha256(Convert.FromBase64String(imgBase64)),
                error = Desc(ex),
            });
            continue;
        }

        decodes.Add(new
        {
            name = c.Name,
            ok = true,
            imgSourceLen = imgBase64.Length,
            imgSourceSha256 = Sha256(Convert.FromBase64String(imgBase64)),
            // 旧实现直接 `result.BarcodeFormat` / `result.Text` —— result 为 null 时是 NRE
            found = result != null,
            format = result?.BarcodeFormat.ToString(),
            text = result?.Text,
        });
    }
}

// ---------------------------------------------------------------- 转换器往返

List<object> toInfos = new();
foreach (RowCase c in fx.ToInfos)
{
    BarCode_Info row = new()
    {
        Id = c.Id,
        Content = c.Content ?? "",
        PicUrl = c.PicUrl ?? "",
        CodeType = (CodeTypeEnum)c.CodeType,
        Width = c.Width,
        Height = c.Height,
        Margin = c.Margin,
        Foreground = c.Foreground,
        Background = c.Background,
        ErrorLevel = c.ErrorLevel,
        LogoSource = c.LogoSource,
        ImgSource = c.ImgSource ?? "",
    };
    row.BarcodeType = c.BarcodeType;   // ⚠️ 是 public **字段**，SqlSugar 不映射（见 entityShape）

    try
    {
        BarCodeModel model = row.ToBarCodeModel();
        BarCode_Info back = model.ToBarCodeInfo();
        toInfos.Add(new
        {
            name = c.Name,
            ok = true,
            model = new
            {
                id = model.Id,
                content = model.Content,
                picUrl = model.PicUrl,
                codeType = (int)model.CodeType,
                width = model.Width,
                height = model.Height,
                margin = model.Margin,
                foreground = model.Foreground.ToString(),
                background = model.Background.ToString(),
                errorLevel = model.ErrorLevel == null ? null : model.ErrorLevel.ToString(),
                logoSource = model.LogoSource,
                imgSource = model.ImgSource,
                barcodeType = model.BarcodeType.ToString(),
            },
            back = new
            {
                id = back.Id,
                content = back.Content,
                picUrl = back.PicUrl,
                codeType = (int)back.CodeType,
                width = back.Width,
                height = back.Height,
                margin = back.Margin,
                foreground = back.Foreground,
                background = back.Background,
                errorLevel = back.ErrorLevel,
                logoSource = back.LogoSource,
                imgSource = back.ImgSource,
                barcodeTypeField = back.BarcodeType,
            },
        });
    }
    catch (Exception ex)
    {
        toInfos.Add(new { name = c.Name, ok = false, error = Desc(ex) });
    }
}

// ---------------------------------------------------------------- 数字校验规则

List<object> numberValidation = new();
foreach (string input in fx.NumberValidation)
{
    // 旧版 XAML 绑定的是 TextBox.Text，按下标传入的始终是 string
    ValidationResult vr = new NumberValidationRule().Validate(input, CultureInfo.InvariantCulture);
    numberValidation.Add(new
    {
        input,
        valid = vr.IsValid,
        error = vr.IsValid ? "" : vr.ErrorContent?.ToString(),
    });
}

// ---------------------------------------------------------------- 保存文件的编码器怪癖

List<object> saveProbe = new();
if (firstNonEmptyEncode != null)
{
    string probeBase64 = Convert.ToBase64String(File.ReadAllBytes(encodeFiles[firstNonEmptyEncode]));

    foreach (string ext in new[] { ".png", ".bmp", ".jpg", ".jpeg", ".tiff", ".gif", "" })
    {
        string outPath = Path.Combine(workDir, "saveprobe" + ext);
        if (File.Exists(outPath)) File.Delete(outPath);
        try
        {
            // 与旧 `OnSaveImage` 完全同一条链：Base64ToBitmapSource → SaveImageToFile
            ImageHelper.SaveImageToFile(ImageHelper.Base64ToBitmapSource(probeBase64), outPath);
            byte[] bytes = File.ReadAllBytes(outPath);
            saveProbe.Add(new
            {
                ext,
                ok = true,
                length = bytes.Length,
                magic = Convert.ToHexString(bytes, 0, Math.Min(8, bytes.Length)).ToLowerInvariant(),
            });
        }
        catch (Exception ex)
        {
            saveProbe.Add(new { ext, ok = false, error = Desc(ex) });
        }
    }
}

// ---------------------------------------------------------------- 静态事实

string[] formats = MultiFormatWriter.SupportedWriters
    .Where(f => f != BarcodeFormat.QR_CODE)
    .Select(f => f.ToString())
    .ToArray();

object[] errorLevelNames =
{
    new { key = "M", text = ErrorCorrectionLevel.M.ToString() },
    new { key = "L", text = ErrorCorrectionLevel.L.ToString() },
    new { key = "H", text = ErrorCorrectionLevel.H.ToString() },
    new { key = "Q", text = ErrorCorrectionLevel.Q.ToString() },
};

List<object> colorToString = new();
foreach (ColorDef c in fx.Colors)
{
    System.Windows.Media.Color wpf = System.Windows.Media.Color.FromArgb(
        (byte)c.A, (byte)c.R, (byte)c.G, (byte)c.B);
    colorToString.Add(new
    {
        name = c.Name,
        argb = new[] { c.A, c.R, c.G, c.B },
        wpfToString = wpf.ToString(),
        drawingToString = ToDrawingColor(c).ToString(),
    });
}

object vmDefaults = new
{
    plain = DumpModel(new BarCodeModel()),
    bar = DumpModel(new BarCodeModel { CodeType = CodeTypeEnum.BarCode, Width = 300, Height = 100, Margin = 2, BarcodeType = BarcodeFormat.CODE_128 }),
    qr = DumpModel(new BarCodeModel { CodeType = CodeTypeEnum.QrCode, Width = 300, Height = 300, Margin = 2, BarcodeType = BarcodeFormat.QR_CODE, ErrorLevel = ErrorCorrectionLevel.H }),
    az = DumpModel(new BarCodeModel { CodeType = CodeTypeEnum.None, Width = 300, Height = 300, Margin = 2 }),
};

object entityShape = new
{
    // ⚠️ 关键事实：`BarcodeType` **不在**属性清单里（它是 public 字段），
    // 而它也不在远程库 DDL 里 —— 说明 SqlSugar 只映射属性，该字段从未落库。
    properties = typeof(BarCode_Info).GetProperties()
        .OrderBy(p => p.Name, StringComparer.Ordinal).Select(p => p.Name).ToArray(),
    publicFields = typeof(BarCode_Info).GetFields()
        .Where(f => f.IsPublic && !f.IsStatic)
        .OrderBy(f => f.Name, StringComparer.Ordinal).Select(f => f.Name).ToArray(),
};

object reference = new
{
    generator = "tools/oracle-qrcode",
    note = "基准 = 旧实现本人（旧 .cs 原样 Compile Include）。由 tools/fixtures/build-qrcode-reference.mjs 生成。",
    fixtures = Path.GetFileName(fixturesPath),
    formats,
    errorLevelNames,
    colorToString,
    vmDefaults,
    entityShape,
    encode = encodes,
    decode = decodes,
    toInfo = toInfos,
    numberValidation,
    saveProbe,
};

JsonSerializerOptions writeOptions = new()
{
    WriteIndented = true,
    Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    DefaultIgnoreCondition = JsonIgnoreCondition.Never,
};
File.WriteAllText(referencePath, JsonSerializer.Serialize(reference, writeOptions), new UTF8Encoding(false));

Console.WriteLine(
    $"OK  encode={encodes.Count} decode={decodes.Count} toInfo={toInfos.Count} " +
    $"numberValidation={numberValidation.Count} saveProbe={saveProbe.Count} -> {referencePath}");
return 0;

// ---------------------------------------------------------------- 辅助

static string Desc(Exception ex) => ex.GetType().Name + ": " + ex.Message;

static object DumpModel(BarCodeModel m) => new
{
    id = m.Id,
    content = m.Content,
    picUrl = m.PicUrl,
    codeType = (int)m.CodeType,
    width = m.Width,
    height = m.Height,
    margin = m.Margin,
    foreground = m.Foreground.ToString(),
    background = m.Background.ToString(),
    errorLevel = m.ErrorLevel == null ? null : m.ErrorLevel.ToString(),
    logoSource = m.LogoSource,
    imgSource = m.ImgSource,
    barcodeType = m.BarcodeType.ToString(),
};

// 注意：本工程有 `global using Color = System.Windows.Media.Color;`（复刻旧 Usings.cs），
// 所以这里 `System.Drawing.Color` 必须全程写全名 —— 否则裸 `Color` 会解析成 WPF 的那个。
static System.Drawing.Color ToDrawingColor(ColorDef c) => System.Drawing.Color.FromArgb(c.A, c.R, c.G, c.B);

static ErrorCorrectionLevel FromStringStrict(string level) => level.ToUpperInvariant() switch
{
    "L" => ErrorCorrectionLevel.L,
    "M" => ErrorCorrectionLevel.M,
    "Q" => ErrorCorrectionLevel.Q,
    "H" => ErrorCorrectionLevel.H,
    _ => null,
};

static string Sha256(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

/// <summary>生成固定的 Logo 夹具（64×64，品红底 + 白色两条对角线），两侧共用同一份像素。</summary>
static void EnsureLogo(string path)
{
    if (File.Exists(path)) return;
    using Bitmap bmp = new(64, 64, PixelFormat.Format32bppArgb);
    using (Graphics g = Graphics.FromImage(bmp))
    {
        g.Clear(System.Drawing.Color.FromArgb(255, 200, 0, 200));
        using Pen pen = new(System.Drawing.Color.White, 6f);
        g.DrawLine(pen, 6, 6, 58, 58);
        g.DrawLine(pen, 58, 6, 6, 58);
    }
    bmp.Save(path, ImageFormat.Png);
}

internal sealed class Fixtures
{
    public ColorDef[] Colors { get; set; } = Array.Empty<ColorDef>();
    public EncodeCase[] Encodes { get; set; } = Array.Empty<EncodeCase>();
    public DecodeCase[] Decodes { get; set; } = Array.Empty<DecodeCase>();
    public RowCase[] ToInfos { get; set; } = Array.Empty<RowCase>();
    public string[] NumberValidation { get; set; } = Array.Empty<string>();
}

internal sealed class ColorDef
{
    public string Name { get; set; }
    public int A { get; set; }
    public int R { get; set; }
    public int G { get; set; }
    public int B { get; set; }
}

internal sealed class EncodeCase
{
    public string Name { get; set; }
    public string Content { get; set; }
    public string Format { get; set; }
    public string Foreground { get; set; }
    public string Background { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public int Margin { get; set; }
    public string ErrorLevel { get; set; }
    public bool Logo { get; set; }
}

internal sealed class DecodeCase
{
    public string Name { get; set; }
    public string FromEncode { get; set; }
    public string Kind { get; set; }
    public int[] Argb { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
}

internal sealed class RowCase
{
    public string Name { get; set; }
    public int Id { get; set; }
    public int CodeType { get; set; }
    public string Content { get; set; }
    public string PicUrl { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public int Margin { get; set; }
    public string Foreground { get; set; }
    public string Background { get; set; }
    public string ErrorLevel { get; set; }
    public string LogoSource { get; set; }
    public string ImgSource { get; set; }
    public string BarcodeType { get; set; }
}
