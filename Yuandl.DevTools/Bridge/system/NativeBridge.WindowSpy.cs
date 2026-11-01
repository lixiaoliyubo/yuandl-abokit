// 【宿主桥接】Yuandl.DevTools/Bridge/system/NativeBridge.WindowSpy.cs
// 【前端入口】Yuandl.Web/src/api/host.ts —— hostApi.native.*
// 【调用链】页面 .vue → hostApi.<域>.<方法> → invokeDomain → 本文件方法 → Yuandl.Platform / Yuandl.Services 服务层
using System.Globalization;
using Yuandl.Common.Bridge;
using Yuandl.Services.SystemInfo;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>native</c> 域 —— 窗口探测器（#49，Spy++ 简版）。
/// </summary>
/// <remarks>
/// 🔴 <b>句柄一律用字符串传</b>：窗口句柄在 x64 上是 64 位指针，而 JS 的 <c>number</c>
/// 只有 53 位有效精度 —— 直接当数字传会在往返中被静默截断，拿到的句柄查不到窗口，
/// 表现为「点了没反应」。因此前端传 <c>"0x00123456ABCD"</c> 形式的字符串，
/// 这里 <see cref="long.TryParse(string, NumberStyles, IFormatProvider, out long)"/> 解回。
/// </remarks>
public sealed partial class NativeBridge
{
    /// <summary>
    /// 枚举顶层窗口。
    /// </summary>
    /// <param name="optionsJson"><c>{ "includeInvisible": false, "includeNoise": false }</c>（可省略）。</param>
    /// <returns>窗口节点数组。</returns>
    public Task<string> WindowSpyList(string optionsJson)
    {
        try
        {
            WindowSpyListOptions options = ParseOptions(optionsJson);
            IReadOnlyList<WindowNodeInfo> items =
                WindowInspectService.ListTopLevel(options.IncludeInvisible, options.IncludeNoise);
            return Task.FromResult(BridgeResult.OkJson(new { items }));
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJsonFromException("WindowSpyListFailed", ex));
        }
    }

    /// <summary>
    /// 取单个窗口详情。
    /// </summary>
    /// <param name="handleText">窗口句柄（十进制或 <c>0x</c> 十六进制字符串）。</param>
    /// <returns><see cref="WindowDetailInfo"/>；句柄失效时 <c>WindowGone</c>。</returns>
    public Task<string> WindowSpyInspect(string handleText)
    {
        try
        {
            if (!TryParseHandle(handleText, out long handle))
            {
                return Task.FromResult(BridgeResult.FailJson("InvalidHandle", handleText ?? string.Empty));
            }

            WindowDetailInfo? detail = WindowInspectService.Inspect(handle);
            return Task.FromResult(detail is null
                ? BridgeResult.FailJson("WindowGone", handleText ?? string.Empty, "pages.windowSpy.errors.gone")
                : BridgeResult.OkJson(detail));
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJsonFromException("WindowSpyInspectFailed", ex));
        }
    }

    /// <summary>
    /// 展开某窗口的后代（深度优先）。
    /// </summary>
    /// <param name="handleText">窗口句柄。</param>
    /// <param name="maxDepthText">最大深度（1~32，默认 3）。</param>
    /// <returns>节点数组。</returns>
    public Task<string> WindowSpyChildren(string handleText, string maxDepthText)
    {
        try
        {
            if (!TryParseHandle(handleText, out long handle))
            {
                return Task.FromResult(BridgeResult.FailJson("InvalidHandle", handleText ?? string.Empty));
            }

            int depth = int.TryParse(maxDepthText, out int parsed) ? parsed : 3;
            IReadOnlyList<WindowNodeInfo> items = WindowInspectService.ListDescendants(handle, depth);
            return Task.FromResult(BridgeResult.OkJson(new { items }));
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJsonFromException("WindowSpyChildrenFailed", ex));
        }
    }

    /// <summary>
    /// 取屏幕坐标处的窗口（穿透到最内层子窗口）。
    /// </summary>
    /// <param name="xText">屏幕 X。</param>
    /// <param name="yText">屏幕 Y。</param>
    /// <returns><c>{ item }</c>；该处无窗口时 <c>{ item: null }</c>。</returns>
    public Task<string> WindowSpyFromPoint(string xText, string yText)
    {
        try
        {
            if (!int.TryParse(xText, out int x) || !int.TryParse(yText, out int y))
            {
                return Task.FromResult(BridgeResult.FailJson("InvalidParams", $"{xText},{yText}"));
            }

            return Task.FromResult(BridgeResult.OkJson(new { item = WindowInspectService.FromPoint(x, y) }));
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJsonFromException("WindowSpyFromPointFailed", ex));
        }
    }

    /// <summary>
    /// 取当前鼠标位置下的窗口（用户把鼠标移到目标窗口后调用）。
    /// </summary>
    /// <returns><c>{ item }</c>；取不到时 <c>{ item: null }</c>。</returns>
    public Task<string> WindowSpyFromCursor()
    {
        try
        {
            return Task.FromResult(BridgeResult.OkJson(new { item = WindowInspectService.FromCursor() }));
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJsonFromException("WindowSpyFromCursorFailed", ex));
        }
    }

    /// <summary>
    /// 解析句柄文本（支持十进制与 <c>0x</c> 前缀十六进制）。
    /// </summary>
    /// <param name="text">句柄文本。</param>
    /// <param name="handle">解析结果。</param>
    /// <returns>解析出非 0 句柄返回 <c>true</c>；文本为空或格式非法返回 <c>false</c>。</returns>
    private static bool TryParseHandle(string? text, out long handle)
    {
        handle = 0;
        string value = (text ?? string.Empty).Trim();
        if (value.Length == 0)
        {
            return false;
        }

        if (value.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            return long.TryParse(value[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out handle)
                && handle != 0;
        }

        return long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out handle) && handle != 0;
    }

    /// <summary>
    /// 解析列表选项（缺省即「排除不可见、排除噪声」）。
    /// </summary>
    /// <param name="optionsJson">JSON 选项。</param>
    /// <returns>解析出的选项；空白或解析失败时返回「两项均为 false」的默认值。</returns>
    private static WindowSpyListOptions ParseOptions(string? optionsJson)
    {
        if (string.IsNullOrWhiteSpace(optionsJson))
        {
            return new WindowSpyListOptions(false, false);
        }

        try
        {
            return BridgeJson.Deserialize<WindowSpyListOptions>(optionsJson) ?? new WindowSpyListOptions(false, false);
        }
        catch (Exception)
        {
            // 选项坏了不该让整页失败：退回默认口径
            return new WindowSpyListOptions(false, false);
        }
    }
}

/// <summary>
/// 顶层窗口枚举选项。
/// </summary>
/// <param name="IncludeInvisible">是否包含不可见窗口。</param>
/// <param name="IncludeNoise">是否包含 IME / 钩子类噪声窗口。</param>
/// <returns>构造出的枚举选项；两项均为 <c>false</c> 即默认口径（只列可见、非噪声窗口）。</returns>
public sealed record WindowSpyListOptions(bool IncludeInvisible, bool IncludeNoise);
