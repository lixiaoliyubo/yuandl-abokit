// 参考预言机：用旧工程原样的 7 个生成器跑一批 fixtures，输出基准结果。
//
// 用法：dotnet run --project Oracle.csproj -- fixtures.json outputs.json

using System.Text;
using System.Text.Json;
using Yuandl.Entity.Enums;
using Yuandl.Extensions.Helpers.ConverterEntity;

string fixturesPath = args.Length > 0 ? args[0] : "fixtures.json";
string outputPath = args.Length > 1 ? args[1] : "outputs.json";

string[] languages = ["CSharp", "Java", "Cpp", "Go", "Php", "TypeScript", "Xml"];

using JsonDocument fixtures = JsonDocument.Parse(File.ReadAllText(fixturesPath, Encoding.UTF8));

var records = new List<Dictionary<string, object>>();

foreach (JsonElement fixture in fixtures.RootElement.EnumerateArray())
{
    string name = fixture.GetProperty("name").GetString()!;
    string className = fixture.GetProperty("className").GetString()!;
    string nameSpace = fixture.GetProperty("nameSpace").GetString()!;
    string json = fixture.GetProperty("json").GetString()!;

    foreach (string language in languages)
    {
        var record = new Dictionary<string, object>
        {
            ["fixture"] = name,
            ["language"] = language,
        };

        try
        {
            // 走旧工程自己的工厂，连"按语言分发"这一步也一并验证
            IJsonConverter converter = JsonConverterFactory.GetConverter(
                Enum.Parse<TargetLanguageEnum>(language));

            using JsonDocument document = JsonDocument.Parse(json);
            string text = converter.Convert(document.RootElement, className, nameSpace);

            record["ok"] = true;
            record["output"] = text;
        }
        catch (Exception ex)
        {
            record["ok"] = false;
            record["error"] = ex.GetType().Name;
        }

        records.Add(record);
    }
}

var options = new JsonSerializerOptions
{
    Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
};

File.WriteAllText(outputPath, JsonSerializer.Serialize(records, options), new UTF8Encoding(false));

Console.WriteLine($"已写出 {records.Count} 条基准记录 → {outputPath}");
Console.WriteLine($"通过 {records.Count(r => (bool)r["ok"])} 条，报错 {records.Count(r => !(bool)r["ok"])} 条");
