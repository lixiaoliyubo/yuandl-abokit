// 取色工具（ColorPickerPage）颜色格式引擎 —— 参考预言机
// ----------------------------------------------------------------------------
// 输入（stdin，UTF-8 JSON）：
//   { "colors":     [ {"a":254,"r":254,"g":254,"b":1}, ... ],
//     "hexInputs":  ["#abc", ...],
//     "exportAll":  true, "exportLimit": 12 }
//
// 输出（stdout，UTF-8 JSON）：见文件末尾 `result`。
//
// ## 为什么同时产出「原样」与「修正」两份
//
// 基准挖出三个格式行在旧版里**永远是空串**：NCOL / DECIMAL / HEX INT。
// 根因是 `SetupAvailableColorRepresentations` 把 `FormatName.ToUpperInvariant()` 当作
// `GetDefaultFormat` 的入参，而该方法的 switch case 写的是驼峰 "NCol"/"Decimal"/"HEX Int"
// → 落到 default 返回空串（本预言机的 `defaultFormats["UPPER:*"]` 就是这条证据）。
//
// 迁移的处置是**修**（那三个 case 存在于 switch 里，说明作者本就打算让它们工作），
// 但"修"不能凭我认为该输出什么 —— 必须去问旧实现本身，只是把键的大小写改对。
// 于是本预言机对每个色跑两条路径：
//   texts / stripped          —— 原样（缺陷证据，钉住旧行为）
//   textsFixed / strippedFixed —— 大小写改正后（前端实现的比对基准）
//
// `ToTxt` 的 Decimal 空格特例（`key == "Decimal"`）同理：实际 key 是 "DECIMAL"/"colorN"，
// 条件永假。修正版把它改成大小写无关。修正版 `ToTxtFixed` 先**用原字典跑一遍并断言
// 与旧 `ToTxt` 逐字节相同**（自校验），确保"我改的只有那一处"，再用于修正后的字典。
//
// 逐字节基准，不掺任何"我认为应该"的判断。

using System.Collections;
using System.Drawing;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Yuandl.Extensions.Helpers;
using Yuandl.Extensions.Models;

Console.OutputEncoding = Encoding.UTF8;
Console.InputEncoding = Encoding.UTF8;

string inputJson = Console.In.ReadToEnd();
using JsonDocument doc = JsonDocument.Parse(inputJson);
JsonElement root = doc.RootElement;

// ---- 0) 规范名（驼峰）与标签（旧实现的 ToUpperInvariant）--------------------
string[] canonicalNames =
{
    "HEX", "RGB", "HSL", "HSV", "CMYK", "HSB", "HSI",
    "HWB", "NCol", "CIELAB", "CIEXYZ", "VEC4", "Decimal", "HEX Int",
};

static string Upper(string s) => s.ToUpperInvariant();

// ---- 1) 两条路径的 ColorFormatModel 集合 -----------------------------------
// 原样：FormatName = ToUpperInvariant()，FormatString = GetDefaultFormat(大写)   ← 缺陷所在
// 修正：FormatName 仍是 ToUpperInvariant()（标签保持与旧一致），
//       FormatString = GetDefaultFormat(规范名)                                ← 只改查表键
var shipped = new List<ColorFormatModel>();
var fixedFormats = new List<ColorFormatModel>();
for (int i = 0; i < canonicalNames.Length; i++)
{
    string upper = Upper(canonicalNames[i]);
    shipped.Add(new ColorFormatModel
    {
        FormatName = upper,
        FormatString = ColorFormatHelper.GetDefaultFormat(upper),
        Convert = null,
    });
    fixedFormats.Add(new ColorFormatModel
    {
        FormatName = upper,
        FormatString = ColorFormatHelper.GetDefaultFormat(canonicalNames[i]),
        Convert = null,
    });
}

// `_allColorRepresentations`（其 Convert 是死路径，见下），只为完整性复刻一遍。
var allRepresentations = new List<ColorFormatModel>();
foreach (string name in canonicalNames)
{
    string captured = name;
    allRepresentations.Add(new ColorFormatModel
    {
        FormatName = captured,
        Convert = (color) => ColorRepresentationHelper.GetStringRepresentationFromMediaColor(color, captured),
    });
}

