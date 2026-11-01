// 【宿主桥接】Yuandl.DevTools/Bridge/encoding/NativeBridge.Certificate.cs
// 【前端入口】Yuandl.Web/src/api/host.ts —— hostApi.native.*
// 【调用链】页面 .vue → hostApi.<域>.<方法> → invokeDomain → 本文件方法 → Yuandl.Platform / Yuandl.Services 服务层
using Yuandl.Common.Bridge;
using Yuandl.Services.Crypto;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>native</c> 域宿主对象 —— 证书到期巡检（清单 ⑧.71）。
/// </summary>
/// <remarks>
/// <para>
/// <b>解决什么问题</b>：证书过期不会主动通知你，往往是「线上突然报 SSL 错误」才发现。
/// 这里提供两条腿：① 一次扫完本机证书存储，按剩余天数排序；② 批量对域名做 TLS 握手，
/// 取回真实站点证书的到期时间 —— 后者能提前发现「买了新证书但没换上」。
/// </para>
/// <para>
/// 🔴 <b>只读巡检</b>：不写证书存储、不改信任链、不动注册表。所有判断（阈值、排序）在前端做，
/// 宿主只回原始事实（到期时间 / 剩余天数 / 稳定错误码），文案一律前端词条渲染。
/// </para>
/// <para>
/// 🔴 <b>批量有上限</b>：域名巡检最多 30 个、4 路并发、单个 8 秒超时 —— 否则一个挂掉的域名
/// 会把整个页面拖到几十秒没响应。
/// </para>
/// </remarks>
public sealed partial class NativeBridge
{
    /// <summary>
    /// 域名巡检的并发路数（再多也是排队等网络，收益递减还占句柄）。
    /// </summary>
    private const int ProbeConcurrency = 4;

    /// <summary>
    /// 域名巡检一次最多接受的条数。
    /// </summary>
    private const int ProbeMaxHosts = 30;

    /// <summary>
    /// 单个域名「连接 + 握手」的整体超时（毫秒）。
    /// </summary>
    private const int ProbeTimeoutMs = 8000;

    /// <summary>
    /// 未指定范围时默认扫这两个存储（个人证书，日常最相关）。
    /// </summary>
    private static readonly string[] DefaultScopes = ["CurrentUser/My", "LocalMachine/My"];

