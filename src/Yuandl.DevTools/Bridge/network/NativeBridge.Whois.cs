// 【宿主桥接】Yuandl.DevTools/Bridge/network/NativeBridge.Whois.cs
// 【前端入口】Yuandl.Web/src/api/host.ts —— hostApi.native.*
// 【调用链】页面 .vue → hostApi.<域>.<方法> → invokeDomain → 本文件方法 → Yuandl.Platform / Yuandl.Services 服务层
using System.IO;
using System.Net.Sockets;
using System.Text;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>native</c> 域宿主对象——Whois 域名查询（域名注册信息页）。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么放宿主</b>：Whois 协议走 TCP 43 明文端口，浏览器只能发 HTTP，
/// 无法建立裸 TCP 连接；WebFetch 也被 CORS/协议限制。原生 socket 是唯一可靠路径。
/// </para>
/// <para>
/// <b>为什么先查 IANA</b>：不同后缀（.com / .cn / .io）由不同注册局维护，
/// 直接连 <c>whois.iana.org</c> 问 "refer:" 拿到权威服务器再查一次，
/// 避免硬编码几十个后缀映射表且自动支持新后缀。
/// </para>
/// </remarks>
public sealed partial class NativeBridge
{
    /// <summary>
    /// ICANN 标准顶级后缀 → 权威 Whois 服务器的少量兜底映射（IANA 查询失败时用）。
    /// </summary>
    private static readonly Dictionary<string, string> WhoisFallbackServers = new(StringComparer.OrdinalIgnoreCase)
    {
        ["com"] = "whois.verisign-grs.com",
        ["net"] = "whois.verisign-grs.com",
        ["org"] = "whois.pir.org",
        ["cn"] = "whois.cnnic.cn",
        ["io"] = "whois.nic.io",
        ["dev"] = "whois.nic.google",
        ["app"] = "whois.nic.google",
        ["me"] = "whois.nic.me",
        ["co"] = "whois.nic.co",
        ["xyz"] = "whois.nic.xyz",
        ["top"] = "whois.nic.top",
        ["info"] = "whois.afilias.net",
        ["biz"] = "whois.biz",
        ["cc"] = "ccwhois.verisign-grs.com",
    };

    /// <summary>
    /// 查询域名 / IP 的 Whois 原文。
    /// </summary>
    /// <param name="query">域名（example.com）或 IP（8.8.8.8）</param>
    /// <returns>BridgeResult JSON：<c>{ query, server, text, elapsedMs }</c></returns>
    public async Task<string> WhoisQuery(string query)
    {
        string q = (query ?? "").Trim().ToLowerInvariant();
        if (q.Length == 0)
        {
            return BridgeResult.FailJson("InvalidParams", string.Empty, "pages.host.errors.InvalidParams");
        }

        // 去掉协议与路径，容忍直接粘贴 URL
        q = q.Replace("https://", "").Replace("http://", "").Split('/')[0].TrimEnd('.');

        var sw = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            // 第一步：向 IANA 要权威服务器（IP 查询直接跳过，用 ARIN）
            string server;
            if (System.Net.IPAddress.TryParse(q, out _))
            {
                server = "whois.arin.net";
            }
            else
            {
                string tld = q.Contains('.') ? q[(q.LastIndexOf('.') + 1)..] : q;
                string? ianaText = await RawWhois("whois.iana.org", q, TimeSpan.FromSeconds(10));
                server = ExtractRefer(ianaText)
                    ?? (WhoisFallbackServers.TryGetValue(tld, out string? fb) ? fb : "");
                if (server.Length == 0)
                {
                    return BridgeResult.FailJson("NoServer", string.Empty, "pages.host.errors.NoServer");
                }
            }

            string text = await RawWhois(server, q, TimeSpan.FromSeconds(20))
                ?? throw new IOException($"WHOIS query timed out or got no response: {server}:43");

            sw.Stop();
            return BridgeResult.OkJson(new { query = q, server, text, elapsedMs = sw.ElapsedMilliseconds });
        }
        catch (Exception)
        {
            return BridgeResult.FailJson("WhoisFailed", string.Empty, "pages.host.errors.WhoisFailed");
        }
    }

    /// <summary>
    /// 连一次 Whois 服务器并把全部响应读成字符串；失败返回 null（不抛）。
    /// </summary>
    /// <param name="server">Whois 服务器主机名（默认 43 端口）。</param>
    /// <param name="query">查询串（域名或 IP）。</param>
    /// <param name="timeout">整体连接与读取的超时时间。</param>
    /// <returns>响应原文（UTF-8，解码出现替换字符时回退 Latin-1）；连接或读取失败返回 <c>null</c>。</returns>
    private static async Task<string?> RawWhois(string server, string query, TimeSpan timeout)
    {
        try
        {
            using var client = new TcpClient();
            using var cts = new CancellationTokenSource(timeout);
            await client.ConnectAsync(server, 43, cts.Token);
            await using NetworkStream stream = client.GetStream();

            byte[] payload = Encoding.ASCII.GetBytes(query + "\r\n");
            await stream.WriteAsync(payload, cts.Token);
            await stream.FlushAsync(cts.Token);

            using var ms = new MemoryStream();
            byte[] buffer = new byte[8192];
            int read;
            while ((read = await stream.ReadAsync(buffer, cts.Token)) > 0)
            {
                ms.Write(buffer, 0, read);
                if (ms.Length > 512 * 1024) break; // 防御超大响应
            }

            string text = Encoding.UTF8.GetString(ms.ToArray());
            // 少数注册局用 latin-1，UTF-8 解码出 U+FFFD 时回退
            if (text.Contains('\uFFFD'))
            {
                text = Encoding.Latin1.GetString(ms.ToArray());
            }
            return text;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// 从 IANA 响应里抽 <c>refer:</c> 行。
    /// </summary>
    /// <param name="ianaText">IANA 的 Whois 响应原文。</param>
    /// <returns><c>refer:</c> 后的服务器主机名；无此行或响应为空时返回 <c>null</c>。</returns>
    private static string? ExtractRefer(string? ianaText)
    {
        if (ianaText is null) return null;
        foreach (string line in ianaText.Split('\n'))
        {
            string l = line.Trim();
            if (l.StartsWith("refer:", StringComparison.OrdinalIgnoreCase))
            {
                string v = l["refer:".Length..].Trim();
                if (v.Length > 0) return v;
            }
        }
        return null;
    }
}
