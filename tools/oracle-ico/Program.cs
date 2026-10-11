/*
 * ICO 转换（IcoConverterPage）：参考预言机
 * ----------------------------------------------------------------------------
 * 基准 = 旧实现本人（`Yuandl.Extensions/IconManager.cs` 由 csproj 原样 Compile Include）。
 *
 * 输入（stdin，UTF-8）：JSON 数组
 *   [ { "name": "32px", "inputPath": "...", "outputPath": "...", "size": 32 } ]
 *
 * 输出（stdout，UTF-8）：JSON 数组
 *   [ { "name", "ok", "fileExists", "totalLength", "header", "size" } ]
 *   header = 产出 ICO 的**前 22 字节**（小写 hex）；文件不存在时为空串。
 *
 * 为什么 dump 头 22 字节而不是整个文件：
 *   旧实现用 GDI+（`new Bitmap(image, size)`）缩放后以 PNG 编码；前端用 canvas 缩放后经
 *   `toBlob('image/png')` 编码 —— 两者的 PNG 字节必然不同（缩放算法与编码器都不同），
 *   逐字节比对整个文件没有意义。但 ICO **容器头**（类型 / 数量 / 宽高 / 位深 / 数据大小 /
 *   数据偏移）是格式约定、与像素无关，可以也必须逐字节对齐。
 */

using System.Text;
using System.Text.Json;
using Yuandl.Extensions;

JsonSerializerOptions readOptions = new() { PropertyNameCaseInsensitive = true };

string raw = ReadUtf8();
List<InputItem> inputs;
try
{
    inputs = JsonSerializer.Deserialize<List<InputItem>>(raw, readOptions) ?? new List<InputItem>();
}
catch (JsonException ex)
{
    WriteUtf8(JsonSerializer.Serialize(new { error = $"输入解析失败：{ex.Message}" }));
    return 2;
}

List<object> results = new();

foreach (InputItem input in inputs)
{
    string outputPath = input.outputPath ?? "";

    // 落盘前先清掉旧产物，否则"上一次的残留"会让 ok=false 的用例看起来像成功
    try
    {
        if (File.Exists(outputPath))
        {
            File.Delete(outputPath);
        }
    }
    catch (IOException)
    {
        // 删不掉就继续，最终以 File.Exists 为准
    }

    bool ok = IconManager.ConvertImageToIcon(
        input.inputPath ?? "",
        outputPath,
        new System.Drawing.Size(input.size, input.size));

    string header = "";
    long totalLength = 0;
    bool fileExists = File.Exists(outputPath);

    if (fileExists)
    {
        byte[] bytes = File.ReadAllBytes(outputPath);
        totalLength = bytes.Length;
        header = Convert.ToHexString(bytes, 0, Math.Min(22, bytes.Length)).ToLowerInvariant();
    }

    results.Add(new
    {
        name = input.name,
        ok,
        fileExists,
        totalLength,
        header,
        size = input.size,
    });
}

WriteUtf8(JsonSerializer.Serialize(results, new JsonSerializerOptions { WriteIndented = false }));
return 0;

static string ReadUtf8()
{
    using Stream stdin = Console.OpenStandardInput();
    using MemoryStream ms = new();
    stdin.CopyTo(ms);
    return Encoding.UTF8.GetString(ms.ToArray());
}

static void WriteUtf8(string value)
{
    byte[] bytes = Encoding.UTF8.GetBytes(value);
    using Stream stdout = Console.OpenStandardOutput();
    stdout.Write(bytes, 0, bytes.Length);
}

internal sealed class InputItem
{
    public string name { get; set; }

    public string inputPath { get; set; }

    public string outputPath { get; set; }

    public int size { get; set; }
}
