// 【模块】src/Yuandl.Services/HtmlVideo/HeadlessBrowser.cs
// 【前端入口】无直接前端入口 —— 由 HtmlVideoSession 内部持有
// 【调用链】HtmlVideoSession → 本文件启动 chrome --headless 并等调试端口就绪 → CdpConnection
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace Yuandl.Services.HtmlVideo;

/// <summary>
/// 一次性的无头浏览器实例：独占临时配置目录与调试端口，用完即杀。
/// </summary>
/// <remarks>
/// <para>
/// <b>每个渲染任务一个实例</b>。共用一个浏览器会让多个页面的 screencast 帧混在同一个连接上，
/// 无法按任务区分；而且某个页面崩溃会连带拖垮其它任务。
/// </para>
/// <para>
/// 🔴 <b>必须给独立 <c>--user-data-dir</c></b>：否则新进程会连到用户已开的 Chrome 上，
/// <c>/json/list</c> 拿到的是别人的标签页，抓帧抓到一片空白 —— 且不报任何错。
/// </para>
/// <para>
/// 🔴 <b>必须关掉后台节流</b>：<c>--disable-background-timer-throttling</c> 等三个开关缺一不可，
/// 否则窗口不可见时 <c>setTimeout</c>/<c>requestAnimationFrame</c> 被降频到 1Hz，动画时间轴直接错乱。
/// </para>
/// </remarks>
internal sealed class HeadlessBrowser : IAsyncDisposable
{
    /// <summary>
    /// 等待调试端口就绪的最长时间。
    /// </summary>
    private static readonly TimeSpan StartupTimeout = TimeSpan.FromSeconds(20);

    /// <summary>
    /// 浏览器进程。
    /// </summary>
    private readonly Process _process;

    /// <summary>
    /// 本次实例独占的临时配置目录。
    /// </summary>
    private readonly string _userDataDir;

    /// <summary>
    /// 标准错误尾部（浏览器崩溃时用于诊断）。
    /// </summary>
    private readonly StringBuilder _stderr = new();

    /// <summary>
    /// 已建立的 CDP 连接。
    /// </summary>
    public CdpConnection Cdp { get; }

    /// <summary>
    /// 本次实例使用的调试端口。
    /// </summary>
    public int Port { get; }

    /// <summary>
    /// 构造已就绪的浏览器实例（仅由 <see cref="LaunchAsync"/> 调用）。
    /// </summary>
    /// <param name="process">已启动的浏览器进程。</param>
    /// <param name="userDataDir">临时配置目录。</param>
    /// <param name="port">调试端口。</param>
    /// <param name="cdp">已连接的 CDP 会话。</param>
    private HeadlessBrowser(Process process, string userDataDir, int port, CdpConnection cdp)
    {
        _process = process;
        _userDataDir = userDataDir;
        Port = port;
        Cdp = cdp;
    }

    /// <summary>
    /// 启动无头浏览器并等待 CDP 可用。
    /// </summary>
    /// <param name="browserPath">chrome.exe / msedge.exe 的绝对路径。</param>
    /// <param name="width">视口宽度（像素）。</param>
    /// <param name="height">视口高度（像素）。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>已连接的可释放实例。</returns>
    public static async Task<HeadlessBrowser> LaunchAsync(
        string browserPath,
        int width,
        int height,
        CancellationToken cancellationToken)
    {
        int port = PickFreePort();
        string userDataDir = Path.Combine(Path.GetTempPath(), $"yd-htmlvideo-{Guid.NewGuid():N}");
        Directory.CreateDirectory(userDataDir);

        var psi = new ProcessStartInfo
        {
            FileName = browserPath,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            StandardErrorEncoding = Encoding.UTF8,
            StandardOutputEncoding = Encoding.UTF8,
        };

        foreach (string argument in BuildArguments(port, userDataDir, width, height))
        {
            psi.ArgumentList.Add(argument);
        }

        var process = new Process { StartInfo = psi };
        var browser = new HeadlessBrowser(process, userDataDir, port, cdp: null!);
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is null)
            {
                return;
            }

