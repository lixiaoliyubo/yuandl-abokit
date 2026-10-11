// GZip：参考预言机
//
// 两种模式：
//   1) 默认  dotnet run --project tools/oracle-gzip -- <fixtures.json> <outputs.json>
//      对每个夹具产出 .NET 侧的压缩结果与解压结果，供前端比对
//   2) 校验  dotnet run --project tools/oracle-gzip -- verify <payload.json>
//      读取 [{ name, base64 }]，用 .NET 解开，报告是否与 expected 一致
//      —— 用来验证"本机 .NET 能读前端产出的 gzip"

using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Yuandl.Extensions.Helpers;

if (args.Length >= 1 && args[0] == "verify")
{
    string payloadPath = args.Length > 1 ? args[1] : "payload.json";
    using JsonDocument payload = JsonDocument.Parse(File.ReadAllText(payloadPath, Encoding.UTF8));

    int ok = 0;
    var bad = new List<string>();

    foreach (JsonElement item in payload.RootElement.EnumerateArray())
    {
        string name = item.GetProperty("name").GetString()!;
        string expected = item.GetProperty("expected").GetString()!;
        string base64 = item.GetProperty("base64").GetString()!;

        (string text, _) = await GZipHelper.CompressOrDecompressAsync(
            base64, System.IO.Compression.CompressionMode.Decompress, NullLogger.Instance, CancellationToken.None);

        if (text == expected)
        {
            ok++;
        }
        else
        {
            bad.Add($"{name}（期望 {expected.Length} 字符，实得 {text.Length} 字符{(text == "<非法的GZip数据>" ? "，.NET 判定为非法 GZip" : "")}）");
        }
    }

    Console.WriteLine($"DOTNET_VERIFY ok={ok} bad={bad.Count}");
    foreach (string item in bad)
    {
        Console.WriteLine("  ✗ " + item);
    }
    return bad.Count == 0 ? 0 : 1;
}

string fixturesPath = args.Length > 0 ? args[0] : "fixtures.json";
string outputPath = args.Length > 1 ? args[1] : "outputs.json";

using JsonDocument fixtures = JsonDocument.Parse(File.ReadAllText(fixturesPath, Encoding.UTF8));

var records = new List<Dictionary<string, object>>();

foreach (JsonElement fixture in fixtures.RootElement.EnumerateArray())
{
    string name = fixture.GetProperty("name").GetString()!;
    string action = fixture.TryGetProperty("action", out JsonElement a) ? a.GetString()! : "compress";
    string input = fixture.GetProperty("input").GetString()!;

    var record = new Dictionary<string, object>
    {
        ["fixture"] = name,
        ["action"] = action,
    };

    try
    {
        var mode = action == "compress"
            ? System.IO.Compression.CompressionMode.Compress
            : System.IO.Compression.CompressionMode.Decompress;

        (string text, double percentage) = await GZipHelper.CompressOrDecompressAsync(
            input, mode, NullLogger.Instance, CancellationToken.None);

        record["ok"] = true;
        record["output"] = text;
        // ⚠️ 空串输入时 `difference / data.Length` 会是 NaN，System.Text.Json 不接受
        //    NaN/Infinity —— 统一落成 null
        record["percentage"] = double.IsFinite(percentage) ? percentage : (double?)null;
    }
    catch (Exception ex)
    {
        record["ok"] = false;
        record["error"] = ex.GetType().Name;
        record["message"] = ex.Message;
    }

    records.Add(record);
}

var options = new JsonSerializerOptions
{
    Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
};

File.WriteAllText(outputPath, JsonSerializer.Serialize(records, options), new UTF8Encoding(false));
Console.WriteLine($"已写出 {records.Count} 条基准记录 → {outputPath}");
return 0;