var colors = new List<System.Windows.Media.Color>();
foreach (JsonElement c in root.GetProperty("colors").EnumerateArray())
{
    colors.Add(System.Windows.Media.Color.FromArgb(
        (byte)c.GetProperty("a").GetInt32(),
        (byte)c.GetProperty("r").GetInt32(),
        (byte)c.GetProperty("g").GetInt32(),
        (byte)c.GetProperty("b").GetInt32()));
}

// 旧导出里那段 "剥掉格式名" 的处理（沿用 label，不改成规范名 —— 保持原策略）
static List<string> Strip(List<ColorFormatModel> models, System.Windows.Media.Color mcolor)
{
    var result = new List<string>();
    foreach (ColorFormatModel m in models)
    {
        string raw = m.GetColorText(mcolor);
        if (m.FormatName == "HEX")
        {
            raw = "#" + raw;
        }

        result.Add(raw.Replace(
            m.FormatName.ToLower(CultureInfo.InvariantCulture), string.Empty, StringComparison.InvariantCultureIgnoreCase));
    }

    return result;
}

// ---- 2) 每种颜色的 14 个格式文本 -------------------------------------------
// 输出用**位置数组**：873 个颜色 × 14 格式，键名重复会白占体积。
// 原样文本只留前 `SHIPPED_SAMPLE` 个色做"缺陷存在过"的证据，全量只留修正版。
const int ShippedSample = 40;

var formatsOut = new List<object>();
var shippedSample = new List<object>();
foreach (System.Windows.Media.Color mcolor in colors)
{
    var drawing = System.Drawing.Color.FromArgb(mcolor.A, mcolor.R, mcolor.G, mcolor.B);

    // 预览 HUD 那条路径：ColorRepresentationHelper.GetStringRepresentation(drawing,"HEX",GetDefaultFormat("HEX"))
    string hudHex = ColorRepresentationHelper.GetStringRepresentation(
        drawing, Upper("HEX"), ColorFormatHelper.GetDefaultFormat(Upper("HEX")));

    // 颜色名（HUD 第二行 / NCol 的 %Na 替换）
    string colorNameZh = ColorRepresentationHelper.GetColorNameFromColorIdentifier(
        ColorNameHelper.GetColorNameIdentifier(drawing));

    // 注意：`_allColorRepresentations` 里那批 Convert 是**死路径** —— XAML 绑的是
    // `ColorRepresentations`（`SetupAvailableColorRepresentations` 重建、Convert 显式置 null，
    // ColorPickerPage.xaml:158），导出也传 `ColorRepresentations`（VM:232）。
    // 故这里只取真实生效的那条，不取 Convert 路径。

    // [a, r, g, b, hudHex, colorNameZh, textsFixed[14]]
    formatsOut.Add(new object[]
    {
        mcolor.A, mcolor.R, mcolor.G, mcolor.B, hudHex, colorNameZh,
        fixedFormats.Select(m => m.GetColorText(mcolor)).ToList(),
    });

    if (shippedSample.Count < ShippedSample)
    {
        // [a, r, g, b, texts[14], stripped[14]]
        shippedSample.Add(new object[]
        {
            mcolor.A, mcolor.R, mcolor.G, mcolor.B,
            shipped.Select(m => m.GetColorText(mcolor)).ToList(),
            Strip(shipped, mcolor),
        });
    }
}

// 哪些格式在**全部**颜色上都是空串（旧版的缺陷面）—— 由预言机算出来，不靠人记。
var shippedEmptyAll = new List<int>();
for (int i = 0; i < canonicalNames.Length; i++)
{
    bool allEmpty = colors.Count > 0 && colors.All(c => shipped[i].GetColorText(c).Length == 0);
    if (allEmpty)
    {
        shippedEmptyAll.Add(i);
    }
}

