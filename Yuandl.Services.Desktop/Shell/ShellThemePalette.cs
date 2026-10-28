using System.Windows;
using System.Windows.Media;

namespace Yuandl.Services.Desktop.Shell;

/// <summary>
/// 原生壳配色表（四套主题，与前端 <c>_themes.scss</c> 同源）。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么需要它</b>：原生区域（标题栏 / 窗口按钮 / 骨架屏 / 错误兜底页）的画笔写在
/// <c>App.xaml</c> 里，是**硬编码的一套暗色**，前端切主题影响不到它们。
/// 用户切到「浅色」后右边变白、左边/顶部仍是深灰 —— 这是视觉不一致最刺眼的来源。
/// 本类把各套主题的色值集中一处，供 <see cref="Apply"/> 在运行时替换资源字典里的画笔。
/// </para>
/// <para>
/// 🔴 <b>键名必须与 <c>App.xaml</c> 里定义的 <c>x:Key</c> 完全一致</b>。
/// XAML 侧的引用必须用 <c>{DynamicResource ...}</c>（画笔键 + 样式内部均如此）——
/// <c>StaticResource</c> 会在解析时固化画笔**实例引用**，运行时替换字典项不会传播过去，
/// 表现为"换了主题但界面没变"。这是本次已实测踩过的坑。
/// </para>
/// <para>
/// ⚠️ <b>各套主题的色值必须与前端 <c>_themes.scss</c> 成对维护</b>。
/// 前端改了 <c>--el-bg-color</c> / <c>--el-text-color-primary</c> 等，
/// 这里要同步改对应项，否则原生与前端之间会出现一条可见的色差缝。
/// 色值取自：<c>--el-bg-color-page</c>（窗口底）/ <c>--yd-aside-bg</c>（侧栏）/
/// <c>--el-bg-color-overlay</c>（骨架块）/ <c>--el-border-color</c>（分隔线）/
/// <c>--el-color-primary</c>（强调）/ <c>--el-text-color-primary|regular|secondary</c>（文本三级）。
/// </para>
/// <para>
/// 🔴 新增主题时，除本类外还要同步 <c>MainWindow.ResolveWebViewBackground</c>
/// （WebView2 首帧底色）与 <c>MainWindow</c> 的明暗判定（决定 DWM 边框线明暗）。
/// </para>
/// </remarks>
internal static class ShellThemePalette
{
    /// <summary>
    /// 一套主题的完整画笔色值。键与 <c>App.xaml</c> 的 <c>x:Key</c> 一一对应。
    /// </summary>
    /// <param name="ShellBackground">
    /// 窗口底 / 标题栏底（<c>ShellBackgroundBrush</c>）
    /// </param>
    /// <param name="SidebarBackground">
    /// 侧边栏底（<c>SidebarBackgroundBrush</c>）
    /// </param>
    /// <param name="PanelBackground">
    /// 内容区兜底底（<c>PanelBackgroundBrush</c>）
    /// </param>
    /// <param name="BorderSoft">
    /// 容器级分隔线（<c>BorderSoftBrush</c>）
    /// </param>
    /// <param name="Accent">
    /// 强调色（<c>AccentBrush</c>）
    /// </param>
    /// <param name="TextPrimary">
    /// 主文本（<c>TextPrimaryBrush</c>）
    /// </param>
    /// <param name="TextRegular">
    /// 常规文本（<c>TextRegularBrush</c>）
    /// </param>
    /// <param name="TextSecondary">
    /// 次要文本（<c>TextSecondaryBrush</c>）
    /// </param>
    /// <param name="SkeletonBlock">
    /// 骨架屏色块（<c>SkeletonBlockBrush</c>）
    /// </param>
    /// <param name="CaptionHover">
    /// 标题栏窗口按钮悬停底（<c>CaptionHoverBrush</c>）
    /// </param>
    /// <param name="CaptionPressed">
    /// 标题栏窗口按钮按下底（<c>CaptionPressedBrush</c>）
    /// </param>
    private sealed record Palette(
        string ShellBackground,
        string SidebarBackground,
        string PanelBackground,
        string BorderSoft,
        string Accent,
        string TextPrimary,
        string TextRegular,
        string TextSecondary,
        string SkeletonBlock,
        string CaptionHover,
        string CaptionPressed);

    /// <summary>
    /// 暗色（默认，与前端 <c>html.dark</c> 段一致）。
    /// </summary>
    private static readonly Palette Dark = new(
        ShellBackground: "#0A0B0C",
        SidebarBackground: "#1D1E1F",
        PanelBackground: "#0A0B0C",
        BorderSoft: "#2E3135",
        Accent: "#4C8DF7",
        TextPrimary: "#F2F4F6",
        TextRegular: "#D6D9DD",
        TextSecondary: "#A3A7AE",
        SkeletonBlock: "#2A2A2C",
        CaptionHover: "#2B2C2F",
        CaptionPressed: "#3A3B3F");

    /// <summary>
    /// 浅色（与前端 <c>:root</c> 段一致）。
    /// </summary>
    /// <remarks>
    /// 🔴 底色要同时贴近前端**页眉**（≈#FAFBFC）与**页面边缘的 Mica 基色**
    ///    （#ECEEF3 起步的渐变，实际边缘约 #F2F3F6）：
    /// 内容区四周留了 4px 的窗口缩放热区（WebView2 是子 HWND，边缘拖拽只能靠 WPF
    /// 这一圈像素应答 WM_NCHITTEST），这圈由本画笔填充 ——
    /// 取两者的中间值，四边都不会出现「前端没铺满」的色带。
    /// </remarks>
    private static readonly Palette Light = new(
        ShellBackground: "#F6F7FA",
        SidebarBackground: "#F7FAFF",
        PanelBackground: "#F6F7FA",
        BorderSoft: "#DDE1E6",
        Accent: "#2E6BE6",
        TextPrimary: "#17191C",
        TextRegular: "#3F444B",
        TextSecondary: "#6B7078",
        SkeletonBlock: "#E3E6EC",
        CaptionHover: "#E4E8EC",
        CaptionPressed: "#D8DDE3");

