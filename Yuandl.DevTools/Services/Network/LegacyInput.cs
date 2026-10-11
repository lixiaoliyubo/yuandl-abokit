using System.Globalization;

namespace Yuandl.DevTools.Services.Network;

/// <summary>
/// 旧工程输入校验 / 转换语义的等价实现（Socket 与 MQTT 两侧共用）。
/// </summary>
/// <remarks>
/// 旧页面把「用户输入的字符串」直接交给扩展方法处理，而这些扩展方法带有若干非显式语义
/// （把 <c>"undefined"</c> 也当空、解析失败一律回落为 0）。前端传来的值经 JSON 桥接后
/// 仍可能出现这些字面量，故必须原样保留语义，不能换成 .NET 常规写法。
/// </remarks>
internal static class LegacyInput
{
    /// <summary>
    /// 转录 <c>Yuandl.Common.Helper.ConvertHelper.IsNullOrEmpty</c>。
    /// </summary>
    /// <remarks>
    /// 旧实现把 <c>null</c> / 空串 / <c>"undefined"</c> / <c>"null"</c> / <c>"{}"</c> / 纯空白
    /// **全部**视为空。
    /// </remarks>
    public static bool IsNullOrEmpty(string? value)
    {
        if (value is null)
        {
            return true;
        }

        return value.Length == 0
            || value == "undefined"
            || value == "null"
            || value == "{}"
            || string.IsNullOrWhiteSpace(value);
    }

    /// <summary>
    /// 转录 <c>ConvertHelper.ToInt32(this object? obj, int value = 0)</c>：
    /// 空值或无法解析时返回默认值 <paramref name="fallback"/>。
    /// </summary>
    /// <param name="text">待转换文本。</param>
    /// <param name="fallback">解析失败时的回落值（旧实现默认 0）。</param>
    public static int ToInt32(string? text, int fallback = 0)
    {
        if (IsNullOrEmpty(text))
        {
            return fallback;
        }

        return int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)
            ? value
            : fallback;
    }
}