// ---- 3) HEX 输入框：FormatHexColorString + ColorConverter.ConvertFromString + ColorHelper.ColorToHex
var hexOut = new List<object>();
if (root.TryGetProperty("hexInputs", out JsonElement hexInputs))
{
    foreach (JsonElement h in hexInputs.EnumerateArray())
    {
        string input = h.GetString() ?? string.Empty;
        string formatted = Yuandl.ThemeUI.Helpers.ColorHelper.FormatHexColorString(input);

        string parsed = null;
        try
        {
            var converter = new System.Drawing.ColorConverter();
            object converted = converter.ConvertFromString(formatted);
            if (converted is System.Drawing.Color cc)
            {
                parsed = $"#{cc.A:X2}{cc.R:X2}{cc.G:X2}{cc.B:X2}";
            }
        }
        catch (Exception ex)
        {
            parsed = "EX:" + ex.GetType().Name;
        }

        // 固定探针色，只为暴露 ColorToHex 的两种重载差异（保留 # / 不保留、大小写）
        System.Windows.Media.Color probe = System.Windows.Media.Color.FromArgb(255, 170, 187, 204);
        hexOut.Add(new
        {
            input,
            formatted,
            parsed,
            colorToHexKeep = Yuandl.ThemeUI.Helpers.ColorHelper.ColorToHex(probe, input),
            colorToHex = Yuandl.ThemeUI.Helpers.ColorHelper.ColorToHex(probe),
        });
    }
}

// ---- 4) 导出：原样版 + 修正版 ----------------------------------------------
// 修正版只改两处：
//   (a) 格式串按规范名查（→ NCOL/DECIMAL/HEX INT 有值）
//   (b) `ToTxt` 的 Decimal 空格特例改成大小写无关
// `CIEXYZXYZ(...)` 那个名字重复**照留**（属于"剥前缀"策略本身的缺陷，不在本次修复范围）。
static string ToTxtFixed(Dictionary<string, Dictionary<string, string>> source, char separator)
{
    var res = string.Empty;
    foreach (var (key, val) in source)
    {
        res += $"{key}{separator}";
        res = val.Aggregate(res, (current, pair) =>
        {
            var (p, v) = pair;

            // 旧实现： if (key == "Decimal") —— key 实际是 "DECIMAL" 或 "colorN"，永假。
            // 修正为大小写无关比较（原注释写明这是为了避免 Decimal 数值与 colorN 粘连）。
            if (string.Equals(key, "Decimal", StringComparison.OrdinalIgnoreCase))
            {
                v = " " + v;
            }

            return current + $"{p}{v}{separator}";
        });
        res = res.TrimEnd(separator) + System.Environment.NewLine;
    }

    return res;
}

