// 【模块】src/Yuandl.Services/Network/LegacyInput.cs
// 【前端入口】经宿主桥接 NativeBridge.Mqtt、NativeBridge.Socket 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
using System.Globalization;

namespace Yuandl.Services.Network;

/// <summary>
/// 输入校验 / 转换的宽松语义实现（Socket 与 MQTT 两侧共用）。
/// </summary>
/// <remarks>
/// 前端传来的值经 JSON 桥接后可能出现 <c>"undefined"</c> 等字面量，
/// 而这里的扩展方法带有若干非显式语义（把 <c>"undefined"</c> 也当空、解析失败一律回落为 0），
/// 调用方依赖这些语义，不能换成 .NET 常规写法。
/// </remarks>
internal static class LegacyInput
{
    /// <summary>
    /// 判空：<c>null</c> / 空串 / <c>"undefined"</c> / <c>"null"</c> / <c>"{}"</c> / 纯空白
    /// **全部**视为空。
    /// </summary>
    /// <param name="value">待判定文本。</param>
    /// <returns>命中任一空值形态返回 <c>true</c>。</returns>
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
    /// 转整数：空值或无法解析时返回默认值 <paramref name="fallback"/>。
    /// </summary>
    /// <param name="text">待转换文本。</param>
    /// <param name="fallback">解析失败时的回落值（默认 0）。</param>
    /// <returns>解析出的整数；空值或格式非法时返回 <paramref name="fallback"/>。</returns>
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
