// 【模块】Yuandl.Services.Desktop/Calendar/CalendarWidgetWeather.cs
// 【前端入口】设置页「桌面日历挂件」卡经 native.CalendarWidgetSetWeather* 改城市与开关
// 【性质】桌面日历挂件顶部的实时天气（Open-Meteo，免 Key、免注册）

using System.Net.Http;
using System.Text.Json;

namespace Yuandl.Services.Desktop.Calendar;

/// <summary>
/// 挂件天气图标需要的天气现象（只影响画哪条图形）。
/// </summary>
internal enum WidgetWeatherCondition
{
    /// <summary>晴。</summary>
    Clear,

    /// <summary>多云（晴间多云）。</summary>
    Partly,

    /// <summary>阴（云量高但无降水）。</summary>
    Cloudy,

    /// <summary>雾。</summary>
    Fog,

    /// <summary>毛毛雨。</summary>
    Drizzle,

    /// <summary>雨。</summary>
    Rain,

    /// <summary>雪。</summary>
    Snow,

    /// <summary>雷暴。</summary>
    Thunder,

    /// <summary>未收录的代码。</summary>
    Unknown,
}

/// <summary>
/// 一次天气查询的结果（已格式化成可直接上屏的值）。
/// </summary>
/// <param name="Temperature">当前气温（℃，四舍五入前的原值）。</param>
/// <param name="TempMax">今日最高气温。</param>
/// <param name="TempMin">今日最低气温。</param>
/// <param name="Condition">天气现象（决定图标）。</param>
/// <param name="ConditionText">天气现象的中文描述，如「阴」。</param>
/// <param name="FetchedAt">拉取成功的本地时刻（用于节流判断）。</param>
internal sealed record CalendarWidgetWeatherSnapshot(
    double Temperature,
    double TempMax,
    double TempMin,
    WidgetWeatherCondition Condition,
    string ConditionText,
    DateTime FetchedAt);

/// <summary>
/// 天气拉取结果：成功时带快照，首次定位时带解析出的经纬度。
/// </summary>
/// <param name="Snapshot">天气快照；失败时为 <see langword="null"/>。</param>
/// <param name="Latitude">本次新解析出的纬度（已存过则为 <see langword="null"/>）。</param>
/// <param name="Longitude">本次新解析出的经度（已存过则为 <see langword="null"/>）。</param>
/// <param name="Error">失败原因（技术细节，供日志与界面短提示）。</param>
internal sealed record CalendarWidgetWeatherResult(
    CalendarWidgetWeatherSnapshot? Snapshot,
    double? Latitude,
    double? Longitude,
    string? Error);

/// <summary>
/// 桌面日历挂件的天气数据源（Open-Meteo）。
/// </summary>
/// <remarks>
/// <para>
/// 与前端天气页同源（<c>Yuandl.Web/src/utils/weather.ts</c>）：Geocoding 把城市名换成经纬度，
/// Forecast 拉实况 + 今日高低温。刻意**不引第三方库**：两个接口都是扁平 JSON，
/// 用 <c>System.Text.Json</c> 读几个字段即可，多一个依赖不值得。
/// </para>
/// <para>
/// 🔴 挂件是纯 XAML（无 i18n 体系），天气描述直接用中文常量 —— 与农历术语同一口径：
/// 宁可少一套半吊子翻译，也不让卡片出现中英混排。
/// </para>
/// <para>
/// 🔴 全链路吞异常并折算成 <see cref="CalendarWidgetWeatherResult.Error"/>：
/// 断网、接口改结构、超时都不能让挂件崩，最差就是天气条显示"取不到"。
/// </para>
/// </remarks>
internal static class CalendarWidgetWeather
{
    /// <summary>
    /// 默认城市（用户没设过城市时用它）。
    /// </summary>
    public const string DefaultCity = "北京";

    /// <summary>
    /// 共享的 HTTP 客户端（挂件与主程序同进程，一个实例足够）。
    /// </summary>
    /// <remarks>
    /// 🔴 超时 10 秒：Open-Meteo 实测 1 秒内返回，10 秒还没回来说明网络有问题，
    /// 让挂件一直转不如尽快显示"取不到"。
    /// 🔴 必须设 <c>PooledConnectionLifetime</c>：宿主常驻运行，网络切换（Wi-Fi ↔ 有线、
    /// 代理开关）后连接池里的旧连接会一直失败，不轮换的话天气会"死"到重启。
    /// </remarks>
    private static readonly HttpClient Http = new(new SocketsHttpHandler
    {
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
    })
    {
        Timeout = TimeSpan.FromSeconds(10),
    };