    /// <summary>
    /// 主机名白名单：字母数字与点/连字符/下划线（IDN 由前端先转 punycode）。
    /// </summary>
    private static readonly System.Text.RegularExpressions.Regex HostPattern = new(
        @"^[A-Za-z0-9._\-]{1,253}$",
        System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>
    /// 扫描本机证书存储，返回按**到期时间升序**（快过期的在前）的列表。
    /// </summary>
    /// <param name="scopesJson">范围数组的 JSON，元素形如 <c>CurrentUser/My</c>、<c>LocalMachine/Root</c>；空串时默认扫 <c>CurrentUser/My</c> + <c>LocalMachine/My</c>。</param>
    /// <returns>桥接 JSON：<c>{ items, skippedScopes, scannedAtMs }</c>，<c>items</c> 按到期时间升序。</returns>
    public Task<string> CertificateScanStores(string scopesJson) => ScanStoresCore(scopesJson);

    /// <summary>
    /// 批量对域名做 TLS 握手，取回站点证书的到期时间。
    /// </summary>
    /// <param name="hostsJson">域名数组的 JSON；元素可写 <c>example.com</c> 或 <c>example.com:8443</c>（逐条覆盖端口）。</param>
    /// <param name="port">默认端口（默认 443）。</param>
    /// <returns>桥接 JSON：<c>{ items, elapsedMs, truncated }</c>，<c>items</c> 与入参顺序一致；一条合法域名都没有时返回 <c>ok:false</c>。</returns>
    public Task<string> CertificateProbeHosts(string hostsJson, string port = "443") =>
        ProbeHostsCore(hostsJson, port);

    /// <summary>
    /// 扫描证书存储的实现体（静态，便于 <c>--selftest</c> 直接调用）。
    /// </summary>
    /// <param name="scopesJson">范围数组的 JSON。</param>
    /// <returns>桥接 JSON：<c>{ items, skippedScopes, scannedAtMs }</c>，无法解析的范围名进入 <c>skippedScopes</c> 而不中断整次扫描。</returns>
    private static Task<string> ScanStoresCore(string scopesJson)
    {
        List<string> scopes = BridgeJson.Deserialize<List<string>>(scopesJson ?? string.Empty) ?? [];
        if (scopes.Count == 0)
        {
            scopes = [.. DefaultScopes];
        }

        var items = new List<CertificateStoreEntry>();
        var skipped = new List<string>();
        foreach (string scope in scopes)
        {
            if (!CertificateInspectService.TryParseScope(scope, out var location, out var name))
            {
                skipped.Add(scope);
                continue;
            }

            items.AddRange(CertificateInspectService.ScanStore(location, name));
        }

        // 宿主排序：前端还要按阈值分组，先给出「快过期在前」的稳定次序
        List<CertificateStoreEntry> ordered = [.. items.OrderBy(item => item.NotAfter)];

        return Task.FromResult(BridgeResult.OkJson(new
        {
            items = ordered,
            skippedScopes = skipped,
            scannedAtMs = DateTimeOffset.Now.ToUnixTimeMilliseconds(),
        }));
    }

    /// <summary>
    /// 域名巡检的实现体（静态，便于 <c>--selftest</c> 直接调用）。
    /// </summary>
    /// <param name="hostsJson">域名数组的 JSON。</param>
    /// <param name="port">默认端口的字符串形式（桥接参数一律字符串）。</param>
    /// <returns>桥接 JSON：<c>{ items, elapsedMs, truncated }</c>；没有一条合法域名时返回 <c>InvalidParams</c> 的 <c>ok:false</c> 结构。</returns>
    private static async Task<string> ProbeHostsCore(string hostsJson, string port)
    {
        int defaultPort = int.TryParse((port ?? string.Empty).Trim(), out int parsedPort) && parsedPort > 0 && parsedPort <= 65535
            ? parsedPort
            : 443;

        List<string> raw = BridgeJson.Deserialize<List<string>>(hostsJson ?? string.Empty) ?? [];
        var targets = new List<(string Host, int Port)>();
        foreach (string line in raw)
        {
            if (targets.Count >= ProbeMaxHosts)
            {
                break;
            }

            string trimmed = (line ?? string.Empty).Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith('#'))
            {
                continue;
            }

            string host = trimmed;
            int targetPort = defaultPort;
            int colon = trimmed.LastIndexOf(':');
            if (colon > 0 && int.TryParse(trimmed[(colon + 1)..], out int inlinePort) && inlinePort > 0 && inlinePort <= 65535)
            {
                host = trimmed[..colon];
                targetPort = inlinePort;
            }

            if (!HostPattern.IsMatch(host))
            {
                continue;
            }

            targets.Add((host, targetPort));
        }

        if (targets.Count == 0)
        {
            return BridgeResult.FailJson("InvalidParams", string.Empty, "pages.host.errors.InvalidPayload");
        }

        var results = new CertificateProbeEntry[targets.Count];
        using var gate = new SemaphoreSlim(ProbeConcurrency);
        var startedAt = DateTimeOffset.Now.ToUnixTimeMilliseconds();

        await Task.WhenAll(targets.Select(async (target, index) =>
        {
            await gate.WaitAsync().ConfigureAwait(false);
            try
            {
                results[index] = await CertificateInspectService
                    .ProbeAsync(target.Host, target.Port, TimeSpan.FromMilliseconds(ProbeTimeoutMs))
                    .ConfigureAwait(false);
            }
            finally
            {
                gate.Release();
            }
        })).ConfigureAwait(false);

        return BridgeResult.OkJson(new
        {
            items = results,
            elapsedMs = DateTimeOffset.Now.ToUnixTimeMilliseconds() - startedAt,
            truncated = raw.Count > ProbeMaxHosts,
        });
    }
}