    /// <summary>
    /// 青灰夜景（与前端 <c>html[data-yd-theme='custom']</c> 段一致）。
    /// </summary>
    private static readonly Palette Custom = new(
        ShellBackground: "#12161A",
        SidebarBackground: "#1C2329",
        PanelBackground: "#12161A",
        BorderSoft: "#2C353C",
        Accent: "#58A0FF",
        TextPrimary: "#E8EEF2",
        TextRegular: "#C2CDD4",
        TextSecondary: "#8C9AA3",
        SkeletonBlock: "#2C353C",
        CaptionHover: "#262F36",
        CaptionPressed: "#303B43");

    /// <summary>
    /// 金秋龙狮（与前端 <c>html[data-yd-theme='jinqiu']</c> 段一致；浅色系）。
    /// </summary>
    /// <remarks>
    /// 取色锚点见前端 <c>_themes.scss</c> 的 Jinqiu 段（源：WorkBuddy 皮肤「激战金秋·龙狮城 v10」）。
    /// 🔴 这是本项目第一套<b>非默认的浅色</b>配色 ——
    /// 明暗判定不能再写"是不是 light"，否则标题栏/骨架屏会走暗色分支（见 <c>MainWindow</c>）。
    /// </remarks>
    private static readonly Palette Jinqiu = new(
        ShellBackground: "#F5F9FF",
        SidebarBackground: "#ECF3FF",
        PanelBackground: "#F5F9FF",
        BorderSoft: "#DCE8FF",
        Accent: "#3966AC",
        TextPrimary: "#0F2A52",
        TextRegular: "#33507C",
        TextSecondary: "#5B7396",
        SkeletonBlock: "#E6EFFF",
        CaptionHover: "#E1ECFD",
        CaptionPressed: "#D4E3FB");

    /// <summary>
    /// 当前已套用的主题名（未套用时是 <see cref="ShellThemePreference.DefaultTheme"/>）。
    /// </summary>
    /// <remarks>
    /// <see cref="App.OnStartup"/> 会在**窗口创建之前**从 appsettings 恢复并 <see cref="Apply"/>，
    /// 因此 MainWindow 构造时读它拿到的就是"用户上次离开时的主题"——
    /// 骨架屏、<c>WebView2.DefaultBackgroundColor</c>、DWM 边框明暗都在第一帧就画对。
    /// </remarks>
    public static string CurrentTheme { get; private set; } = ShellThemePreference.DefaultTheme;

    /// <summary>
    /// 按主题名应用配色。未知主题名回退到暗色（与前端默认值一致）。
    /// </summary>
    /// <param name="theme">
    /// 主题名：<c>light</c> / <c>dark</c> / <c>custom</c> / <c>jinqiu</c>。
    /// </param>
    /// <returns>
    /// 是否识别了主题名（<see langword="false"/> 表示走了回退分支）。
    /// </returns>
    /// <remarks>
    /// 🔴 必须在 UI 线程调用（改 <see cref="Application.Resources"/> 是 UI 线程占有的）。
    /// </remarks>
    public static bool Apply(string? theme)
    {
        // 先归一化：Apply 既接前端上报值也接 appsettings 恢复值，两处都不保证已归一
        string normalized = theme?.Trim().ToLowerInvariant() ?? string.Empty;
        Palette? palette = normalized switch
        {
            "light" => Light,
            "custom" => Custom,
            "jinqiu" => Jinqiu,
            "dark" => Dark,
            _ => null,
        };

        if (Application.Current is not { } app)
        {
            return false;
        }

        Palette target = palette ?? Dark;
        ResourceDictionary resources = app.Resources;

        resources["ShellBackgroundBrush"] = Frozen(target.ShellBackground);
        resources["SidebarBackgroundBrush"] = Frozen(target.SidebarBackground);
        resources["PanelBackgroundBrush"] = Frozen(target.PanelBackground);
        resources["BorderSoftBrush"] = Frozen(target.BorderSoft);
        resources["AccentBrush"] = Frozen(target.Accent);
        resources["TextPrimaryBrush"] = Frozen(target.TextPrimary);
        resources["TextRegularBrush"] = Frozen(target.TextRegular);
        resources["TextSecondaryBrush"] = Frozen(target.TextSecondary);
        resources["SkeletonBlockBrush"] = Frozen(target.SkeletonBlock);
        resources["CaptionHoverBrush"] = Frozen(target.CaptionHover);
        resources["CaptionPressedBrush"] = Frozen(target.CaptionPressed);

        // 只在识别成功时更新：未知主题名走了回退分支，不应污染"当前主题"记录
        if (palette is not null)
        {
            CurrentTheme = normalized;
        }

        return palette is not null;
    }

    /// <summary>
    /// 造一个已冻结（<c>Freeze()</c>）的画笔。
    /// </summary>
    /// <remarks>
    /// 冻结有两个好处：① 跨线程只读安全；② WPF 可跳过变更通知的开销。
    /// 这些画笔一旦替换就不再改动（换主题是整体换新实例），故冻结是安全的。
    /// </remarks>
    private static SolidColorBrush Frozen(string hex)
    {
        SolidColorBrush brush = new((Color)ColorConverter.ConvertFromString(hex)!);
        brush.Freeze();
        return brush;
    }
}