    /// <summary>
    /// WMO 天气代码 → 现象枚举。
    /// </summary>
    private static readonly Dictionary<int, WidgetWeatherCondition> ConditionByCode = new()
    {
        [0] = WidgetWeatherCondition.Clear,
        [1] = WidgetWeatherCondition.Partly,
        [2] = WidgetWeatherCondition.Partly,
        [3] = WidgetWeatherCondition.Cloudy,
        [45] = WidgetWeatherCondition.Fog,
        [48] = WidgetWeatherCondition.Fog,
        [51] = WidgetWeatherCondition.Drizzle,
        [53] = WidgetWeatherCondition.Drizzle,
        [55] = WidgetWeatherCondition.Drizzle,
        [56] = WidgetWeatherCondition.Drizzle,
        [57] = WidgetWeatherCondition.Drizzle,
        [61] = WidgetWeatherCondition.Rain,
        [63] = WidgetWeatherCondition.Rain,
        [65] = WidgetWeatherCondition.Rain,
        [66] = WidgetWeatherCondition.Rain,
        [67] = WidgetWeatherCondition.Rain,
        [71] = WidgetWeatherCondition.Snow,
        [73] = WidgetWeatherCondition.Snow,
        [75] = WidgetWeatherCondition.Snow,
        [77] = WidgetWeatherCondition.Snow,
        [80] = WidgetWeatherCondition.Rain,
        [81] = WidgetWeatherCondition.Rain,
        [82] = WidgetWeatherCondition.Rain,
        [85] = WidgetWeatherCondition.Snow,
        [86] = WidgetWeatherCondition.Snow,
        [95] = WidgetWeatherCondition.Thunder,
        [96] = WidgetWeatherCondition.Thunder,
        [99] = WidgetWeatherCondition.Thunder,
    };

    /// <summary>
    /// WMO 天气代码 → 中文描述（与前端天气页词条逐条对应）。
    /// </summary>
    private static readonly Dictionary<int, string> TextByCode = new()
    {
        [0] = "晴",
        [1] = "晴间多云",
        [2] = "多云",
        [3] = "阴",
        [45] = "雾",
        [48] = "雾凇",
        [51] = "小毛毛雨",
        [53] = "毛毛雨",
        [55] = "大毛毛雨",
        [56] = "冻毛毛雨",
        [57] = "冻毛毛雨",
        [61] = "小雨",
        [63] = "中雨",
        [65] = "大雨",
        [66] = "冻雨",
        [67] = "冻雨",
        [71] = "小雪",
        [73] = "中雪",
        [75] = "大雪",
        [77] = "雪粒",
        [80] = "小阵雨",
        [81] = "阵雨",
        [82] = "强阵雨",
        [85] = "小阵雪",
        [86] = "强阵雪",
        [95] = "雷阵雨",
        [96] = "雷阵雨伴冰雹",
        [99] = "雷阵雨伴冰雹",
    };

    /// <summary>
    /// 拉取挂件天气。
    /// </summary>
    /// <param name="city">城市名（中英文均可）；空串按 <see cref="DefaultCity"/> 处理。</param>
    /// <param name="latitude">已存下的纬度；为空表示还没定位过。</param>
    /// <param name="longitude">已存下的经度；为空表示还没定位过。</param>
    /// <returns>天气结果；同时给出本次新解析出的经纬度（需要调用方写回偏好）。</returns>
    public static async Task<CalendarWidgetWeatherResult> FetchAsync(
        string? city,
        double? latitude,
        double? longitude)
    {
        string keyword = string.IsNullOrWhiteSpace(city) ? DefaultCity : city.Trim();

        double lat;
        double lon;
        double? newLat = null;
        double? newLon = null;

        if (latitude is { } knownLat && longitude is { } knownLon)
        {
            lat = knownLat;
            lon = knownLon;
        }
        else
        {
            (double Latitude, double Longitude)? located = await GeocodeAsync(keyword).ConfigureAwait(false);
            if (located is null)
            {
                return new CalendarWidgetWeatherResult(null, null, null, $"未找到城市：{keyword}");
            }

            lat = located.Value.Latitude;
            lon = located.Value.Longitude;
            newLat = lat;
            newLon = lon;
        }

        try
        {
            // 🔴 必须走不变文化拼 URL：某些区域的十进制分隔符是逗号，直接插值会把经纬度拼坏
            string url = FormattableString.Invariant(
                $"https://api.open-meteo.com/v1/forecast?latitude={lat:F4}&longitude={lon:F4}&current=temperature_2m,weather_code&daily=temperature_2m_max,temperature_2m_min&timezone=auto&forecast_days=1");

            using JsonDocument document = JsonDocument.Parse(await Http.GetStringAsync(url).ConfigureAwait(false));
            JsonElement root = document.RootElement;

            if (!root.TryGetProperty("current", out JsonElement current)
                || !current.TryGetProperty("temperature_2m", out JsonElement temperature)
                || temperature.ValueKind != JsonValueKind.Number)
            {
                return new CalendarWidgetWeatherResult(null, newLat, newLon, "天气应答缺少实时气温");
            }

            int code = current.TryGetProperty("weather_code", out JsonElement codeElement)
                       && codeElement.ValueKind == JsonValueKind.Number
                ? codeElement.GetInt32()
                : 0;

            double max = temperature.GetDouble();
            double min = max;
            if (root.TryGetProperty("daily", out JsonElement daily))
            {
                max = ReadFirstNumber(daily, "temperature_2m_max", max);
                min = ReadFirstNumber(daily, "temperature_2m_min", max);
            }

            CalendarWidgetWeatherSnapshot snapshot = new(
                temperature.GetDouble(),
                max,
                min,
                ConditionByCode.TryGetValue(code, out WidgetWeatherCondition condition)
                    ? condition
                    : WidgetWeatherCondition.Unknown,
                TextByCode.TryGetValue(code, out string? text) ? text : "未知天气",
                DateTime.Now);

            return new CalendarWidgetWeatherResult(snapshot, newLat, newLon, null);
        }
        catch (Exception ex)
        {
            return new CalendarWidgetWeatherResult(null, newLat, newLon, ex.Message);
        }
    }

