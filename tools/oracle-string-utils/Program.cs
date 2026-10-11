/*
 * 字符串工具：参考预言机（转录式）
 * ----------------------------------------------------------------------------
 * 转录自旧工程 `ViewModels/Pages/String/StringUtilitiesToolPageViewModel.cs`（958 行）。
 *
 * 输入（stdin）：JSON 数组，每项 { "name", "text", "selections": [int...] }
 * 输出（stdout）：JSON 数组，每项含 transformations / statistics / selections。
 *
 * 说明：
 * - 随机排序（Randomize）依赖 `_random.Next()`，产出不可复现 → 不产出该字段，
 *   前端与测试都把它登记为白名单（只验"行集合不变"）。
 * - 排序用 `StringComparer.CurrentCulture`，本预言机显式固定 zh-CN 以复现旧版在中国用户机器上的行为。
 * - 转录忠实度：逐行对照旧 VM，只去掉 RelayCommand / ClipboardHelper / Notification 等 UI 依赖。
 */

using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json;

CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("zh-CN");
CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("zh-CN");

string raw = ReadUtf8();
var inputs = JsonConvert.DeserializeObject<List<InputItem>>(raw) ?? new List<InputItem>();
var results = new List<object>();

foreach (var input in inputs)
{
    results.Add(Run(input));
}

// EscapeNonAscii：把 lone surrogate（emoji 被逐 char 拆出的代理项）转义成 \udXXX，
// 否则 Encoding.UTF8 会用 replacement fallback 把它们替换成 U+FFFD，丢失真实码点。
var settings = new JsonSerializerSettings { StringEscapeHandling = StringEscapeHandling.EscapeNonAscii };
WriteUtf8(JsonConvert.SerializeObject(results, Formatting.None, settings));
return 0;

static string ReadUtf8()
{
    using var stdin = Console.OpenStandardInput();
    using var ms = new MemoryStream();
    stdin.CopyTo(ms);
    return Encoding.UTF8.GetString(ms.ToArray());
}

static void WriteUtf8(string value)
{
    var bytes = Encoding.UTF8.GetBytes(value);
    using var stdout = Console.OpenStandardOutput();
    stdout.Write(bytes, 0, bytes.Length);
}

static object Run(InputItem input)
{
    string text = input.text ?? "";
    var selections = new List<object>();
    foreach (int sel in input.selections ?? new List<int>())
    {
        var (line, column) = CalculateSelectionStatistics(text, sel);
        selections.Add(new { selectionStart = sel, line, column });
    }

    return new
    {
        name = input.name,
        text,
        transformations = new
        {
            sentenceCase = SentenceCase(text),
            lowerCase = text.ToLowerInvariant(),
            upperCase = text.ToUpperInvariant(),
            titleCase = TitleCase(text),
            camelCase = CamelCase(text),
            pascalCase = PascalCase(text),
            snakeCase = SnakeConstantKebabCobolCaseConverter(text, '_', false),
            constantCase = SnakeConstantKebabCobolCaseConverter(text, '_', true),
            kebabCase = SnakeConstantKebabCobolCaseConverter(text, '-', false),
            cobolCase = SnakeConstantKebabCobolCaseConverter(text, '-', true),
            trainCase = TrainCase(text),
            alternatingCase = AlternatingCase(text),
            inverseCase = InverseCase(text),
            alphabetize = Alphabetize(text),
            reverseAlphabetize = ReverseAlphabetize(text),
            alphabetizeLast = AlphabetizeLast(text),
            reverseAlphabetizeLast = ReverseAlphabetizeLast(text),
            reverse = Reverse(text),
        },
        statistics = ComputeStatistics(text),
        selections,
    };
}

/* -------------------------------------------------------------------------- */
/* 大小写 / 命名转换（照抄 VM 的 OnXxx，`_textBackup` 即这里的 `text`）          */
/* -------------------------------------------------------------------------- */

