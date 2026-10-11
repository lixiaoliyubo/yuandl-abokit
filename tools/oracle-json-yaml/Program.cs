// JSON ↔ YAML 参考预言机
//
// 把旧工程 `Yuandl.Extensions/Helpers/JsonYaml/` 下的 YamlHelper / JsonHelper / Core/*.cs
// **原样**编译进来（依赖 YamlDotNet 16.1.3 + Newtonsoft.Json 13.0.3，版本与旧工程一致），
// 对同一批 fixtures 跑出基准，供前端实现比对。
//
// 用法：dotnet run --project tools/oracle-json-yaml -- <fixtures.json> <outputs.json>

using System.Text;
using System.Text.Json;
using Yuandl.Entity.Enums;
using Yuandl.Extensions.Helpers.JsonYaml;

string fixturesPath = args.Length > 0 ? args[0] : "fixtures.json";
string outputPath = args.Length > 1 ? args[1] : "outputs.json";

using JsonDocument fixtures = JsonDocument.Parse(File.ReadAllText(fixturesPath, Encoding.UTF8));

var records = new List<Dictionary<string, object>>();

Dictionary<string, object> NewRecord(string name, string direction, string indent)
    => new() { ["fixture"] = name, ["direction"] = direction, ["indent"] = indent };

foreach (JsonElement fixture in fixtures.RootElement.EnumerateArray())
{
    string name = fixture.GetProperty("name").GetString()!;
    string input = fixture.GetProperty("input").GetString()!;
    string direction = fixture.TryGetProperty("direction", out JsonElement d)
        ? d.GetString()!
        : "json-to-yaml";

    foreach (int indent in new[] { 2, 4 })
    {
        var record = NewRecord(name, direction, indent.ToString());
        IndentationEnum mode = indent == 2 ? IndentationEnum.TwoSpaces : IndentationEnum.FourSpaces;

        try
        {
            record["ok"] = true;
            if (direction == "json-to-yaml")
            {
                string text = YamlHelper.ConvertFromJson(input, mode);
                record["output"] = text;
                record["isEmpty"] = string.IsNullOrEmpty(text);
            }
            else
            {
                string text = JsonHelper.ConvertFromYaml(input, mode);
                record["output"] = text;
                record["isEmpty"] = string.IsNullOrEmpty(text);
            }
        }
        catch (Exception ex)
        {
            record["ok"] = false;
            record["error"] = ex.GetType().Name;
            record["message"] = ex.Message;
        }

        records.Add(record);
    }

    // 两个"是否合法"判定（页面在切换模式时用它们决定要不要把输出搬到输入）
    foreach (string probe in new[] { "IsValidJson", "IsValidYaml" })
    {
        var record = new Dictionary<string, object>
        {
            ["fixture"] = name,
            ["direction"] = probe,
            ["indent"] = "0",
        };
        try
        {
            record["ok"] = true;
            record["output"] = probe == "IsValidJson"
                ? JsonHelper.IsValid(input).ToString()
                : YamlHelper.IsValidYaml(input).ToString();
        }
        catch (Exception ex)
        {
            record["ok"] = false;
            record["error"] = ex.GetType().Name;
            record["message"] = ex.Message;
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
