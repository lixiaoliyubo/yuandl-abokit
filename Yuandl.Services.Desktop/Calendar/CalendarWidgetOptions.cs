// 【模块】Yuandl.Services.Desktop/Calendar/CalendarWidgetOptions.cs
// 【前端入口】经宿主桥接 NativeBridge 暴露 —— 前端 hostApi.calendarWidget.*（Yuandl.Web/src/api/host.ts）
// 【性质】桌面日历挂件的持久化偏好（位置、尺寸档位、是否显示、是否随启动显示）

using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Yuandl.Services.Desktop.Calendar;

/// <summary>
/// 桌面日历挂件的尺寸档位。
/// </summary>
/// <remarks>
/// 三档是**产品语义**而不是随便给几个尺寸：挂件是常驻桌面的小卡片，
/// 用户既可能只要一个"今天几号"，也可能想看完整宜忌 —— 抽屉式档位比拖拽缩放更好用
/// （无边框窗的边缘缩放命中区不好做，实现成本高且手感差）。
/// </remarks>
internal static class CalendarWidgetPresets
{
    /// <summary>
    /// 紧凑档：日期 + 星期 + 农历 + 节日。
    /// </summary>
    public const string Compact = "compact";

    /// <summary>
    /// 标准档（默认）：在紧凑档基础上加干支与宜忌。
    /// </summary>
    public const string Standard = "standard";

    /// <summary>
    /// 完整档：与日历页「选中日详情」同一套完整字段（公历/农历/干支/生肖/星座/
    /// 节气/节日/法定假期/宜/忌/彭祖百忌/五行/值神），宜忌全量输出。
    /// </summary>
    public const string Full = "full";

    /// <summary>
    /// 档位对应的窗口尺寸（DIP）。
    /// </summary>
    /// <param name="preset">档位名（大小写不敏感）；未知值按标准档处理。</param>
    /// <returns>窗口宽度与**初始**高度（DIP）。</returns>
    /// <remarks>
    /// 🔴 宽度是档位定值；高度只是初始值 —— 实际高度由
    /// <c>CalendarWidgetWindow.UpdateHeightToFit</c> 按内容实测需求自适应
    /// （2026-11-14 用户要求四边内边距等宽，写死高度必然在内容较矮的日子底部多空白）。
    /// 宜忌折行数天天不同，高度跟着内容走才不会裁字或多空。
    /// </remarks>
    public static (double Width, double Height) SizeOf(string preset) =>
        Normalize(preset) switch
        {
            // 紧凑档：年月星期 + 大日期 + 农历/干支生肖（一行标签都不留）
            // 🔴 高度 2026-11-14 起自适应；宽度随字号二调（大日 70 + 时钟 24 + 农历四字 → 312，
            //    与标准档同宽：字号加大后标准档 300 也放不下"大日 + 秒钟 + 农历四字"）
            Compact => (312, 126),
            // 完整档：主视觉 + 13 项明细（宜忌全量，值神/彭祖会折行）
            // 内容需求 435，留 7px：宜忌折行数随日期变，词条长的日子会多折一行（≈16px），
            // 所以不能贴到 0（用户 2026-11-14 两次要求压掉底部空位，仍保留这一点缓冲）
            Full => (340, 442),
            // 标准档：主视觉 + 宜忌两行（忌折 3 行）+ 底部三行小字（宽度随字号二调 → 312）
            _ => (312, 283),
        };

    /// <summary>
    /// 把外部传入的档位名归一化。
    /// </summary>
    /// <param name="preset">档位名，可为 <see langword="null"/> 或未知值。</param>
    /// <returns>合法档位名；未知时返回 <see cref="Standard"/>。</returns>
    public static string Normalize(string? preset) =>
        preset?.Trim().ToLowerInvariant() switch
        {
            Compact => Compact,
            Full => Full,
            _ => Standard,
        };
}

/// <summary>
/// 桌面日历挂件的持久化偏好。
/// </summary>
/// <remarks>
/// <para>
/// 存 <c>%LOCALAPPDATA%\Yuandl.DevTools\calendar-widget.json</c>，**刻意不进 appsettings**：
/// 这份文件是"窗口位置"这类每台机器各不相同的会话状态，
/// 混进用户共享的配置文件里会让备份/迁移时把别人的屏位带过去。
/// </para>
/// <para>
/// 🔴 读写全程吞异常：挂件是锦上添花的能力，偏好丢了最多回到默认位置，
/// 绝不能因为磁盘只读或文件损坏让应用起不来。
/// </para>
/// </remarks>
internal sealed class CalendarWidgetOptions
{
    /// <summary>
    /// 窗口左上角 X（DIP，相对虚拟屏幕）；<see langword="null"/> 表示尚未定位过。
    /// </summary>
    /// <remarks>
    /// 🔴 用可空类型而不是 <c>double.NaN</c>：<c>System.Text.Json</c> 默认拒绝序列化 NaN，
    /// 存进去的那一刻就抛 <see cref="ArgumentException"/>，表现为"位置永远记不住"。
    /// </remarks>
    public double? Left { get; set; }