object exportOut = null;
var selfCheck = new List<object>();
if (root.TryGetProperty("exportAll", out JsonElement exportFlag) && exportFlag.GetBoolean())
{
    int limit = root.TryGetProperty("exportLimit", out JsonElement lim) ? lim.GetInt32() : 12;
    var shippedList = new ArrayList();
    var fixedList = new ArrayList();
    var exportedColors = new List<System.Windows.Media.Color>();
    foreach (System.Windows.Media.Color c in colors.Take(limit))
    {
        shippedList.Add(c);
        fixedList.Add(c);
        exportedColors.Add(c);
    }

    var shippedByColor = SerializationHelper.ConvertToDesiredColorFormats(shippedList, shipped, GroupExportedColorsBy.Color);
    var shippedByFormat = SerializationHelper.ConvertToDesiredColorFormats(shippedList, shipped, GroupExportedColorsBy.Format);
    var fixedByColor = SerializationHelper.ConvertToDesiredColorFormats(fixedList, fixedFormats, GroupExportedColorsBy.Color);
    var fixedByFormat = SerializationHelper.ConvertToDesiredColorFormats(fixedList, fixedFormats, GroupExportedColorsBy.Format);

    // 自校验：修正版 ToTxt 与旧 ToTxt 的差异必须**仅限 Decimal 那一行**，且差异只是插入的空格。
    // 逐条断言（不是"看起来一样"）：
    //   (a) 行数相同、行序相同
    //   (b) 除 Decimal 行外逐行逐字节相同
    //   (c) Decimal 行：把新行里所有空格删掉，必须与旧行逐字节相同
    // 这样才敢说"我改的只有 Decimal 那一处"。
    static object CheckToTxt(string name, string oldText, string newText)
    {
        string nl = System.Environment.NewLine;
        string[] oldLines = oldText.Split(nl);
        string[] newLines = newText.Split(nl);

        bool sameLineCount = oldLines.Length == newLines.Length;
        var differingLines = new List<int>();
        bool onlyDecimalDiffers = true;
        bool decimalOnlySpaces = true;

        if (sameLineCount)
        {
            for (int i = 0; i < oldLines.Length; i++)
            {
                if (oldLines[i] == newLines[i])
                {
                    continue;
                }

                differingLines.Add(i);

                // 该行的 key 必须是 Decimal（大小写无关）
                bool isDecimalKey = oldLines[i].StartsWith("Decimal", StringComparison.OrdinalIgnoreCase)
                                    || newLines[i].StartsWith("Decimal", StringComparison.OrdinalIgnoreCase);
                if (!isDecimalKey)
                {
                    onlyDecimalDiffers = false;
                }

                if (oldLines[i].Replace(" ", string.Empty) != newLines[i].Replace(" ", string.Empty))
                {
                    decimalOnlySpaces = false;
                }
            }
        }

        return new
        {
            name,
            sameLineCount,
            differingLines = differingLines.ToArray(),
            onlyDecimalDiffers,
            decimalOnlySpaces,
            ok = sameLineCount && onlyDecimalDiffers && decimalOnlySpaces,
        };
    }

    selfCheck.Add(CheckToTxt("txtByColor", shippedByColor.ToTxt(';'), ToTxtFixed(shippedByColor, ';')));
    selfCheck.Add(CheckToTxt("txtByFormat", shippedByFormat.ToTxt(';'), ToTxtFixed(shippedByFormat, ';')));

    exportOut = new
    {
        limit,
        colors = exportedColors.Select(c => new[] { (int)c.A, (int)c.R, (int)c.G, (int)c.B }).ToArray(),
        txtByColor = shippedByColor.ToTxt(';'),
        txtByFormat = shippedByFormat.ToTxt(';'),
        jsonByColor = shippedByColor.ToJson(indented: false),
        jsonByColorIndent = shippedByColor.ToJson(),
        jsonByFormat = shippedByFormat.ToJson(indented: false),
        keyOrderByColor = shippedByColor.Keys.ToArray(),
        keyOrderByFormat = shippedByFormat.Keys.ToArray(),
        innerKeyOrderByColor = shippedByColor.Count > 0 ? shippedByColor.First().Value.Keys.ToArray() : Array.Empty<string>(),
        innerKeyOrderByFormat = shippedByFormat.Count > 0 ? shippedByFormat.First().Value.Keys.ToArray() : Array.Empty<string>(),

        // 修正版
        txtByColorFixed = ToTxtFixed(fixedByColor, ';'),
        txtByFormatFixed = ToTxtFixed(fixedByFormat, ';'),
        jsonByColorFixed = fixedByColor.ToJson(indented: false),
        jsonByColorIndentFixed = fixedByColor.ToJson(),
        jsonByFormatFixed = fixedByFormat.ToJson(indented: false),
    };
}

// ---- 5) 默认格式串：同时探大小写敏感性 -------------------------------------
var defaultFormats = new Dictionary<string, string>();
foreach (string name in canonicalNames)
{
    defaultFormats[name] = ColorFormatHelper.GetDefaultFormat(name);
    defaultFormats["UPPER:" + Upper(name)] = ColorFormatHelper.GetDefaultFormat(Upper(name));
}

defaultFormats["__unknown__"] = ColorFormatHelper.GetDefaultFormat("NoSuchFormat");

// ---- 6) 自定义格式串：把 `%XX` 引擎的边界全扫一遍 ---------------------------
// 14 个默认格式只用到一部分 paramFormat（'x'/'X'/'b'/'f'/'p'/'i'）。
// 引擎本身还支持 'h'/'H'（16 进制一位）、'F'（无前导零浮点）、's'，以及
// "%Na"（颜色名）和各类畸形串（孤立 '%'、未知 paramType、超短串）。
// 这些分支要么将来会被用到，要么正是 Substring/IndexOf 逻辑最容易写错的地方，
// 所以一次性留基准 —— 成本很低，价值是"引擎整体可信"而不是"只有默认串可信"。
string[] customFormats =
{
    "%Re", "%Reh", "%ReH", "%Ref", "%ReF", "%Rex", "%ReX", "%Reb", "%Res",
    "%Re", "%Gr", "%Bl", "%Al", "%Ab", "%Ah", "%Ax", "%Af",
    "%Cy", "%Ma", "%Ye", "%Bk", "%Hu", "%Hn", "%Sb", "%Si", "%Sl", "%Va", "%Br", "%In", "%Ll",
    "%Lc", "%Wh", "%Bn", "%Ca", "%Cb", "%Xv", "%Yv", "%Zv", "%Dr", "%Dv",
    "%Na", "%Na-%Re", "%%", "%", "%R", "%Zz", "%Re ", "x%Rey", "%Re%Gr%Bl", "abc",
    "%Dv!", "#%Re%Gr%Bl", "%Hn/%Wh/%Bn",

    // 单字节各格式的**取值**探针：尾部加一个 'y' 兜住长度，
    // 否则 "%ReF" 在 R=0 时会因结果串变空而触发引擎自身的 IndexOf 越界（见下）。
    "%ReFy", "%Refy", "%Rehy", "%ReHy", "%Rexy", "%ReXy", "%Resy", "%Reby", "%Rey",
};

