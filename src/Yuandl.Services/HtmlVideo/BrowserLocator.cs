// 【模块】src/Yuandl.Services/HtmlVideo/BrowserLocator.cs
// 【前端入口】经宿主桥接 NativeBridge.HtmlVideo 暴露 —— 前端 hostApi.htmlVideo.probe（Yuandl.Web/src/api/host.ts）
// 【调用链】页面 .vue → hostApi.htmlVideo.start → HtmlVideoSession → 本文件解析浏览器路径并起无头进程
using System.IO;

namespace Yuandl.Services.HtmlVideo;

/// <summary>
/// 定位可用于无头渲染的 Chromium 系浏览器（Chrome / Edge）。
/// </summary>
/// <remarks>
/// <para>
/// HTML 转视频的第一步是让浏览器把动画逐帧吐出来，依赖 CDP 的 <c>Page.startScreencast</c>；
/// 该协议要求浏览器以 <c>--remote-debugging-port</c> 启动，而宿主内嵌的 WebView2 不对外暴露调试端口，
/// 因此必须另起一个独立的浏览器进程。
/// </para>
/// <para>
/// <b>探测顺序</b>：环境变量 <c>YUANDL_CHROME</c> → 配置 <c>Chrome</c> 段 → 常见安装路径
/// （Program Files / Program Files (x86) / LocalAppData 下的 Chrome 与 Edge）。
/// 全部未命中返回 <see langword="null"/>，由页面提示用户手工指定。
/// </para>
/// </remarks>
internal static class BrowserLocator
{
    /// <summary>
    /// Chrome 相对安装路径（相对三个系统目录）。
    /// </summary>
    private const string ChromeRelative = @"Google\Chrome\Application\chrome.exe";

    /// <summary>
    /// Edge 相对安装路径（相对两个 Program Files 目录）。
    /// </summary>
    private const string EdgeRelative = @"Microsoft\Edge\Application\msedge.exe";

    /// <summary>
    /// 按优先级解析可用的浏览器可执行文件。
    /// </summary>
    /// <param name="browserPath">解析结果：命中的绝对路径；失败时为空串。</param>
    /// <returns>命中可执行文件时返回 <c>true</c>。</returns>
    public static bool TryResolve(out string browserPath)
    {
        browserPath = Resolve() ?? string.Empty;
        return browserPath.Length > 0;
    }

    /// <summary>
    /// 解析可用的浏览器可执行文件绝对路径。
    /// </summary>
    /// <returns>命中的 chrome.exe / msedge.exe 绝对路径；全部候选都不存在时为 <see langword="null"/>。</returns>
    public static string? Resolve()
    {
        foreach (string candidate in Candidates())
        {
            if (IsUsable(candidate))
            {
                return Path.GetFullPath(candidate);
            }
        }

        return null;
    }

    /// <summary>
    /// 列出全部候选路径（环境变量 → 配置 → 各安装根目录）。
    /// </summary>
    /// <returns>候选路径序列，可能含空项，调用方需自行判存在。</returns>
    private static IEnumerable<string> Candidates()
    {
        string? fromEnv = Environment.GetEnvironmentVariable("YUANDL_CHROME");
        if (!string.IsNullOrWhiteSpace(fromEnv))
        {
            yield return fromEnv;
        }

        string? fromConfig = Config.AppSettingsFile.ReadPathValue("Chrome");
        if (!string.IsNullOrWhiteSpace(fromConfig))
        {
            yield return fromConfig;
        }

        string[] programRoots =
        [
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
        ];

        foreach (string root in programRoots)
        {
            if (string.IsNullOrWhiteSpace(root))
            {
                continue;
            }

            yield return Path.Combine(root, ChromeRelative);
            yield return Path.Combine(root, EdgeRelative);
        }

        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!string.IsNullOrWhiteSpace(localAppData))
        {
            yield return Path.Combine(localAppData, ChromeRelative);
        }
    }

    /// <summary>
    /// 判断候选路径是否非空且文件真实存在。
    /// </summary>
    /// <param name="path">候选可执行文件路径，可为空。</param>
    /// <returns>非空且文件存在时为 <c>true</c>。</returns>
    private static bool IsUsable(string? path) =>
        !string.IsNullOrWhiteSpace(path) && File.Exists(path);
}
