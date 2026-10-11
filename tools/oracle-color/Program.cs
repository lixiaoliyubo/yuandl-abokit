/*
 * 颜色收藏（ColorPage）：参考预言机
 * ----------------------------------------------------------------------------
 * 枚举 System.Windows.Media.Colors 的 141 个命名颜色，对每个跑 DataColor.ToModel
 * 的转录逻辑（DataColor.ToModel 在旧 WPF 项目 Models/DataColor.cs，依赖 ObservableObject，
 * 此处转录其纯逻辑；SentenceCase 来自 StringHelper，也转录于此）。
 *
 * 输出（stdout）：JSON 数组，每项：
 *   { name, colorValue(#AARRGGBB), colorEntary(#AARRGGBB 反差色),
 *     colorName(英文分桶名), colorTitle(中文名), colorRgb("r,g,b"), identifier(TEXT_COLOR_XXX) }
 *
 * EscapeNonAscii 保证非 ASCII（中文名）不被 UTF8 fallback 替换。
 */

using System.Reflection;
using System.Windows.Media;
using Newtonsoft.Json;
using Yuandl.Extensions.Helpers;

var props = typeof(Colors)
    .GetProperties(BindingFlags.Static | BindingFlags.Public | BindingFlags.GetProperty)
    .OrderBy(p => p.Name, StringComparer.Ordinal)
    .ToList();

var results = new List<object>();
foreach (var p in props)
{
    string name = p.Name;
    var wpfColor = (System.Windows.Media.Color)p.GetValue(null);
    string hex = wpfColor.ToString();
    results.Add(ToModel(hex, name, false));
}

var settings = new JsonSerializerSettings { StringEscapeHandling = StringEscapeHandling.EscapeNonAscii };
Console.WriteLine(JsonConvert.SerializeObject(results, Formatting.None, settings));
return 0;

// —— 转录 DataColor.ToModel ——
static object ToModel(string hex, string name, bool isFollow)
{
    System.Windows.Media.Color color = (System.Windows.Media.Color)ColorConverter.ConvertFromString(hex);
    string identifier = ColorNameHelper.GetColorNameIdentifier(
        System.Drawing.Color.FromArgb(color.A, color.R, color.G, color.B));
    string colorTitle = ColorNameHelper.getName(name);
    if (string.IsNullOrEmpty(colorTitle))
    {
        colorTitle = ColorRepresentationHelper.GetColorNameFromColorIdentifier(identifier);
    }
    string colorName = SentenceCase(identifier.Replace("TEXT_COLOR_", ""));
    return new
    {
        name,
        colorValue = color.ToString(),
        colorEntary = GetMaxContrastColor(color).ToString(),
        colorName,
        colorTitle,
        colorRgb = $"{color.R},{color.G},{color.B}",
        identifier,
    };
}

static System.Windows.Media.Color GetMaxContrastColor(System.Windows.Media.Color color)
{
    byte r = (byte)(255 - color.R);
    byte g = (byte)(255 - color.G);
    byte b = (byte)(255 - color.B);
    return System.Windows.Media.Color.FromArgb(color.A, r, g, b);
}

// —— 转录 StringHelper.SentenceCase ——
static string SentenceCase(string str)
{
    char[] s = str.ToCharArray();
    bool newSentence = true;
    for (int i = 0; i < s.Length; i++)
    {
        if (s[i] is '.' or '?' or '!' or '\r')
        {
            newSentence = true;
            continue;
        }
        if (char.IsLetterOrDigit(s[i]))
        {
            if (newSentence)
            {
                s[i] = char.ToUpperInvariant(s[i]);
                newSentence = false;
            }
            else
            {
                s[i] = char.ToLowerInvariant(s[i]);
            }
        }
    }
    return new string(s);
}