var customOut = new List<object>();
foreach (System.Windows.Media.Color mcolor in colors.Take(24))
{
    var drawing = System.Drawing.Color.FromArgb(mcolor.A, mcolor.R, mcolor.G, mcolor.B);
    var texts = new List<string>();
    foreach (string fs in customFormats)
    {
        // 走 ColorFormatModel.GetColorText 的真实路径（内含 ReplaceName）
        var model = new ColorFormatModel { FormatName = "CUSTOM", FormatString = fs, Convert = null };
        try
        {
            texts.Add(model.GetColorText(mcolor));
        }
        catch (Exception ex)
        {
            // 旧引擎在部分畸形串上会**直接抛**（IndexOf 的 startIndex 越界）——
            // 这是事实，如实记录成 "EX:类型名"，不要吞掉。
            texts.Add("EX:" + ex.GetType().Name);
        }
    }

    customOut.Add(new object[] { mcolor.A, mcolor.R, mcolor.G, mcolor.B, texts });
}

// ---- 7) 数值语义探针 --------------------------------------------------------
// 引擎里到处是 `Math.Round` 与 `ToString(InvariantCulture)`。这两者与 JS 的
// `Math.round` / `String()` **不是**同一回事（.NET 默认**银行家舍入**；`.##` 在 0 上返回空串）。
// 这些都是事实性问题，值得直接问出来，而不是让 TS 端靠猜 + 事后修。

// 7a) `ColorByteFormatted` 的每个分支在所有 256 个字节值上的输出。
//     尾部加哨兵 'y' 兜住长度：否则 "%ReF" 在 v=0 时结果串变空，
//     会触发引擎自身的 IndexOf 越界（旧实现的真实缺陷，见下）。
string[] singleByteFormats = { "%Reby", "%Refy", "%ReFy", "%Rehy", "%ReHy", "%Rexy", "%ReXy", "%Resy" };
var byteProbe = new List<object>();
for (int v = 0; v < 256; v++)
{
    var probeColor = System.Drawing.Color.FromArgb(255, v, 0, 0);
    var row = new List<string>();
    foreach (string fs in singleByteFormats)
    {
        string s = ColorRepresentationHelper.ReplaceName(
            ColorFormatHelper.GetStringRepresentation(probeColor, fs), probeColor);
        row.Add(s.EndsWith("y", StringComparison.Ordinal) ? s.Substring(0, s.Length - 1) : s);
    }

    byteProbe.Add(new object[] { v, row });
}

// 7b) 舍入与 ToString 语义
var numberProbe = new
{
    probeNames = singleByteFormats,

    // Math.Round(double)：默认 MidpointRounding.ToEven（银行家舍入）
    roundHalf = new[] { -2.5, -1.5, -0.5, 0.5, 1.5, 2.5, 3.5, 100.5, 359.5, 0.49999999999999994, 48.5, 99.5 }
        .Select(v => new object[] { v, Math.Round(v), Math.Round(v).ToString(CultureInfo.InvariantCulture) }).ToArray(),

    // Math.Round(double, 2)：同样是 ToEven，且先按 10^2 缩放
    round2 = new[] { 96.7985, -21.4949, 67.2049, 53.23288, -0.004, -0.005, -0.006, 0.004, 0.005, 0.006, 1.005, 2.675, -0.0001 }
        .Select(v => new object[] { v, Math.Round(v, 2), Math.Round(v, 2).ToString(CultureInfo.InvariantCulture) }).ToArray(),

    // Math.Round(v * 100, 4)（CIEXYZ 用）
    round100x4 = new[] { 76.317889, 0.00005, -0.00005, 0.00004, 95.04701, 0.000049999, 100.00001 }
        .Select(v => new object[] { v, Math.Round(v * 100, 4), Math.Round(v * 100, 4).ToString(CultureInfo.InvariantCulture) }).ToArray(),

    // double.ToString("R") / "0.##" / ".##" / 默认
    toString = new[] { 0d, 1d, 0.5d, 0.25d, 0.8d, 0.996078431372549d, 1d / 255, -0.0d, -0.004d, 130814d, 0.00392156862745098d }
        .Select(v => new object[]
        {
            v.ToString("R", CultureInfo.InvariantCulture),
            v.ToString("0.##", CultureInfo.InvariantCulture),
            v.ToString(".##", CultureInfo.InvariantCulture),
            v.ToString(CultureInfo.InvariantCulture),
        }).ToArray(),
};

