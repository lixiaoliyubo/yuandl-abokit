// SQL 格式化：参考预言机
//
// 用旧工程原样的 `SqlFormatterHelper`（Core + 10 种方言）跑一批 fixtures。
// 页面固定使用 uppercase: true、linesBetweenQueries: 2，这里一并照搬。
//
// 用法：dotnet run --project tools/oracle-sql -- <fixtures.json> <outputs.json>

using System.Text;
using System.Text.Json;
using Yuandl.Entity.Enums;
using Yuandl.Entity.Enums.SqlFormatter;
using Yuandl.Extensions.Helpers.SqlFormatter;

string fixturesPath = args.Length > 0 ? args[0] : "fixtures.json";
string outputPath = args.Length > 1 ? args[1] : "outputs.json";

// 与前端语言的对应关系
var languages = new (SqlLanguage Value, string Name)[]
{
    (SqlLanguage.Sql, "sql"),
    (SqlLanguage.Tsql, "tsql"),
    (SqlLanguage.Spark, "spark"),
    (SqlLanguage.RedShift, "redshift"),
    (SqlLanguage.PostgreSql, "postgresql"),
    (SqlLanguage.PlSql, "plsql"),
    (SqlLanguage.N1ql, "n1ql"),
    (SqlLanguage.MySql, "mysql"),
    (SqlLanguage.MariaDb, "mariadb"),
    (SqlLanguage.Db2, "db2"),
};

var indentations = new (IndentationEnum Value, string Name)[]
{
    (IndentationEnum.TwoSpaces, "2"),
    (IndentationEnum.FourSpaces, "4"),
    (IndentationEnum.OneTab, "tab"),
};

using JsonDocument fixtures = JsonDocument.Parse(File.ReadAllText(fixturesPath, Encoding.UTF8));

var records = new List<Dictionary<string, object>>();

foreach (JsonElement fixture in fixtures.RootElement.EnumerateArray())
{
    string name = fixture.GetProperty("name").GetString()!;
    string input = fixture.GetProperty("input").GetString()!;

    foreach ((SqlLanguage language, string languageName) in languages)
    {
        foreach ((IndentationEnum indentation, string indentationName) in indentations)
        {
            var record = new Dictionary<string, object>
            {
                ["fixture"] = name,
                ["language"] = languageName,
                ["indent"] = indentationName,
            };

            try
            {
                // 与 SqlFormatPageViewModel 完全一致的调用方式
                string result = SqlFormatterHelper.Format(
                    input,
                    language,
                    new SqlFormatterOptions(indentation, uppercase: true, linesBetweenQueries: 2));

                record["ok"] = true;
                record["output"] = result;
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

var options = new JsonSerializerOptions
{
    Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
};

File.WriteAllText(outputPath, JsonSerializer.Serialize(records, options), new UTF8Encoding(false));

Console.WriteLine($"已写出 {records.Count} 条基准记录 → {outputPath}");
