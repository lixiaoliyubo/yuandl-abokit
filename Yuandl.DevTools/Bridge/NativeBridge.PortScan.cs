using Yuandl.DevTools.Services.Network;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>native</c> 域宿主对象——端口扫描（PortScan 页）。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么全在 C# 侧</b>：浏览器的 <c>fetch</c> / <c>WebSocket</c> 只能打 HTTP 与
/// WS 端口，普通 TCP 端口（MySQL / Redis / SSH）一概探不到；而 <c>WebView2</c>
/// 的跨域策略还会把"连不上"和"被拦"混为一谈。只有原生 socket 能给出真实答案。
/// </para>
/// <para>
/// <b>为什么是同步等待而非 taskId + 消息回推</b>：扫描本身有明确上界（端口数 × 超时 / 并发度），
/// 用户等着看结果，中途没有需要渲染的增量（不像 ping 要一行行刷）。故用一次调用直接返回，
/// 前端用 loading 态兜住即可；要中止就刷新页面（socket 会被 GC / 进程退出回收）。
/// </para>
/// </remarks>
public sealed partial class NativeBridge
{
    /// <summary>端口扫描服务（无状态）</summary>
    private static readonly PortScanService PortScanServiceInstance = new();

    /// <summary>
    /// 扫描目标主机的一段 TCP 端口。
    /// </summary>
    /// <param name="host">域名或 IP</param>
    /// <param name="startPort">起始端口</param>
    /// <param name="endPort">结束端口</param>
    /// <param name="timeoutMs">单端口超时（毫秒），钳制在 100–5000</param>
    /// <param name="concurrency">并发度，钳制在 1–512</param>
    /// <param name="readBanner">是否尝试读取服务 banner</param>
    public async Task<string> PortScanStart(
        string host,
        string startPort,
        string endPort,
        string timeoutMs,
        string concurrency,
        string readBanner)
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            return BridgeResult.FailJson("InvalidHost", "请输入目标主机");
        }
        if (!int.TryParse(startPort, out int start) || !int.TryParse(endPort, out int end))
        {
            return BridgeResult.FailJson("InvalidParams", "端口必须是整数");
        }
        if (start is < 1 or > 65535 || end is < 1 or > 65535 || start > end)
        {
            return BridgeResult.FailJson("InvalidParams", "端口范围必须在 1–65535 之内，且起始不大于结束");
        }
        // 单次最多 65535 个端口；范围太大时也允许，但并发度与超时会一起兜住总时长
        _ = int.TryParse(timeoutMs, out int timeout);
        _ = int.TryParse(concurrency, out int workers);
        bool banner = readBanner == "true";

        timeout = Math.Clamp(timeout <= 0 ? 800 : timeout, 100, 5000);
        workers = Math.Clamp(workers <= 0 ? 200 : workers, 1, 512);

        try
        {
            PortScanOutcome outcome = await PortScanServiceInstance
                .ScanAsync(host, start, end, timeout, workers, banner, CancellationToken.None)
                .ConfigureAwait(false);

            if (!string.IsNullOrEmpty(outcome.Error))
            {
                return BridgeResult.FailJson("ScanFailed", outcome.Error);
            }
            return BridgeResult.OkJson(outcome);
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson("ScanFailed", ex.Message);
        }
    }
}
