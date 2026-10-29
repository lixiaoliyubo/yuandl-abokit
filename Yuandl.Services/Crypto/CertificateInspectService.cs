using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Yuandl.Services.Crypto;

/// <summary>
/// 本机证书存储里的一条记录（巡检列表用，已裁掉 DER 与私钥等大字段）。
/// </summary>
/// <param name="Location">
/// 存储位置：<c>CurrentUser</c> / <c>LocalMachine</c> —— **稳定标识**，中文文案由前端按词条渲染。
/// </param>
/// <param name="Store">
/// 存储名：<c>My</c>（个人）/ <c>Root</c>（受信任的根）—— 同为稳定标识。
/// </param>
/// <param name="Subject">
/// 主体完整 DN。
/// </param>
/// <param name="Issuer">
/// 颁发者完整 DN。
/// </param>
/// <param name="SubjectCn">
/// 主体的简单名（通常是 CN），列表主列直接显示它。
/// </param>
/// <param name="Thumbprint">
/// SHA-1 指纹（十六进制大写，可能为空串）。
/// </param>
/// <param name="SerialNumber">
/// 序列号（十六进制）。
/// </param>
/// <param name="NotBefore">
/// 生效时间（本地时间）。
/// </param>
/// <param name="NotAfter">
/// 到期时间（本地时间）。
/// </param>
/// <param name="DaysLeft">
/// 距今天数：&gt; 0 未到期，0 = 今天到期，&lt; 0 已过期。
/// </param>
/// <param name="HasPrivateKey">
/// 是否带私钥（带私钥的多为站点证书 / 客户端证书，排障时常按它筛）。
/// </param>
/// <param name="San">
/// 备用名称里的 DNS 名（逗号分隔，最多 8 个；无则空串）。
/// </param>
internal sealed record CertificateStoreEntry(
    string Location,
    string Store,
    string Subject,
    string Issuer,
    string SubjectCn,
    string Thumbprint,
    string SerialNumber,
    DateTime NotBefore,
    DateTime NotAfter,
    int DaysLeft,
    bool HasPrivateKey,
    string San);

/// <summary>
/// 远程域名证书巡检的一条结果（失败也占一行，便于批量排查时逐个看原因）。
/// </summary>
/// <param name="Host">
/// 目标主机名（用户输入的原始值，不含端口）。
/// </param>
/// <param name="Port">
/// 目标端口。
/// </param>
/// <param name="Ok">
/// 是否成功取到证书。
/// </param>
/// <param name="ErrorCode">
/// 失败原因的**稳定码**：<c>timeout</c> / <c>connect</c> / <c>handshake</c> / <c>noCertificate</c> /
/// <c>failed</c>；成功时为 <see langword="null"/>。文案由前端按词条渲染。
/// </param>
/// <param name="ErrorDetail">
/// 失败原因的系统原文（异常消息，只作数据传给前端，不参与翻译）。
/// </param>
/// <param name="Subject">
/// 证书主体 DN；失败时为空串。
/// </param>
/// <param name="Issuer">
/// 颁发者 DN；失败时为空串。
/// </param>
/// <param name="SubjectCn">
/// 主体简单名（CN）。
/// </param>
/// <param name="Thumbprint">
/// SHA-1 指纹。
/// </param>
/// <param name="NotAfter">
/// 到期时间（本地时间）。
/// </param>
/// <param name="DaysLeft">
/// 距今天数（负数即已过期）。
/// </param>
/// <param name="Protocol">
/// 协商出的 TLS 协议版本（如 <c>Tls13</c>）。
/// </param>
/// <param name="San">
/// 备用名称里的 DNS 名（逗号分隔）。
/// </param>
/// <param name="PolicyErrors">
/// 链校验问题：空串 = 校验通过；否则是 <see cref="SslPolicyErrors"/> 的组合文本。
/// </param>
internal sealed record CertificateProbeEntry(
    string Host,
    int Port,
    bool Ok,
    string? ErrorCode,
    string? ErrorDetail,
    string Subject,
    string Issuer,
    string SubjectCn,
    string Thumbprint,
    DateTime NotAfter,
    int DaysLeft,
    string Protocol,
    string San,
    string PolicyErrors);