    /// <summary>
    /// 城市名 → 经纬度（Open-Meteo Geocoding，结果按行政级别优选）。
    /// </summary>
    /// <param name="keyword">城市名（中英文均可，接口按中文优先返回）。</param>
    /// <returns>经纬度；查不到或请求失败返回 <see langword="null"/>。</returns>
    /// <remarks>
    /// 🔴 不能取第一条：Open-Meteo（GeoNames）里同名村级聚落常常排在地级市前面
    /// （2026-11-16 实测：中文搜「东莞」第一条是湛江市下辖的小村 20.3,109.99，
    /// 而真正的东莞市条目根本不带中文记录 —— 只能用英文名「Dongguan」搜到）。
    /// 因此一次取多条，按「人口多的 + 行政级别高的」优选。
    /// </remarks>
    private static async Task<(double Latitude, double Longitude)?> GeocodeAsync(string keyword)
    {
        try
        {
            string url = "https://geocoding-api.open-meteo.com/v1/search?count=10&language=zh&format=json&name="
                         + Uri.EscapeDataString(keyword);

            using JsonDocument document = JsonDocument.Parse(await Http.GetStringAsync(url).ConfigureAwait(false));
            if (!document.RootElement.TryGetProperty("results", out JsonElement results)
                || results.ValueKind != JsonValueKind.Array
                || results.GetArrayLength() == 0)
            {
                return null;
            }

            JsonElement? best = null;
            long bestScore = long.MinValue;
            foreach (JsonElement item in results.EnumerateArray())
            {
                if (!item.TryGetProperty("latitude", out JsonElement latElement)
                    || !item.TryGetProperty("longitude", out JsonElement lonElement))
                {
                    continue;
                }

                long score = RankPlace(item);
                if (best is null || score > bestScore)
                {
                    best = item;
                    bestScore = score;
                }
            }

            if (best is not { } chosen)
            {
                return null;
            }

            return (chosen.GetProperty("latitude").GetDouble(), chosen.GetProperty("longitude").GetDouble());
        }
        catch (Exception ex)
        {
            AppLog.Warn($"[挂件] 城市定位失败（{keyword}）：{ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// 给一条地理编码结果打分：人口越多、行政级别越高分越高。
    /// </summary>
    /// <param name="item">Geocoding 的单条结果。</param>
    /// <returns>排序分（大者优先）。</returns>
    private static long RankPlace(JsonElement item)
    {
        long population = item.TryGetProperty("population", out JsonElement popElement)
                          && popElement.ValueKind == JsonValueKind.Number
            ? popElement.GetInt64()
            : 0;

        // 行政级别权重压过人口差（PPLC 首都 / PPLA 省会级 / PPLA2 地级 / PPL 普通聚落），
        // 一档 10 亿，保证「东莞市的 964 万」压得过「同名村子的 0」
        long level = item.TryGetProperty("feature_code", out JsonElement codeElement)
                     && codeElement.ValueKind == JsonValueKind.String
            ? codeElement.GetString() switch
            {
                "PPLC" => 4,
                "PPLA" => 3,
                "PPLA2" or "PPLA3" or "PPLA4" => 2,
                _ => 0,
            }
            : 0;

        return population + level * 1_000_000_000;
    }

    /// <summary>
    /// 读逐日数组里的第一个数值（缺字段或类型不符时回退）。
    /// </summary>
    /// <param name="daily">逐日对象。</param>
    /// <param name="name">字段名。</param>
    /// <param name="fallback">取不到时的回退值。</param>
    /// <returns>第一个数值或回退值。</returns>
    private static double ReadFirstNumber(JsonElement daily, string name, double fallback)
    {
        if (!daily.TryGetProperty(name, out JsonElement array)
            || array.ValueKind != JsonValueKind.Array
            || array.GetArrayLength() == 0)
        {
            return fallback;
        }

        JsonElement first = array[0];
        return first.ValueKind == JsonValueKind.Number ? first.GetDouble() : fallback;
    }
}