static string SentenceCase(string text)
{
    char[] s = text.ToCharArray();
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

static string TitleCase(string text)
{
    char[] s = text.ToCharArray();
    for (int i = 0; i < s.Length; i++)
    {
        if (i == 0 || !char.IsLetterOrDigit(s[i - 1]))
        {
            s[i] = char.ToUpperInvariant(s[i]);
        }
        else
        {
            s[i] = char.ToLowerInvariant(s[i]);
        }
    }
    return new string(s);
}

static string CamelCase(string text)
{
    var sb = new StringBuilder();
    bool nextLetterOrDigitShouldBeUppercase = false;
    for (int i = 0; i < text.Length; i++)
    {
        char c = text[i];
        if (char.IsLetterOrDigit(c))
        {
            if (nextLetterOrDigitShouldBeUppercase)
            {
                sb.Append(char.ToUpperInvariant(c));
                nextLetterOrDigitShouldBeUppercase = false;
            }
            else
            {
                sb.Append(char.ToLowerInvariant(c));
            }
        }
        else
        {
            if (c == '\r')
            {
                nextLetterOrDigitShouldBeUppercase = false;
                sb.Append(c);
            }
            else
            {
                nextLetterOrDigitShouldBeUppercase = true;
            }
        }
    }
    return sb.ToString();
}

static string PascalCase(string text)
{
    var sb = new StringBuilder();
    bool nextLetterOrDigitShouldBeUppercase = true;
    for (int i = 0; i < text.Length; i++)
    {
        char c = text[i];
        if (char.IsLetterOrDigit(c))
        {
            if (nextLetterOrDigitShouldBeUppercase)
            {
                sb.Append(char.ToUpperInvariant(c));
                nextLetterOrDigitShouldBeUppercase = false;
            }
            else
            {
                sb.Append(char.ToLowerInvariant(c));
            }
        }
        else
        {
            nextLetterOrDigitShouldBeUppercase = true;
            if (c == '\r')
            {
                sb.Append(c);
            }
        }
    }
    return sb.ToString();
}

static string SnakeConstantKebabCobolCaseConverter(string text, char spaceReplacement, bool isUpperCase)
{
    var sb = new StringBuilder();
    bool nextNonLetterOrDigitShouldBeIgnored = true;
    for (int i = 0; i < text.Length; i++)
    {
        char c = text[i];
        if (char.IsLetterOrDigit(c))
        {
            nextNonLetterOrDigitShouldBeIgnored = false;
            sb.Append(isUpperCase ? char.ToUpperInvariant(c) : char.ToLowerInvariant(c));
        }
        else if (c == '\r')
        {
            nextNonLetterOrDigitShouldBeIgnored = true;
            sb.Append(c);
        }
        else if (!nextNonLetterOrDigitShouldBeIgnored)
        {
            if (i < text.Length - 1 && char.IsLetterOrDigit(text[i + 1]))
            {
                nextNonLetterOrDigitShouldBeIgnored = true;
                sb.Append(spaceReplacement);
            }
        }
    }
    return sb.ToString();
}

static string TrainCase(string text)
{
    var sb = new StringBuilder();
    bool nextNonLetterOrDigitShouldBeIgnored = true;
    for (int i = 0; i < text.Length; i++)
    {
        char c = text[i];
        if (char.IsLetterOrDigit(c))
        {
            if (nextNonLetterOrDigitShouldBeIgnored)
            {
                sb.Append(char.ToUpperInvariant(c));
            }
            else
            {
                sb.Append(char.ToLowerInvariant(c));
            }
            nextNonLetterOrDigitShouldBeIgnored = false;
        }
        else if (c == '\r')
        {
            nextNonLetterOrDigitShouldBeIgnored = true;
            sb.Append(c);
        }
        else if (!nextNonLetterOrDigitShouldBeIgnored)
        {
            if (i < text.Length - 1 && char.IsLetterOrDigit(text[i + 1]))
            {
                nextNonLetterOrDigitShouldBeIgnored = true;
                sb.Append('-');
            }
        }
    }
    return sb.ToString();
}

static string AlternatingCase(string text)
{
    char[] s = text.ToCharArray();
    bool lowerCase = true;
    for (int i = 0; i < s.Length; i++)
    {
        if (lowerCase)
        {
            s[i] = char.ToLowerInvariant(s[i]);
        }
        else
        {
            s[i] = char.ToUpperInvariant(s[i]);
        }
        lowerCase = !lowerCase;
    }
    return new string(s);
}

static string InverseCase(string text)
{
    char[] s = text.ToCharArray();
    for (int i = 0; i < s.Length; i++)
    {
        if (char.IsLower(s[i]))
        {
            s[i] = char.ToUpperInvariant(s[i]);
        }
        else
        {
            s[i] = char.ToLowerInvariant(s[i]);
        }
    }
    return new string(s);
}

/* -------------------------------------------------------------------------- */
/* 排序（照抄 VM）                                                             */
/* -------------------------------------------------------------------------- */

static string Alphabetize(string text)
{
    var lines = text.Split('\r').OrderBy(line => line, StringComparer.CurrentCulture);
    return string.Join('\r', lines);
}

static string ReverseAlphabetize(string text)
{
    var lines = text.Split('\r').OrderByDescending(line => line, StringComparer.CurrentCulture);
    return string.Join('\r', lines);
}

static string LastWord(string line)
{
    return new string(line.Reverse().TakeWhile(char.IsLetterOrDigit).Reverse().ToArray());
}

static string AlphabetizeLast(string text)
{
    var lines = text.Split('\r').ToList();
    lines.Sort((l1, l2) => string.Compare(LastWord(l1), LastWord(l2), StringComparison.CurrentCulture));
    return string.Join('\r', lines);
}

static string ReverseAlphabetizeLast(string text)
{
    var lines = text.Split('\r').ToList();
    lines.Sort((l1, l2) => string.Compare(LastWord(l1), LastWord(l2), StringComparison.CurrentCulture) * -1);
    return string.Join('\r', lines);
}

static string Reverse(string text)
{
    string[] lines = text.Split('\r');
    Array.Reverse(lines);
    return string.Join('\r', lines);
}

/* -------------------------------------------------------------------------- */
/* 统计（照抄 TreatComputationQueueAsync）                                     */
/* -------------------------------------------------------------------------- */

static object ComputeStatistics(string text)
{
    int characters = 0;
    int words = 0;
    int lines = 1;
    int sentences = 0;
    int paragraphs = 1;
    int bytes = 0;
    string wordDistribution = string.Empty;
    string characterDistribution = string.Empty;

    if (!string.IsNullOrEmpty(text))
    {
        characters = text.Length;
        bytes = Encoding.UTF8.GetByteCount(text);

        MatchCollection matches = Regex.Matches(text, @"\b[\w]*\b");
        words = matches.Count(m => m.Length > 0);

        var sb = new StringBuilder();
        var wordFrequency = matches
            .Where(m => m.Length > 0)
            .GroupBy(m => m.Value)
            .OrderByDescending(m => m.Count())
            .ThenBy(m => m.Key);
        foreach (var item in wordFrequency)
        {
            sb.AppendLine($"{item.Key}: {item.Count()}");
        }
        wordDistribution = sb.ToString();

        matches = Regex.Matches(text, @"[^\r\n]*[^ \r\n]+[^\r\n]*((\r|\n|\r\n)[^\r\n]*[^ \r\n]+[^\r\n]*)*");
        paragraphs = matches.Count(m => m.Length > 0);

        var characterFrequency = new Dictionary<char, int>();
        int sentenceBeginningPosition = 0;
        for (int i = 0; i < text.Length; i++)
        {
            char currentChar = text[i];

            if (currentChar == '\r')
            {
                lines++;
            }

            if (currentChar is '.' or '?' or '!' or '\r')
            {
                if (!IsSpanEmptyOrNotLetterAndDigit(text, sentenceBeginningPosition, i))
                {
                    sentences++;
                    sentenceBeginningPosition = i + 1;
                }
            }

            if (currentChar == '\r')
            {
                continue;
            }

            if (currentChar == ' ')
            {
                currentChar = '\u23B5'; // ⎵
            }

            if (!characterFrequency.TryAdd(currentChar, 1))
            {
                characterFrequency[currentChar]++;
            }
        }

        if (sentenceBeginningPosition < text.Length - 1
            && !IsSpanEmptyOrNotLetterAndDigit(text, sentenceBeginningPosition, text.Length))
        {
            sentences++;
        }

        sb.Clear();
        foreach (var item in characterFrequency.OrderByDescending(m => m.Value).ThenBy(m => m.Key))
        {
            sb.AppendLine($"{item.Key}: {item.Value}");
        }
        characterDistribution = sb.ToString();
    }

    return new
    {
        characters,
        words,
        lines,
        sentences,
        paragraphs,
        bytes,
        wordDistribution,
        characterDistribution,
    };
}

/* -------------------------------------------------------------------------- */
/* 选择统计（照抄 CalculateSelectionStatisticsAsync + CountLines）             */
/* -------------------------------------------------------------------------- */

static (int line, int column) CalculateSelectionStatistics(string text, int selectionStart)
{
    int column;
    int line = CountLines(text, selectionStart);
    int beginningOfLinePosition = text.LastIndexOf('\r', Math.Max(0, Math.Min(selectionStart - 1, text.Length - 1)));
    if (beginningOfLinePosition == -1)
    {
        column = selectionStart;
    }
    else
    {
        column = Math.Max(selectionStart - beginningOfLinePosition - 1, 0);
    }
    return (line, column);
}

static int CountLines(string text, int length)
{
    int lineCount = 1;
    if (string.IsNullOrEmpty(text))
    {
        return lineCount;
    }

    int index = -1;
    while (-1 != (index = text.IndexOf('\r', index + 1, length - (index + 1))))
    {
        lineCount++;
    }
    return lineCount;
}

static bool IsSpanEmptyOrNotLetterAndDigit(string text, int start, int end)
{
    if (start < 0 || end > text.Length)
    {
        throw new ArgumentOutOfRangeException();
    }

    for (int i = start; i < end; i++)
    {
        if (char.IsLetterOrDigit(text[i]))
        {
            return false;
        }
    }
    return true;
}

class InputItem
{
    public string name { get; set; }
    public string text { get; set; }
    public List<int> selections { get; set; }
}