// ---- 8) `System.Drawing.Color.Name`：取色后写进剪贴板的那个字符串 -------------
// 旧 `MouseColorChanged` 里 `ClipboardHelper.CopyToClipboard(e.Name)`，`e` 来自
// `Bitmap.GetPixel`。不同构造方式（FromArgb / GetPixel）`.Name` 的结论可能不同，
// 而它直接进用户剪贴板 —— 必须问，不能猜。
var nameProbe = new List<object>();
var nameProbeColors = new (int A, int R, int G, int B)[]
{
    (255, 255, 0, 0), (255, 0, 128, 0), (255, 0, 0, 255), (255, 255, 255, 255), (255, 0, 0, 0),
    (255, 255, 255, 0), (255, 0, 255, 255), (255, 255, 0, 255), (255, 192, 192, 192),
    (255, 254, 254, 1), (255, 204, 254, 204), (255, 1, 2, 3), (0, 0, 0, 0), (0, 255, 0, 0),
    (255, 170, 187, 204), (255, 128, 128, 128), (255, 255, 165, 0),
};

foreach ((int a, int r, int g, int b) in nameProbeColors)
{
    string fromArgb = System.Drawing.Color.FromArgb(a, r, g, b).Name;
    string fromArgbInt = System.Drawing.Color.FromArgb((a << 24) | (r << 16) | (g << 8) | b).Name;

    // 复刻 `MouseInfoProvider.GetPixelColor` 的产物：Bitmap.GetPixel
    // （不调 CopyFromScreen —— 预言机要能在无人值守下跑；直接按 32bppArgb 写原始字节）
    string fromPixel;
    using (var bmp = new Bitmap(1, 1, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
    {
        var data = bmp.LockBits(
            new Rectangle(0, 0, 1, 1),
            System.Drawing.Imaging.ImageLockMode.WriteOnly,
            System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        byte[] px = { (byte)b, (byte)g, (byte)r, (byte)a }; // BGRA
        System.Runtime.InteropServices.Marshal.Copy(px, 0, data.Scan0, 4);
        bmp.UnlockBits(data);

        System.Drawing.Color got = bmp.GetPixel(0, 0);
        fromPixel = got.Name;
    }

    nameProbe.Add(new object[] { a, r, g, b, fromArgb, fromArgbInt, fromPixel });
}

// ---- 9) 调色板（ColorPickerControl）：RGBFromHSV / HueSpectrum / 相近色四色块 ----
// 页面左侧那个 5 格色板里，4 个"相近色"色块点下去会**真的改选中颜色**
// （`ColorVariationButton_Click` → `SelectedColorChangedCommand`），属功能路径，
// 取整必须逐字节对齐 —— 不能"看起来差不多"。

var hsvProbe = new List<object>();
double[] hueCases = { -0.001, 0, 30, 59.9999, 60, 60.0001, 119.9999, 120, 179.9999, 180, 239.9999, 240, 299.9999, 300, 359.9999, 360, 360.0001 };
double[] satCases = { 0, 0.25, 0.5, 1 };
double[] valCases = { 0, 0.3, 0.75, 1 };

foreach (double hh in hueCases)
{
    foreach (double ss in satCases)
    {
        foreach (double vv in valCases)
        {
            var c = ColorFormatHelper.RGBFromHSV(hh, ss, vv);
            hsvProbe.Add(new object[] { hh, ss, vv, c.R, c.G, c.B });
        }
    }
}

// 9b) `HueSpectrum` —— 三条渐变滑块的 7 个色标（第 i 个取 i * 60），i * 0.16 为位置
var hueSpectrumProbe = new List<object>();
foreach (double ss in new double[] { 0, 0.5, 1 })
{
    foreach (double vv in new double[] { 0, 0.5, 1 })
    {
        var stops = ColorFormatHelper.HueSpectrum(ss, vv);
        hueSpectrumProbe.Add(new object[]
        {
            ss,
            vv,
            stops.Select(c => new object[] { c.R, c.G, c.B }).ToArray(),
        });
    }
}

// 9c) 「相近色」四色块：从真实颜色的 HSV 出发，逐行转录
//     `ColorPickerControl.SetColorVariationsForCurrentColor` 的四条式子
//     （含 `1 - V < 0.15` / `V - 0.3 < 0` 两个系数开关的边界色）。
var variationColors = new (int R, int G, int B)[]
{
    (0, 0, 0), (255, 255, 255), (255, 255, 254), (255, 0, 0), (0, 255, 0), (0, 0, 255),
    (128, 128, 128), (170, 187, 204), (254, 254, 1), (204, 254, 204), (255, 128, 0),
    (50, 50, 50), (76, 76, 76), (77, 77, 77), (216, 216, 216), (217, 217, 217),
    (10, 200, 10), (200, 10, 200), (30, 30, 200), (255, 255, 128), (128, 255, 255),
};

var variationProbe = new List<object>();
foreach ((int rr, int gg, int bb) in variationColors)
{
    var hsv = ColorFormatHelper.ConvertToHSVColor(System.Drawing.Color.FromArgb(rr, gg, bb));

    int hueCoefficient = (1 - hsv.Value) < 0.15 ? 1 : 0;
    int hueCoefficient2 = (hsv.Value - 0.3) < 0 ? 1 : 0;

    var v1 = ColorFormatHelper.RGBFromHSV(Math.Min(hsv.Hue + (hueCoefficient * 8), 360), hsv.Saturation, Math.Min(hsv.Value + 0.3, 1));
    var v2 = ColorFormatHelper.RGBFromHSV(Math.Min(hsv.Hue + (hueCoefficient * 4), 360), hsv.Saturation, Math.Min(hsv.Value + 0.15, 1));
    var v3 = ColorFormatHelper.RGBFromHSV(Math.Max(hsv.Hue - (hueCoefficient2 * 4), 0), hsv.Saturation, Math.Max(hsv.Value - 0.2, 0));
    var v4 = ColorFormatHelper.RGBFromHSV(Math.Max(hsv.Hue - (hueCoefficient2 * 8), 0), hsv.Saturation, Math.Max(hsv.Value - 0.3, 0));

    variationProbe.Add(new object[]
    {
        rr,
        gg,
        bb,
        new object[] { v1.R, v1.G, v1.B },
        new object[] { v2.R, v2.G, v2.B },
        new object[] { v3.R, v3.G, v3.B },
        new object[] { v4.R, v4.G, v4.B },
    });
}

// ---- 10) RGB 输入框的两个 .NET 语义 ----------------------------------------
// `ColorPickerControl.GetValueFromNumberBox` 走 `ParseDouble(text)` → `(byte)parsedValue`，
// 再用 `[Minimum, Maximum]` 卡一道。两个环节都不能凭直觉：
//   · `(byte)` 对 double 是**向零截断**（不是四舍五入），且越界时 unchecked 下取低 8 位
//     —— 规范上属"未定义行为"，所以必须问本运行时而不能照抄别的平台的行为；
//   · `double.TryParse(string)` 用**当前区域性**，千位分隔符与小数点都得问。
double[] byteCastCases =
{
    0, 0.4, 0.5, 0.999, 0.9999999, 1, 127.5, 128.5, 254.9, 255, 255.4, 255.9,
    256, 300, -0.0, -0.4, -1, -300, 1e9, 1e10,
    // int32 溢出边界：x64 上 `(byte)double` 似乎先 cvttsd2si 到 int32（越界得 INT_MIN）再取低 8 位，
    // 所以 2147483647 与 2147483648 的结果会截然不同。这几个点必须问运行时。
    2147483647, 2147483647.9, 2147483648, -2147483647, -2147483648, -2147483648.5, -2147483649,
    4294967301, 9007199254740992,
    double.NaN, double.PositiveInfinity, double.NegativeInfinity,
};

var byteCastProbe = byteCastCases
    .Select(v => new object[] { v.ToString("R", CultureInfo.InvariantCulture), ((byte)v).ToString(CultureInfo.InvariantCulture) })
    .ToArray();

// `GetValueFromNumberBox` 里那道 `parsedValueByte >= Minimum && <= Maximum`：
// 对 RGB 三框（Min=0 / Max=255）而言 `(byte)` 的结果**永远**落在区间内 → 该判断是死代码，
// 任何能解析的文本都会直接把码值改掉（包括宽度溢出的 "1000000000" → 0）。
// 所以「输入非法才回退上一值」这个保护只在 TryParse 失败时生效。
string[] parseDoubleCases =
{
    // 空白
    "", " ", " 5 ", "\t5\n", "5\t",
    // 符号与小数点位置
    "+5", "-5", ".5", "5.", "-.5", "--5", "1.2.3", "5..",
    ".", "-", "+", ",", " , ", " -5 ",   // 只有符号/分隔符没有数字
    // 千位分隔符：`double.TryParse(string)` 的默认样式是 Float | AllowThousands
    "1,5", "1,234,5", "1,,5", ",5", "1,", "1,000", "1 234", "5,000.25",
    // 指数（AllowExponent）
    "1e2", "1e+2", "1e-2", "1E2", "E2", "1e", "1e2.5",
    // 越界与非数字
    "abc", "5px", "２５", "0x10", "−5", "5%",
    // 特殊值：`NaNSymbol` 恒为 "NaN"（不受区域性影响），但 `PositiveInfinitySymbol`
    // 随区域性变化（zh-CN 是 "∞" 而非 "Infinity"）—— 实测见基准。
    "NaN", "nan", "NAN", "-NaN", "+NaN", "Infinity", "infinity", "∞", "-∞", "+∞",
};

var parseDoubleProbe = parseDoubleCases
    .Select(t => new object[]
    {
        t,
        double.TryParse(t, out double parsed) ? parsed.ToString("R", CultureInfo.InvariantCulture) : "null",
    })
    .ToArray();

var result = new
{
    canonicalNames,
    /**
     * formats[i] 的位置约定：[a, r, g, b, hudHex, colorNameZh, textsFixed[14]]
     * 基准用 `textsFixed`（大小写改正后）—— 这是前端要比对的那条路径。
     * 原样（缺陷）文本见 `shippedSample`，那三个空格式的索引见 `shippedEmptyFormatIndices`。
     */
    formatsLayout = new[] { "a", "r", "g", "b", "hudHex", "colorNameZh", "textsFixed" },
    shippedSampleLayout = new[] { "a", "r", "g", "b", "texts", "stripped" },
    defaultFormats,
    formats = formatsOut,
    shippedSample,
    shippedEmptyFormatIndices = shippedEmptyAll.ToArray(),
    shippedEmptyFormatNames = shippedEmptyAll.Select(i => canonicalNames[i]).ToArray(),
    hex = hexOut,
    export = exportOut,
    exportToTxtSelfCheck = selfCheck,
    customFormats,
    customFormatSamples = customOut,
    byteProbe,
    numberProbe,
    nameProbe,
    /** 位置：`[h, s, v, r, g, b]` —— `RGBFromHSV` 的分段边界与越界校验 */
    hsvProbeLayout = new[] { "h", "s", "v", "r", "g", "b" },
    hsvProbe,
    /** 位置：`[s, v, [[r,g,b] x 7]]` —— 三条渐变滑块的色标 */
    hueSpectrumProbe,
    /** 位置：`[r, g, b, [v1], [v2], [v3], [v4]]` —— 四个"相近色"色块 */
    variationProbe,
    /** 位置：`[入参文本, (byte)入参]` —— RGB 输入框的截断/越界语义 */
    byteCastProbe,
    /** 位置：`[入参文本, double.TryParse 结果或 "null"]` —— 当前区域性的解析口径 */
    parseDoubleProbe,
};

Console.Out.Write(JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = false }));
