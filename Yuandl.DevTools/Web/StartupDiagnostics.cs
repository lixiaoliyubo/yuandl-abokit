using System.IO;

namespace Yuandl.DevTools.Web;

/// <summary>
/// 启动诊断日志（阶段 0 排障用）。
/// </summary>
/// <remarks>
/// 启动链路涉及"环境预热 → 控件初始化 → 宿主对象注入 → 导航 → 渲染"多个阶段，
/// 且失败点往往只体现在界面（兜底面板）上，命令行看不到。这里把关键节点落到
/// <c>startup-status.txt</c>（与可执行文件同目录），便于定位问题。
/// <para>
/// 诊断写入失败一律吞掉，绝不影响应用本身。
/// </para>
/// </remarks>
internal static class StartupDiagnostics
{
    private static readonly object Gate = new();

    private static readonly string LogPath =
        Path.Combine(AppContext.BaseDirectory, "startup-status.txt");

    /// <summary>开始新一轮启动记录（覆盖上一次）。</summary>
    public static void Start(string header)
    {
        try
        {
            File.WriteAllText(LogPath, $"{header}{Environment.NewLine}");
        }
        catch
        {
            // 忽略：诊断失败不应影响应用
        }
    }

    /// <summary>追加一行记录。</summary>
    public static void Write(string message)
    {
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