    /// <summary>
    /// 窗口左上角 Y（DIP，相对虚拟屏幕）；<see langword="null"/> 表示尚未定位过。
    /// </summary>
    public double? Top { get; set; }

    /// <summary>
    /// 尺寸档位（见 <see cref="CalendarWidgetPresets"/>）。
    /// </summary>
    public string Preset { get; set; } = CalendarWidgetPresets.Standard;

    /// <summary>
    /// 历史遗留字段（旧版本记录过"是否置顶"）。
    /// </summary>
    /// <remarks>
    /// 🔴 2026-11-14 起挂件**不再置顶**（用户要求），此字段只为兼容已经写在用户磁盘上的
    /// <c>calendar-widget.json</c> 而保留：直接删字段会让旧文件里的 <c>"Pinned": true</c> 变孤儿属性，
    /// 反序列化虽然不报错，但留着更明确地表达"这里曾经有过置顶，现在没有"。
    /// </remarks>
    public bool Pinned { get; set; }

    /// <summary>
    /// 上次退出时挂件是否处于显示状态（下次启动据此恢复）。
    /// </summary>
    public bool Visible { get; set; }

    /// <summary>
    /// 是否随宿主启动自动显示挂件（用户在挂件右键菜单里显式开启）。
    /// </summary>
    /// <remarks>
    /// 🔴 2026-11-14 起默认 <see langword="false"/>：用户明确要求"系统启动时不要默认启动钉日历"，
    /// 只有用户勾选了挂件右键菜单的「启动时自动显示」，下次启动才恢复；
    /// 且恢复还需 <see cref="Visible"/> 同为真（上次退出时是显示状态）。
    /// </remarks>
    public bool AutoShow { get; set; }

    /// <summary>
    /// 是否在挂件顶部显示天气（默认开）。
    /// </summary>
    /// <remarks>
    /// 🔴 2026-11-15 用户要求"日历挂件显示天气"：默认打开，右键菜单与设置页都能关掉
    /// （关掉后天气条整块收起来，挂件回到纯黄历形态）。
    /// </remarks>
    public bool WeatherEnabled { get; set; } = true;

    /// <summary>
    /// 天气城市名（中英文均可）；空串表示用 <see cref="CalendarWidgetWeather.DefaultCity"/>。
    /// </summary>
    public string WeatherCity { get; set; } = CalendarWidgetWeather.DefaultCity;

    /// <summary>
    /// 已解析出的城市纬度；<see langword="null"/> 表示还没定位过。
    /// </summary>
    /// <remarks>
    /// 🔴 缓存经纬度是为了省掉每次拉天气前的 Geocoding 请求（那一步只是把城市名换成坐标，
    /// 城市不变结果就不会变）。用户改城市时会被清空，下次拉取重新解析。
    /// </remarks>
    public double? WeatherLatitude { get; set; }

    /// <summary>
    /// 已解析出的城市经度；<see langword="null"/> 表示还没定位过。
    /// </summary>
    public double? WeatherLongitude { get; set; }

    /// <summary>
    /// 偏好文件完整路径。
    /// </summary>
    private static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Yuandl.DevTools",
        "calendar-widget.json");

    /// <summary>
    /// 序列化用的 JSON 选项。
    /// </summary>
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    /// <summary>
    /// 读取偏好；文件不存在或内容损坏时返回默认值。
    /// </summary>
    /// <returns>可用的偏好实例（永不为 <see langword="null"/>）。</returns>
    public static CalendarWidgetOptions Load()
    {
        try
        {
            string path = FilePath;
            if (!File.Exists(path))
            {
                return new CalendarWidgetOptions();
            }

            string json = File.ReadAllText(path);
            CalendarWidgetOptions? loaded = JsonSerializer.Deserialize<CalendarWidgetOptions>(json, SerializerOptions);
            if (loaded is null)
            {
                return new CalendarWidgetOptions();
            }

            loaded.Preset = CalendarWidgetPresets.Normalize(loaded.Preset);
            return loaded;
        }
        catch (Exception ex)
        {
            AppLog.Warn($"[挂件] 读取日历挂件偏好失败（按默认值处理）：{ex.Message}");
            return new CalendarWidgetOptions();
        }
    }

    /// <summary>
    /// 写回偏好（失败只记日志）。
    /// </summary>
    public void Save()
    {
        try
        {
            string path = FilePath;
            string? directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(path, JsonSerializer.Serialize(this, SerializerOptions));
        }
        catch (Exception ex)
        {
            AppLog.Warn($"[挂件] 保存日历挂件偏好失败（已忽略）：{ex.Message}");
        }
    }
}
