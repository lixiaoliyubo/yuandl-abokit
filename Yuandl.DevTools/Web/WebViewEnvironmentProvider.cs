// 【模块】Yuandl.DevTools/Web/WebViewEnvironmentProvider.cs
// 【前端入口】经宿主桥接 ShellBridge 暴露 —— 前端 hostApi.shell.*（Yuandl.Web/src/api/host.ts）
using System.IO;
using Microsoft.Web.WebView2.Core;

namespace Yuandl.DevTools.Web;

/// <summary>
/// WebView2 运行环境提供器。
/// </summary>
/// <remarks>
/// 承担方案 §4.2 的两条策略：
/// <list type="bullet">
///   <item><b>策略 3 环境预热</b>：<see cref="Preheat"/> 在窗口创建前发起，
///         把"拉起 msedgewebview2 进程树 + 初始化用户数据目录"这段最耗时的 IO 提前；</item>
///   <item><b>策略 5 固定 UserDataFolder</b>：程序安装在 <c>Program Files</c> 下时，
///         默认位置不可写，必须显式指向 <c>%LOCALAPPDATA%</c>。</item>
/// </list>
/// 单例通过 <see cref="Lazy{T}"/> 保证只创建一次；进程内所有 WebView2 控件共享同一环境
/// （也就共享同一浏览器进程，多窗口打开更快）。
/// </remarks>
internal static class WebViewEnvironmentProvider
{
    /// <summary>
    /// 可选：远程调试端口的环境变量名。
    /// 设置后（如 <c>set YUANDL_WEBVIEW2_DEBUG_PORT=9222</c>）启用 WebView2 的 CDP 远程调试，
    /// 可用浏览器打开 <c>http://127.0.0.1:9222</c> 直接调试前端，或用脚本做自动化验证。
    /// 不设置则完全关闭，不影响发布形态。
    /// </summary>
    private const string DebugPortEnvironmentVariable = "YUANDL_WEBVIEW2_DEBUG_PORT";

    /// <summary>
    /// 可选：用户数据目录覆盖的环境变量名。
    /// 默认目录在 <c>%LOCALAPPDATA%\Yuandl.DevTools\WebView2</c>，同一台机器上已被正在运行的主实例
    /// 占用时，第二个实例（隔离配置的验证实例）建 controller 会抛 <c>0x8007139F</c>（状态不正确）。
    /// 设置 <c>YUANDL_WEBVIEW2_USER_DATA=&lt;目录&gt;</c> 可让验证实例独立一份，与主实例并行不冲突。
    /// 不设置则完全走默认目录，不影响发布形态。
    /// </summary>
    private const string UserDataFolderEnvironmentVariable = "YUANDL_WEBVIEW2_USER_DATA";

    /// <summary>
    /// 延迟创建的 WebView2 环境任务，保证进程内只初始化一次。
    /// </summary>
    private static readonly Lazy<Task<CoreWebView2Environment>> LazyEnvironment = new(CreateAsync);

    /// <summary>
    /// 已解析的调试端口；<see langword="null"/> 表示不开启。
    /// </summary>
    private static string? _debugPort;

    /// <summary>
    /// 解析可选的调试配置。<b>须在 <see cref="Preheat"/> 之前调用</b>。
    /// </summary>
    /// <param name="args">命令行参数，支持 <c>--webview2-debug-port=9222</c>；未给出时回退到环境变量。</param>
    public static void ConfigureFrom(string[] args)
    {
        const string prefix = "--webview2-debug-port=";

        string? fromArguments = null;
        foreach (string argument in args)
        {
            if (argument.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                fromArguments = argument[prefix.Length..].Trim();
                break;
            }
        }

        _debugPort = string.IsNullOrWhiteSpace(fromArguments)
            ? Environment.GetEnvironmentVariable(DebugPortEnvironmentVariable)
            : fromArguments;
    }

    /// <summary>
    /// 用户数据目录：默认 <c>%LOCALAPPDATA%\Yuandl.DevTools\WebView2</c>，
    /// 可由 <c>YUANDL_WEBVIEW2_USER_DATA</c> 覆盖（仅用于并行跑隔离验证实例）。
    /// </summary>
    public static string UserDataFolder { get; } = ResolveUserDataFolder();

    /// <summary>
    /// 解析用户数据目录：环境变量覆盖优先，否则用 <c>%LOCALAPPDATA%\Yuandl.DevTools\WebView2</c>。
    /// </summary>
    /// <returns>用户数据目录绝对路径。</returns>
    private static string ResolveUserDataFolder()
    {
        string? overridden = Environment
            .GetEnvironmentVariable(UserDataFolderEnvironmentVariable)?
            .Trim();

        return string.IsNullOrEmpty(overridden)
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Yuandl.DevTools",
                "WebView2")
            : Path.GetFullPath(overridden);
    }

    /// <summary>
    /// 后台预热：**不等待**，仅触发创建流程。
    /// 必须在 UI 线程之外尽早调用，且绝不能在首帧渲染前 await。
    /// </summary>
    public static void Preheat() => _ = LazyEnvironment.Value;

    /// <summary>
    /// 获取（或等待）已预热的环境实例。
    /// </summary>
    /// <returns>WebView2 环境；创建失败时任务以异常结束。</returns>
    public static Task<CoreWebView2Environment> GetAsync() => LazyEnvironment.Value;

    /// <summary>
    /// 创建 WebView2 环境：建用户数据目录并按需开启 CDP 远程调试。
    /// </summary>
    /// <returns>创建中的环境任务。</returns>
    private static Task<CoreWebView2Environment> CreateAsync()
    {
        Directory.CreateDirectory(UserDataFolder);

        CoreWebView2EnvironmentOptions options = new()
        {
            // 与前端 <meta charset="utf-8"> 保持一致，避免中文界面出现字体回退差异
            Language = "zh-CN",
        };

        // 仅当显式指定（命令行参数或环境变量）时开启 CDP 远程调试（开发/排查用）
        if (!string.IsNullOrWhiteSpace(_debugPort))
        {
            // remote-allow-origins 是 Chrome 111+ 对 CDP WebSocket 的 Origin 校验要求，
            // 不加的话非浏览器客户端（脚本）连不上。
            options.AdditionalBrowserArguments =
                $"--remote-debugging-port={_debugPort} --remote-allow-origins=*";
        }

        StartupDiagnostics.Write(
            $"CreateAsync: userDataFolder = {UserDataFolder}；debugPort = {_debugPort ?? "(无)"}");

        try
        {
            return CoreWebView2Environment.CreateAsync(
                browserExecutableFolder: null,
                userDataFolder: UserDataFolder,
                options: options);
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write($"【环境创建失败】{ex}");
            throw;
        }
    }
}
