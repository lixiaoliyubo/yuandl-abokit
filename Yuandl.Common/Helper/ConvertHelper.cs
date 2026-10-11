using Newtonsoft.Json;
using Newtonsoft.Json.Converters;

namespace Yuandl.Common.Helper;

/// <summary>
/// 由 Object 取值的扩展方法（**旧工程 <c>ConvertHelper</c> 的子集**）。
/// </summary>
/// <remarks>
/// <para>
/// 搬运自旧工程 <c>E:\开发工具集\Yuandl.Common\Helper\ConvertHelper.cs</c>（约 900 行）。
/// 按<b>实际被引用</b>的范围按需迁入，其余成员待对应页面迁移时再补，避免把整层遗留代码
/// 一次性拖进来。已迁入的成员：
/// </para>
/// <list type="bullet">
///   <item><see cref="ObjToString"/> / <see cref="IsNullOrEmpty"/> / <see cref="ToInt32"/>
///         —— <c>Yuandl.Extensions.Helpers.MQTTHelper</c> 及其调用方用到的部分；</item>
///   <item><see cref="ToJson(object)"/> / <see cref="ToJson(object, string)"/> /
///         <see cref="ToObject{T}"/> —— 数据库同步（§6.45）的连接配置序列化用到的部分。</item>
/// </list>
/// <para>
/// <b>行为逐行转录</b>，包括旧实现的既有怪癖：
/// <see cref="IsNullOrEmpty"/> 把字面量 <c>"undefined"</c>/<c>"null"</c>/<c>"{}"</c>
/// 也判定为空（旧代码带 JS 风格痕迹），且先经 <see cref="ObjToString"/> <b>Trim</b>，
/// 故 <c>" null "</c> 同样算空。
/// </para>
/// <para>
/// 🔴 两个 <c>ToJson</c> 重载<b>刻意</b>仍走 <c>Newtonsoft.Json</c> 的
/// <c>IsoDateTimeConverter</c>（默认格式 <c>yyyy-MM-dd HH:mm:ss</c>），
/// 而不是 <c>System.Text.Json</c>：数据库同步把连接配置 JSON 加密后落库，
/// 换成 STJ 会改变时间字段字面量，导致与旧版落库数据不再互通。
/// </para>
/// </remarks>
public static class ConvertHelper
{
    /// <summary>取字符串值（旧实现语义：<c>null</c> → 空串，且结果被 Trim）。</summary>
    /// <param name="thisValue">任意对象。</param>
    public static string ObjToString(this object? thisValue)
    {
        if (thisValue != null)
        {
            return (thisValue.ToString() ?? "").Trim();
        }

        return "";
    }

    /// <summary>
    /// 判断是否为空（旧实现语义：<c>null</c> / 空串 / 空白 / <c>"undefined"</c> /
    /// <c>"null"</c> / <c>"{}"</c> 均为空，判定前先 Trim）。
    /// </summary>
    /// <param name="thisValue">任意对象。</param>
    public static bool IsNullOrEmpty(this object? thisValue)
    {
        return thisValue == null
            || thisValue.ObjToString() == ""
            || thisValue.ObjToString() == "undefined"
            || thisValue.ObjToString() == "null"
            || thisValue.ObjToString() == "{}"
            || string.IsNullOrWhiteSpace(thisValue.ObjToString());
    }

    /// <summary>取 Int32 值；不可解析时返回 <paramref name="value"/>。</summary>
    /// <param name="obj">任意对象。</param>
    /// <param name="value">兜底值。</param>
    public static int ToInt32(this object? obj, int value = 0)
    {
        // 与旧实现等价：仅把 obj.ToString() 提出来一次，避免在可空接收者上重复解引用
        string text = obj?.ToString() ?? string.Empty;
        if (!obj.IsNullOrEmpty() && obj != DBNull.Value && text != "NaN")
        {
            if (int.TryParse(text, out int result))
            {
                return result;
            }

            return value;
        }

        return value;
    }

    /// <summary>
    /// 序列化为 JSON（时间字段按 <c>yyyy-MM-dd HH:mm:ss</c> 输出）。
    /// </summary>
    /// <param name="obj">要序列化的对象。</param>
    /// <returns>JSON 字符串。</returns>
    public static string ToJson(this object obj)
    {
        var timeConverter = new IsoDateTimeConverter { DateTimeFormat = "yyyy-MM-dd HH:mm:ss" };
        return JsonConvert.SerializeObject(obj, timeConverter);
    }

    /// <summary>
    /// 序列化为 JSON（自定义时间字段格式）。
    /// </summary>
    /// <param name="obj">要序列化的对象。</param>
    /// <param name="datetimeformats">时间格式串。</param>
    /// <returns>JSON 字符串。</returns>
    public static string ToJson(this object obj, string datetimeformats)
    {
        var timeConverter = new IsoDateTimeConverter { DateTimeFormat = datetimeformats };
        return JsonConvert.SerializeObject(obj, timeConverter);
    }

    /// <summary>
    /// 反序列化为指定类型。
    /// </summary>
    /// <remarks>
    /// 与旧实现等价：入参先过 <see cref="ObjToString"/>（即 null → <c>""</c>，并对结果 Trim），
    /// 因此 <c>null</c> 会走进 <c>JsonConvert.DeserializeObject&lt;T&gt;("")</c> 而非短路返回 <c>default</c>。
    /// </remarks>
    /// <typeparam name="T">目标类型。</typeparam>
    /// <param name="Json">JSON 文本（任意对象，内部取其字符串形式）。</param>
    /// <returns>反序列化结果。</returns>
    public static T? ToObject<T>(this object? Json)
    {
        return Json == null ? default(T) : JsonConvert.DeserializeObject<T>(Json.ObjToString());
    }
}
