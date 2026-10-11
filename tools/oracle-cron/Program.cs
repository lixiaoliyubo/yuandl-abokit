// Cron 表达式解析：参考预言机
//
// 用旧工程原样的 `CronHelper` 跑一批表达式。
//
// ⚠️ 「下次执行时间」依赖**当前时刻**，所以基准里还要记录调用前后的 `DateTimeOffset.Now`：
//    前端用同一个起点算，才能逐条比对。若前后两个时刻算出的结果不同，说明刚好跨过了一个
//    时间边界，前端会跳过该条（不误报）。
//
// 用法：dotnet run --project tools/oracle-cron -- <fixtures.json> <outputs.json>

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
    string expression = fixture.GetProperty("expression").GetString()!;
    bool includeSeconds = fixture.TryGetProperty("includeSeconds", out JsonElement s) && s.GetBoolean();
    int limit = fixture.TryGetProperty("limit", out JsonElement l) ? l.GetInt32() : 5;
    string dateFormat = fixture.TryGetProperty("dateFormat", out JsonElement f)
        ? f.GetString()!
        : "yyyy-MM-dd ddd HH:mm:ss";

    var record = new Dictionary<string, object>
    {
        ["fixture"] = name,
        ["expression"] = expression,
        ["includeSeconds"] = includeSeconds,
        ["limit"] = limit,
        ["dateFormat"] = dateFormat,
    };

    string before = DateTimeOffset.Now.ToString("o");
    bool ok = CronHelper.TryGenerateNextSchedulesAndDescription(
        expression, dateFormat, includeSeconds, limit, out string schedule, out string description, out string error);
    string after = DateTimeOffset.Now.ToString("o");

    record["nowBefore"] = before;
    record["nowAfter"] = after;
    record["ok"] = ok;
    record["schedule"] = schedule;
    record["description"] = description;
    record["error"] = error;

    // 确定性样本：对**固定时刻**做一次格式化。
    // "下次执行时间"依赖运行时刻，无法逐字比对；但格式串本身的输出可以——
    // 前端用同一个固定时刻复算即可。固定为 2026-10-09 20:43:13 +08:00（周五）。
    try
    {
        var fixedInstant = new DateTimeOffset(2026, 10, 9, 20, 43, 13, TimeSpan.FromHours(8));
        record["sample"] = fixedInstant.ToString(dateFormat);
    }
    catch
    {
        record["sample"] = null;
    }

    records.Add(record);
}

var options = new JsonSerializerOptions
{
    Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
};

File.WriteAllText(outputPath, JsonSerializer.Serialize(records, options), new UTF8Encoding(false));
Console.WriteLine($"已写出 {records.Count} 条基准记录 → {outputPath}");
Console.WriteLine($"当前区域：{System.Globalization.CultureInfo.CurrentCulture.Name}");
