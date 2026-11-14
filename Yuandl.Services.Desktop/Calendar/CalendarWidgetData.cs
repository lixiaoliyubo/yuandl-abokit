// 【模块】Yuandl.Services.Desktop/Calendar/CalendarWidgetData.cs
// 【前端入口】无（挂件已是纯 XAML 渲染，数据全部在宿主侧计算）
// 【性质】桌面日历挂件的黄历数据模型：农历 / 干支 / 宜忌 / 节气 / 节日 / 法定假期

using Lunar;
using Lunar.Util;

namespace Yuandl.Services.Desktop.Calendar;

/// <summary>
/// 挂件明细区的一行（label + value）。
/// </summary>
/// <param name="Label">字段名，如「公历」「干支」。</param>
/// <param name="Value">字段值（已格式化，可直接显示）。</param>
internal sealed record CalendarWidgetRow(string Label, string Value);

/// <summary>
/// 桌面日历挂件一次渲染所需的全部黄历数据。
/// </summary>
/// <remarks>
/// <para>
/// 挂件改为**纯 XAML 渲染**（用户 2026-11-14 要求）后，农历换算从浏览器搬到了宿主：
/// 用 6tail 的 C# 版农历库（<c>lib/lunar.dll</c>，与前端曾用的 lunar-typescript 同源同数据），
/// 这里把库输出整理成"拿来就能绑"的字符串 —— XAML 只做排版，不做任何计算。
/// </para>
/// <para>
/// 🔴 文案是中文常量而非 i18n 词条：挂件不再走前端 i18n 体系（那条链路随 WebView2 一起去掉了），
/// 农历术语本身也只有中文（库里没有英文 API）。主界面是英文时挂件仍显示中文 ——
/// 这是刻意的取舍：宁可少一套半吊子翻译，也不要给农历硬造英文名。
/// </para>
/// </remarks>
internal sealed class CalendarWidgetData
{
    /// <summary>
    /// 年月标题，如「2026年11月」。
    /// </summary>
    public required string YearMonth { get; init; }

    /// <summary>
    /// 星期，如「星期六」。
    /// </summary>
    public required string Weekday { get; init; }

    /// <summary>
    /// 公历日（大字号），如「14」。
    /// </summary>
    public required string DayNumber { get; init; }

    /// <summary>
    /// 农历月日，如「十月初六」。
    /// </summary>
    public required string LunarDay { get; init; }

    /// <summary>
    /// 干支与生肖，如「丙午 · 属马」。
    /// </summary>
    public required string GanZhiZodiac { get; init; }

    /// <summary>
    /// 节气名；当日无节气时为空串（对应标签不渲染）。
    /// </summary>
    public required string JieQi { get; init; }

    /// <summary>
    /// 节日标签（公历 + 农历，最多两个，供 hero 区小标签使用）。
    /// </summary>
    public required IReadOnlyList<string> FestivalTags { get; init; }

    /// <summary>
    /// 宜（空格分隔的短语串）。
    /// </summary>
    public required string Yi { get; init; }

    /// <summary>
    /// 忌（空格分隔的短语串）。
    /// </summary>
    public required string Ji { get; init; }

    /// <summary>
    /// 标准档底部三行小字（干支年月日 / 纳音·时辰 / 彭祖百忌）。
    /// </summary>
    public required IReadOnlyList<string> MetaLines { get; init; }

    /// <summary>
    /// 完整档的 13 项明细（与日历页「选中日详情」同一套字段）。
    /// </summary>
    public required IReadOnlyList<CalendarWidgetRow> Rows { get; init; }

    /// <summary>
    /// 计算指定时刻的黄历数据。
    /// </summary>
    /// <param name="moment">要显示的日期时刻（本地时区）。</param>
    /// <returns>可直接绑定到界面的数据对象。</returns>
    public static CalendarWidgetData Build(DateTime moment)
    {
        Solar solar = Solar.FromDate(moment);
        Lunar.Lunar lunar = Lunar.Lunar.FromDate(moment);

        string[] weekdayChars = ["日", "一", "二", "三", "四", "五", "六"];
        string weekday = $"星期{weekdayChars[solar.Week % 7]}";

        // 🔴 MonthInChinese 只给月份名（正/二/…/十/冬/腊），不带"月"字 —— 不补的话
        //    十月会显示成"十初六"（2026-11-14 实测），必须自己拼上"月"；
        //    "正月/冬月/腊月"带"月"也恰好是正确写法，全月通用。
        string lunarMonthDay = $"{lunar.MonthInChinese}月{lunar.DayInChinese}";
        string shengXiao = lunar.YearShengXiao;
        string ganZhi = lunar.YearInGanZhi;
        string jieQi = lunar.JieQi;

        List<string> festivals = [.. solar.Festivals, .. lunar.Festivals];
        List<string> yi = lunar.GetDayYi();
        List<string> ji = lunar.GetDayJi();

        string ganZhiFull = $"{lunar.YearInGanZhi}年 {lunar.MonthInGanZhiExact}月 {lunar.DayInGanZhi}日";
        string naYin = lunar.DayNaYin;
        string pengZu = $"彭祖百忌：{lunar.PengZuGan} {lunar.PengZuZhi}";
        string timeZhi = lunar.TimeZhi;

        // 法定假期：库返回「国庆节 / 元旦」这类节日名 + 是否调休上班
        List<string> holidays = [];
        foreach (Holiday holiday in HolidayUtil.GetHolidays(solar.Ymd))
        {
            holidays.Add($"{holiday.Name}{(holiday.Work ? "（班）" : "（休）")}");
        }

        return new CalendarWidgetData
        {
            YearMonth = $"{solar.Year}年{solar.Month}月",
            Weekday = weekday,
            DayNumber = solar.Day.ToString(),
            LunarDay = lunarMonthDay,
            GanZhiZodiac = $"{ganZhi} · 属{shengXiao}",
            JieQi = jieQi,
            FestivalTags = festivals.Take(2).ToList(),
            Yi = string.Join(" ", yi),
            Ji = string.Join(" ", ji),
            MetaLines = [$"{ganZhiFull}", $"{naYin} · {timeZhi}时", pengZu],
            Rows =
            [
                new CalendarWidgetRow("公历", $"{solar.Ymd} {weekday}"),
                new CalendarWidgetRow("农历", $"{lunar.YearInChinese}年{lunarMonthDay}"),
                new CalendarWidgetRow("干支", ganZhiFull),
                new CalendarWidgetRow("生肖", shengXiao),
                new CalendarWidgetRow("星座", solar.XingZuo),
                new CalendarWidgetRow("节气", string.IsNullOrEmpty(jieQi) ? "（当日无节气）" : jieQi),
                new CalendarWidgetRow("节日", festivals.Count > 0 ? string.Join(" · ", festivals) : "无"),
                new CalendarWidgetRow("法定假期", holidays.Count > 0 ? string.Join(" · ", holidays) : "无"),
                new CalendarWidgetRow("宜", string.IsNullOrWhiteSpace(string.Join(" ", yi)) ? "—" : string.Join(" ", yi)),
                new CalendarWidgetRow("忌", string.IsNullOrWhiteSpace(string.Join(" ", ji)) ? "—" : string.Join(" ", ji)),
                new CalendarWidgetRow("彭祖百忌", $"{lunar.PengZuGan} {lunar.PengZuZhi}"),
                new CalendarWidgetRow("五行", naYin),
                new CalendarWidgetRow("值神", lunar.DayPositionTai.Replace(" ", " · ", StringComparison.Ordinal)),
            ],
        };
    }
}
