// CSS 格式化：参考预言机
//
// 用旧工程原样的 `CssPageHelper` 跑一批 fixtures，产出基准供前端逐字节比对。
//
// 用法：dotnet run --project tools/oracle-css -- <fixtures.json> <outputs.json>

using System.Text;
using System.Text.Json;
using Yuandl.Extensions.Helpers;

string fixturesPath = args.Length > 0 ? args[0] : "fixtures.json";
string outputPath = args.Length > 1 ? args[1] : "outputs.json";

using JsonDocument fixtures = JsonDocument.Parse(File.ReadAllText(fixturesPath, Encoding.UTF8));

var records = new List<Dictionary<string, object>>();

foreach (JsonElement fixture in fixtures.RootElement.EnumerateArray())
{
    string name = fixture.GetProperty("name").GetString()!;
    string input = fixture.GetProperty("input").GetString()!;

    // 三个操作 × 全部选项组合
    foreach (bool removeComments in new[] { false, true })
    {
        foreach (bool horizontal in new[] { false, true })
        {
            foreach (bool toLowerCase in new[] { false, true })
            {
                var record = new Dictionary<string, object>
                {
                    ["fixture"] = name,
                    ["op"] = "format",
                    ["removeComments"] = removeComments,
                    ["horizontal"] = horizontal,
                    ["toLowerCase"] = toLowerCase,
                };
                try
                {
                    record["ok"] = true;
                    record["output"] = CssPageHelper.Format(input, removeComments, horizontal, toLowerCase);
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
    }

    foreach (bool toLowerCase in new[] { false, true })
    {
        foreach (bool removeComments in new[] { false, true })
        {
            var record = new Dictionary<string, object>
            {
                ["fixture"] = name,
                ["op"] = "pack",
                ["toLowerCase"] = toLowerCase,
                ["removeComments"] = removeComments,
            };
            try
            {
                record["ok"] = true;
                record["output"] = CssPageHelper.Pack(input, toLowerCase, removeComments);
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

    {
        var record = new Dictionary<string, object>
        {
            ["fixture"] = name,
            ["op"] = "packAdv",
        };
        try
        {
            record["ok"] = true;
            record["output"] = CssPageHelper.PackAdv(input);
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