/// <summary>
/// 证书到期巡检服务（清单 ⑧.71）——「扫本机存储」与「远程握手取证书」两条腿。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么放在服务层</b>：<see cref="X509Store"/> 与 <see cref="SslStream"/> 都是框架自带能力，
/// 但「把证书整理成可排序的剩余天数」「链校验失败也要把证书取出来」这些判断需要 C# 侧做，
/// 前端拿不到（浏览器沙箱里既没有证书存储也不能任意握手）。
/// </para>
/// <para>
/// 🔴 <b>只读</b>：本类不增删任何证书、不写注册表、不改信任设置 —— 巡检就是看，不修。
/// </para>
/// </remarks>
internal static class CertificateInspectService
{
    /// <summary>
    /// 前端能请求的存储范围白名单（scope 字符串 → 位置 + 存储名）。
    /// </summary>
    /// <remarks>
    /// 🔴 必须走白名单：<c>X509Store</c> 的存储名可以接受用户自定义值，
    /// 若直接透传前端字符串，等于把「任意存储读取」暴露给页面。
    /// </remarks>
    private static readonly Dictionary<string, (StoreLocation Location, StoreName Name)> ScopeMap =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["CurrentUser/My"] = (StoreLocation.CurrentUser, StoreName.My),
            ["CurrentUser/Root"] = (StoreLocation.CurrentUser, StoreName.Root),
            ["LocalMachine/My"] = (StoreLocation.LocalMachine, StoreName.My),
            ["LocalMachine/Root"] = (StoreLocation.LocalMachine, StoreName.Root),
        };

    /// <summary>
    /// 解析前端传来的范围字符串（形如 <c>CurrentUser/My</c>）。
    /// </summary>
    /// <param name="scope">
    /// 范围字符串。
    /// </param>
    /// <param name="location">
    /// 解析出的存储位置。
    /// </param>
    /// <param name="name">
    /// 解析出的存储名。
    /// </param>
    /// <returns>
    /// 命中白名单为 <c>true</c>。
    /// </returns>
    public static bool TryParseScope(
        string? scope,
        out StoreLocation location,
        out StoreName name)
    {
        if (!string.IsNullOrWhiteSpace(scope) &&
            ScopeMap.TryGetValue(scope.Trim().Replace('\\', '/'), out (StoreLocation Location, StoreName Name) parsed))
        {
            location = parsed.Location;
            name = parsed.Name;
            return true;
        }

        location = StoreLocation.CurrentUser;
        name = StoreName.My;
        return false;
    }

    /// <summary>
    /// 枚举一个存储里的全部证书（含已过期，过期正是巡检要看的东西）。
    /// </summary>
    /// <param name="location">
    /// 存储位置。
    /// </param>
    /// <param name="name">
    /// 存储名。
    /// </param>
    /// <returns>
    /// 该存储里的证书列表；存储不存在时返回<b>一条空列表</b>而不是抛错
    /// （某些精简系统上没有 <c>LocalMachine\Root</c> 之外的存储）。
    /// </returns>
    public static List<CertificateStoreEntry> ScanStore(StoreLocation location, StoreName name)
    {
        var items = new List<CertificateStoreEntry>();
        using var store = new X509Store(name, location);
        try
        {
            // OpenExistingOnly：不存在就当空存储，不要凭空创建（创建存储会写系统状态）
            store.Open(OpenFlags.ReadOnly | OpenFlags.OpenExistingOnly);
        }
        catch (CryptographicException)
        {
            return items;
        }

        foreach (X509Certificate2 certificate in store.Certificates)
        {
            items.Add(ToStoreEntry(certificate, location, name));
        }

        store.Close();
        return items;
    }

    /// <summary>
    /// 远程握手读取某个域名的站点证书。
    /// </summary>
    /// <param name="host">
    /// 主机名（不含端口）。
    /// </param>
    /// <param name="port">
    /// 端口（通常 443）。
    /// </param>
    /// <param name="timeout">
    /// 连接 + 握手的整体超时。
    /// </param>
    /// <returns>
    /// 巡检结果；失败时 <see cref="CertificateProbeEntry.Ok"/> 为 <c>false</c> 并带稳定错误码。
    /// </returns>
    public static async Task<CertificateProbeEntry> ProbeAsync(string host, int port, TimeSpan timeout)
    {
        using var timeoutCts = new CancellationTokenSource(timeout);
        SslPolicyErrors policyErrors = SslPolicyErrors.None;

        try
        {
            using var client = new TcpClient();
            await client.ConnectAsync(host, port, timeoutCts.Token).ConfigureAwait(false);

            using var ssl = new SslStream(
                client.GetStream(),
                leaveInnerStreamOpen: false,
                // 🔴 链校验失败也要把证书取回来：巡检关心的是「还剩几天」，
                //    证书本身无效（自签名 / 域名不匹配）由 policyErrors 单独成列说明。
                userCertificateValidationCallback: (_, _, _, errors) =>
                {
                    policyErrors = errors;
                    return true;
                });

            await ssl.AuthenticateAsClientAsync(
                new SslClientAuthenticationOptions
                {
                    TargetHost = host,
                    EnabledSslProtocols = SslProtocols.None,
                },
                timeoutCts.Token).ConfigureAwait(false);

            if (ssl.RemoteCertificate is null)
            {
                return Fail(host, port, "noCertificate", null);
            }

            using var certificate = new X509Certificate2(ssl.RemoteCertificate);
            return new CertificateProbeEntry(
                host,
                port,
                true,
                null,
                null,
                certificate.Subject,
                certificate.Issuer,
                SafeSimpleName(certificate),
                certificate.Thumbprint ?? string.Empty,
                certificate.NotAfter,
                DaysLeft(certificate.NotAfter),
                ssl.SslProtocol.ToString(),
                ExtractDnsNames(certificate),
                policyErrors.ToString());
        }
        catch (OperationCanceledException ex)
        {
            return Fail(host, port, "timeout", ex.Message);
        }
        catch (SocketException ex)
        {
            return Fail(host, port, "connect", ex.Message);
        }
        catch (AuthenticationException ex)
        {
            return Fail(host, port, "handshake", ex.Message);
        }
        catch (Exception ex)
        {
            return Fail(host, port, "failed", ex.Message);
        }
    }

    /// <summary>
    /// 把证书整理成列表项。
    /// </summary>
    /// <param name="certificate">
    /// 证书。
    /// </param>
    /// <param name="location">
    /// 所在存储位置。
    /// </param>
    /// <param name="name">
    /// 所在存储名。
    /// </param>
    private static CertificateStoreEntry ToStoreEntry(
        X509Certificate2 certificate,
        StoreLocation location,
        StoreName name)
    {
        return new CertificateStoreEntry(
            location.ToString(),
            name.ToString(),
            certificate.Subject,
            certificate.Issuer,
            SafeSimpleName(certificate),
            certificate.Thumbprint ?? string.Empty,
            certificate.SerialNumber,
            certificate.NotBefore,
            certificate.NotAfter,
            DaysLeft(certificate.NotAfter),
            certificate.HasPrivateKey,
            ExtractDnsNames(certificate));
    }

    /// <summary>
    /// 构造一条失败结果（字段全部补空，保证前端列宽稳定）。
    /// </summary>
    /// <param name="host">
    /// 主机名。
    /// </param>
    /// <param name="port">
    /// 端口。
    /// </param>
    /// <param name="errorCode">
    /// 稳定错误码。
    /// </param>
    /// <param name="errorDetail">
    /// 系统原文（可为空）。
    /// </param>
    private static CertificateProbeEntry Fail(string host, int port, string errorCode, string? errorDetail)
    {
        return new CertificateProbeEntry(
            host,
            port,
            false,
            errorCode,
            errorDetail,
            string.Empty,
            string.Empty,
            string.Empty,
            string.Empty,
            DateTime.MinValue,
            0,
            string.Empty,
            string.Empty,
            string.Empty);
    }

    /// <summary>
    /// 剩余天数：按**日期**算而不是按时刻算，避免「今天到期」在一天之内来回跳成 -1。
    /// </summary>
    /// <param name="notAfter">
    /// 到期时间。
    /// </param>
    /// <returns>
    /// 距今天数（负数 = 已过期）。
    /// </returns>
    private static int DaysLeft(DateTime notAfter)
    {
        return (int)(notAfter.Date - DateTime.Now.Date).TotalDays;
    }

    /// <summary>
    /// 取证书的简单名（通常是 CN）；DN 畸形时退回完整主体，保证列表不出现空格子。
    /// </summary>
    /// <param name="certificate">
    /// 证书。
    /// </param>
    private static string SafeSimpleName(X509Certificate2 certificate)
    {
        try
        {
            string simple = certificate.GetNameInfo(X509NameType.SimpleName, forIssuer: false);
            return string.IsNullOrWhiteSpace(simple) ? certificate.Subject : simple;
        }
        catch (CryptographicException)
        {
            return certificate.Subject;
        }
    }

    /// <summary>
    /// 取备用名称里的 DNS 名（逗号分隔，最多 8 个）。
    /// </summary>
    /// <param name="certificate">
    /// 证书。
    /// </param>
    private static string ExtractDnsNames(X509Certificate2 certificate)
    {
        foreach (X509Extension extension in certificate.Extensions)
        {
            if (extension is X509SubjectAlternativeNameExtension san)
            {
                List<string> names = san.EnumerateDnsNames().Take(8).ToList();
                return string.Join(", ", names);
            }
        }

        return string.Empty;
    }
}
