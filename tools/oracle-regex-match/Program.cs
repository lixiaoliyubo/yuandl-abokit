/*
 * 正则匹配：参考预言机
 * ----------------------------------------------------------------------------
 * 两种模式（由第一个命令行参数决定，默认 tree）：
 *   tree：语法树。stdin = [{ name, pattern }] → stdout = [{ name, tree }]
 *   code：代码生成。stdin = [{ name, pattern, text, lang }] → stdout = [{ name, code }]
 *
 * 语法树解析器是 `Compile Include` 直接引用旧工程（见 Oracle.csproj），保证基准就是旧实现本人。
 * 代码生成模板转录自旧 VM `OnGenerateCode`。
 */

using System.Text;
using Newtonsoft.Json;
using Yuandl.Extensions.Helper;

var settings = new JsonSerializerSettings
{
    StringEscapeHandling = StringEscapeHandling.EscapeNonAscii,
    NullValueHandling = NullValueHandling.Ignore,
};

string mode = args.Length > 0 ? args[0] : "tree";
string raw = ReadUtf8();

if (mode == "code")
{
    var items = JsonConvert.DeserializeObject<List<CodeInput>>(raw) ?? new List<CodeInput>();
    var outputs = items.Select(GenerateCode).ToList();
    WriteUtf8(JsonConvert.SerializeObject(outputs, Formatting.None, settings));
}
else
{
    var items = JsonConvert.DeserializeObject<List<TreeInput>>(raw) ?? new List<TreeInput>();
    var outputs = items.Select(i => new
    {
        i.name,
        tree = RegexHelper.ParseRegexPattern(new Yuandl.Entity.TreeNodeData("表达式"), i.pattern ?? "", 0),
    }).ToList();
    WriteUtf8(JsonConvert.SerializeObject(outputs, Formatting.None, settings));
}
return 0;

/* -------------------------------------------------------------------------- */
/* 代码生成（转录自 RegexMatchPageViewModel.OnGenerateCode）                    */
/* -------------------------------------------------------------------------- */

static object GenerateCode(CodeInput input)
{
    string pattern = input.pattern ?? "";
    string text = input.text ?? "";
    string lang = input.lang ?? "";

    // 转录：pattern 的转义
    if (lang == "go" || lang == "java" || lang == "csharp" || lang == "vbnet")
    {
        pattern = pattern.Replace("\\", "\\\\");
    }
    else
    {
        pattern = pattern.Replace("\\\\/", "\\/");
    }

    // 转录：str 的处理（textRange.Text.ToStringRN()，照抄 ToStringRN 的行为）
    string str = ToStringRN(text);

    var regexConversions = new Dictionary<string, string>
    {
        {"js", $"var pattern = /{pattern}/,\n\tstr = '{str}';\nconsole.log(pattern.test(str));"},
        {"php", $"$str = '{str}';\n$isMatched = preg_match('/{pattern}/', $str, $matches);\nvar_dump($isMatched, $matches);"},
        {"py", $"import re\npattern = re.compile(r'{pattern}')\nstr = ''\nprint(pattern.search(str))"},
        {"java", $"import java.util.regex.Matcher;\nimport java.util.regex.Pattern;\n\npublic class RegexMatches {{\n\tpublic static void main(String args[]) {{\n\t\tString str = \"{str.Replace("\"","\"\"")}\";\n\t\tString pattern = \"{pattern}\";\n\n\t\tPattern r = Pattern.compile(pattern);\n\t\tMatcher m = r.matcher(str);\n\t\tSystem.out.println(m.matches());\n\t}}\n}}"},
        {"go", $"package main\n\nimport (\n\t\"fmt\"\n\t\"regexp\"\n)\n\nfunc main() {{\n\tstr := \"{str}\"\n\tmatched, err := regexp.MatchString(\"{pattern}\", str)\n\tfmt.Println(matched, err)\n}}"},
        {"rb", $"pattern = /{pattern}/\nstr = '{str}'\np pattern.match(str)"},
        {"csharp", $"using System;\nusing System.Text.RegularExpressions;\n\nnamespace RegexDemo{{\n    class Program{{\n        static void Main(string[] args){{\n            string str = @\"{str.Replace("\"","\"\"")}\";\n            string pattern = @\"{pattern}\";\n            Match m = Regex.Match(str, pattern);\n            Console.WriteLine(m.Value);\n        }}\n    }}\n}}"},
        {"vbnet", $"Imports System\nImports System.Text.RegularExpressions\n\nNamespace RegexDemo\n    Friend Class Program\n        Private Shared Sub Main(ByVal args As String())\n            Dim str As String = \"{str.Replace("\"","\"\"")}\"\n            Dim pattern As String = \"{pattern}\"\n            Dim m As Match = Regex.Match(str, pattern)\n            Console.WriteLine(m.Value)\n        End Sub\n    End Class\nEnd Namespace"}
    };

    return new { input.name, code = regexConversions[lang] };
}

static string ToStringRN(string obj)
{
    if (!string.IsNullOrEmpty(obj))
    {
        return obj.EndsWith("\r\n") ? obj.Substring(0, obj.Length - 4) : (obj.EndsWith("\r") ? obj.Substring(0, obj.Length - 2) : obj);
    }
    else
    {
        return "";
    }
}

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

class TreeInput
{
    public string name { get; set; }
    public string pattern { get; set; }
}

class CodeInput
{
    public string name { get; set; }
    public string pattern { get; set; }
    public string text { get; set; }
    public string lang { get; set; }
}