            lock (browser._stderr)
            {
                if (browser._stderr.Length < 4096)
                {
                    browser._stderr.AppendLine(e.Data);
                }
            }
        };

        process.Start();
        process.BeginErrorReadLine();
        process.BeginOutputReadLine();

        try
        {
            string? webSocketUrl = await WaitForPageTargetAsync(port, cancellationToken).ConfigureAwait(false);
            if (webSocketUrl is null)
            {
                throw new InvalidOperationException(
                    $"无头浏览器未能在 {StartupTimeout.TotalSeconds:0} 秒内提供调试目标。{browser.ReadStderrTail()}");
            }

            CdpConnection cdp = await CdpConnection.ConnectAsync(webSocketUrl, cancellationToken).ConfigureAwait(false);
            return new HeadlessBrowser(process, userDataDir, port, cdp);
        }
        catch
        {
            browser.KillProcess();
            browser.TryDeleteUserDataDir();
            throw;
        }
    }

    /// <summary>
    /// 关闭 CDP 连接、结束浏览器进程并清理临时目录。
    /// </summary>
    /// <returns>释放完成的任务。</returns>
    public async ValueTask DisposeAsync()
    {
        await Cdp.DisposeAsync().ConfigureAwait(false);
        KillProcess();
        TryDeleteUserDataDir();
    }

    /// <summary>
    /// 组装启动参数。
    /// </summary>
    /// <param name="port">调试端口。</param>
    /// <param name="userDataDir">临时配置目录。</param>
    /// <param name="width">视口宽度。</param>
    /// <param name="height">视口高度。</param>
    /// <returns>不含可执行文件名的参数序列。</returns>
    private static string[] BuildArguments(int port, string userDataDir, int width, int height) =>
    [
        "--headless=new",
        $"--remote-debugging-port={port}",
        "--remote-debugging-address=127.0.0.1",
        $"--user-data-dir={userDataDir}",
        "--hide-scrollbars",
        "--mute-audio",
        $"--window-size={width},{height}",
        "--force-device-scale-factor=1",
        "--autoplay-policy=no-user-gesture-required",
        "--disable-extensions",
        "--disable-background-timer-throttling",
        "--disable-renderer-backgrounding",
        "--disable-backgrounding-occluded-windows",
        "--disable-features=Translate,BackForwardCache",
        "--no-first-run",
        "--no-default-browser-check",
        "about:blank",
    ];

    /// <summary>
    /// 轮询 <c>/json/list</c> 直到出现可用的 page 目标。
    /// </summary>
    /// <param name="port">调试端口。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>目标的 <c>webSocketDebuggerUrl</c>；超时返回 <see langword="null"/>。</returns>
    private static async Task<string?> WaitForPageTargetAsync(int port, CancellationToken cancellationToken)
    {
        // 🔴 显式禁用代理：本机常设 HTTP_PROXY，走代理会连不上 127.0.0.1
        using var handler = new HttpClientHandler { UseProxy = false };
        using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(3) };
        string listUrl = $"http://127.0.0.1:{port}/json/list";

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(StartupTimeout);

        while (!deadline.IsCancellationRequested)
        {
            try
            {
                string json = await http.GetStringAsync(listUrl, deadline.Token).ConfigureAwait(false);
                using JsonDocument document = JsonDocument.Parse(json);
                foreach (JsonElement target in document.RootElement.EnumerateArray())
                {
                    if (target.TryGetProperty("type", out JsonElement type) &&
                        type.GetString() == "page" &&
                        target.TryGetProperty("webSocketDebuggerUrl", out JsonElement ws))
                    {
                        return ws.GetString();
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // 端口尚未监听属正常，继续等
            }

            try
            {
                await Task.Delay(250, deadline.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        return null;
    }

    /// <summary>
    /// 取一个当前空闲的本地端口。
    /// </summary>
    /// <returns>可用的 TCP 端口号。</returns>
    private static int PickFreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    /// <summary>
    /// 结束浏览器进程树（忽略已退出等异常）。
    /// </summary>
    private void KillProcess()
    {
        try
        {
            if (!_process.HasExited)
            {
                _process.Kill(entireProcessTree: true);
                _process.WaitForExit(3000);
            }
        }
        catch
        {
            // 进程已退出或无权结束，均无需处理
        }
        finally
        {
            _process.Dispose();
        }
    }

    /// <summary>
    /// 删除临时配置目录（Chrome 退出后文件句柄会延迟释放，故重试若干次）。
    /// </summary>
    private void TryDeleteUserDataDir()
    {
        for (int attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                if (Directory.Exists(_userDataDir))
                {
                    Directory.Delete(_userDataDir, recursive: true);
                }

                return;
            }
            catch
            {
                Thread.Sleep(200);
            }
        }
    }

    /// <summary>
    /// 读取浏览器标准错误的尾部若干行。
    /// </summary>
    /// <returns>诊断文本；无输出时为空串。</returns>
    private string ReadStderrTail()
    {
        lock (_stderr)
        {
            return _stderr.Length == 0 ? string.Empty : $" 浏览器输出：{_stderr}";
        }
    }
}
