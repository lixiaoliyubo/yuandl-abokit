// 【模块】Yuandl.DevTools/Web/StartupDiagnostics.cs
// 【前端入口】经宿主桥接 HostEventHub、NativeBridge.Home、NativeBridge.Settings、NativeBridge.Gif 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
using System.IO;
using Yuandl.Common.Logging;

namespace Yuandl.DevTools.Web;

/// <summary>
/// 启动诊断日志（阶段 0 排障用）。
/// </summary>
/// <remarks>
/// 启动链路涉及"环境预热 → 控件初始化 → 宿主对象注入 → 导航 → 渲染"多个阶段，
/// 且失败点往往只体现在界面（兜底面板）上，命令行看不到。
/// <para>
/// <b>双写（方案第 17 条）</b>：既写 NLog（按天滚动的 logs/yyyy-MM-dd.log），
/// 也继续写 <c>startup-status.txt</c> —— 后者是"本次启动的一段连续记录"，
/// WebView2 起不来时用户只需打开这一个文件，不必在多天日志里翻。
/// </para>
/// <para>
/// 诊断写入失败一律吞掉，绝不影响应用本身。
/// </para>
/// </remarks>
internal static class StartupDiagnostics
{
    private static readonly object Gate = new();

    private static readonly string LogPath =
        Path.Combine(AppContext.BaseDirectory, "startup-status.txt");

    /// <summary>
    /// 诊断开关是否开启（设置页「记录诊断日志」，读 <c>App.enableDiagnostics</c>）。
    /// </summary>
    /// <returns>开启或读不到配置时回 <see langword="true"/>（诊断默认开，坏了才有人看得见）。</returns>
    /// <remarks>
    /// 🔴 此前该开关只有前端在保存、宿主从不读取 —— 关掉后 <c>startup-status.txt</c> 与
    /// <c>bridge-diag.log</c> 照写不误（2026-11-14 用户反馈"设置不生效"时发现）。
    /// 每次写入都现读：设置页改完立刻生效，不做进程内缓存。
    /// </remarks>
    public static bool IsEnabled() =>
        Yuandl.Services.Config.AppSettingsStore.ReadBoolSwitch("App", "enableDiagnostics", true);

    /// <summary>
    /// 开始新一轮启动记录（覆盖上一次）。
    /// </summary>
    /// <param name="header">本轮启动的标题行。</param>
    public static void Start(string header)
    {
        AppLog.Info(header);

        if (!IsEnabled())
        {
            return;
        }

        try
        {
            File.WriteAllText(LogPath, $"{header}{Environment.NewLine}");
        }
        catch
        {
            // 忽略：诊断失败不应影响应用
        }
    }

    /// <summary>
    /// 追加一行记录（同时写 NLog 与启动快照文件）。
    /// </summary>
    /// <param name="message">诊断正文。</param>
    public static void Write(string message)
    {
        AppLog.Info(message);

        if (!IsEnabled())
        {
            return;
        }

        try
        {
            lock (Gate)
            {
                File.AppendAllText(LogPath, $"[{DateTime.Now:HH:mm:ss.fff}] {message}{Environment.NewLine}");
            }
        }
        catch
        {
            // 忽略：诊断失败不应影响应用
        }
    }
}
