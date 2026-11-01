// 【模块】Yuandl.Services.Desktop/Shell/ShellThemePreference.cs
// 【性质】桌面辅助服务（宿主 WPF 侧专用）
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using Yuandl.Services.Config;

namespace Yuandl.Services.Desktop.Shell;

/// <summary>
/// 壳主题的**宿主侧持久化**（<c>appsettings.json</c> 的 <c>App.Theme</c>）。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么宿主也要记一份</b>：主题的权威来源在前端 <c>localStorage</c>，但宿主在
/// **WebView2 加载完成之前**就要把原生骨架屏、<c>WebView2.DefaultBackgroundColor</c>
/// 和 DWM 边框线的明暗画对 —— 那时前端还没跑起来，宿主读不到 localStorage。
/// 不记这一份，浅色主题用户每次启动都会先看约 400ms 的暗色骨架屏再跳成浅色
/// （实测 <c>tools/probe-startup-flash.py</c>：窗口出现 → 主题上报之间是一块暗板）。
/// </para>
/// <para>
/// <b>同步方向</b>：前端 <c>theme.changed</c> → 宿主套用 <see cref="ShellThemePalette"/> 并落盘。
/// 两边短暂不一致只影响"下一次启动的第一帧"，且前端挂载后会立刻上报真实主题，最多错一次就自愈。
/// </para>
/// </remarks>
internal static class ShellThemePreference
{
    /// <summary>
    /// 与前端 <c>stores/theme.ts</c> 的合法主题名保持一致（auto 在前端已被解析成具体值才上报）。
    /// </summary>
    private static readonly HashSet<string> KnownThemes = new(StringComparer.OrdinalIgnoreCase)
    {
        "light", "dark", "custom", "jinqiu",
    };

    /// <summary>
    /// 配置键（<c>App.Theme</c>）。App 段在 <see cref="AppSettingsStore"/> 的可写白名单里。
    /// </summary>
    private const string Section = "App";
    private const string Key = "Theme";

    /// <summary>
    /// 未持久化任何主题时的默认值（与前端 <c>index.html</c> 的 DEFAULT_THEME 一致）。
    /// </summary>
    public const string DefaultTheme = "light";

    /// <summary>
    /// 读取持久化主题；没有记录或值非法时回 <see cref="DefaultTheme"/>。
    /// </summary>
    /// <remarks>
    /// 启动早期就要用（窗口创建之前），因此直接走 <see cref="AppSettingsStore.ReadTree"/>，
    /// 不依赖任何可变状态；文件缺失 / JSON 损坏时静默回默认值，绝不阻断启动。
    /// </remarks>
    /// <returns>持久化的主题名；没有记录或值非法时返回 <see cref="DefaultTheme"/>。</returns>
    public static string Load()
    {
        JsonNode? node = AppSettingsStore.ReadSection(Section)?[Key];
        string? theme = node?.GetValue<string>();
        return theme is not null && KnownThemes.Contains(theme) ? theme : DefaultTheme;
    }

    /// <summary>
    /// 持久化主题（主题变化时调用）。
    /// </summary>
    /// <remarks>
    /// 🔴 值未变化时**不落盘**：前端启动时会连发两次 <c>theme.changed</c>（主题初始化 + 挂载确认），
    /// 不加这道闸就是每次启动写两次盘。任何异常都吞掉 —— 持久化失败只影响下一次启动的首帧配色，
    /// 不值得为它打断本次启动。
    /// </remarks>
    /// <param name="theme">要持久化的主题名（须是 <see cref="KnownThemes"/> 内的合法值）。</param>
    public static void Save(string theme)
    {
        if (!KnownThemes.Contains(theme) || string.Equals(theme, Load(), StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        try
        {
            var patch = new JsonObject
            {
                [Section] = new JsonObject { [Key] = theme },
            };
            AppSettingsStore.Merge(patch.ToJsonString());
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException or UnauthorizedAccessException)
        {
            AppLog.Info($"【主题持久化失败】{ex.GetType().Name}: {ex.Message}");
        }
    }
}
