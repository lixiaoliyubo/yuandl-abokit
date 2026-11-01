// 【模块】Yuandl.Services/Crypto/DevCertificateService.cs
// 【前端入口】经宿主桥接 NativeBridge.DevCertificate 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Yuandl.Common.Bridge;

namespace Yuandl.Services.Crypto;

/// <summary>
/// 一张开发证书的摘要（列表展示用，**不含私钥与 DER**）。
/// </summary>
/// <remarks>
/// 字段一律给「稳定标识或原始事实」，中文说明由前端词条渲染：
/// 例如 <see cref="IsAuthority"/> 只回布尔，不在宿主拼「根证书」这类界面文案。
/// </remarks>
public sealed record DevCertificateInfo
{
    /// <summary>
    /// SHA-1 指纹（十六进制大写，无分隔符）—— 全局唯一标识，页面按它定位。
    /// </summary>
    public string Thumbprint { get; init; } = string.Empty;

    /// <summary>
    /// 主体完整 DN。
    /// </summary>
    public string Subject { get; init; } = string.Empty;

    /// <summary>
    /// 主体简单名（通常是 CN），列表主列显示它。
    /// </summary>
    public string SubjectCn { get; init; } = string.Empty;

    /// <summary>
    /// 颁发者完整 DN。
    /// </summary>
    public string Issuer { get; init; } = string.Empty;

    /// <summary>
    /// 是否 CA 证书（BasicConstraints CA=true）。
    /// </summary>
    public bool IsAuthority { get; init; }

    /// <summary>
    /// 证书是否带私钥（带私钥才能继续签发或导出 PFX）。
    /// </summary>
    public bool HasPrivateKey { get; init; }

    /// <summary>
    /// 是否已装进「受信任的根证书颁发机构」（链验证能否通过看它）。
    /// </summary>
    public bool IsTrusted { get; init; }

    /// <summary>
    /// 生效时间（本地时间，<c>yyyy-MM-dd HH:mm</c>）。
    /// </summary>
    public string NotBefore { get; init; } = string.Empty;

    /// <summary>
    /// 到期时间（本地时间，<c>yyyy-MM-dd HH:mm</c>）。
    /// </summary>
    public string NotAfter { get; init; } = string.Empty;

    /// <summary>
    /// 距到期天数：&gt; 0 未到期，0 = 今天，&lt; 0 已过期。
    /// </summary>
    public int DaysLeft { get; init; }

    /// <summary>
    /// 序列号（十六进制）。
    /// </summary>
    public string SerialNumber { get; init; } = string.Empty;

    /// <summary>
    /// 主题备用名称（DNS 与 IP 混排，保持签发时的顺序）。
    /// </summary>
    public IReadOnlyList<string> San { get; init; } = Array.Empty<string>();

    /// <summary>
    /// 签名算法友好名（如 <c>sha256RSA</c>），排障时用于确认强度。
    /// </summary>
    public string SignatureAlgorithm { get; init; } = string.Empty;

    /// <summary>
    /// 公钥位数（RSA 才有意义，非 RSA 回 0）。
    /// </summary>
    public int KeySize { get; init; }
}

/// <summary>
/// 本地开发证书颁发：自签根 CA + 签发服务器证书。
/// </summary>
/// <remarks>
/// <para>
/// <b>解决什么问题</b>：<c>dotnet dev-certs https</c> 只给 localhost 一张证书，
/// 而真实开发里常要 <c>api.myapp.local</c>、<c>admin.myapp.local</c> 各自一张，
/// 还要导出 PFX 分发给同事。这里把「建 CA → 签域名证书 → 装信任 → 导出」串成一条链路。
/// </para>
/// <para>
/// 🔴 <b>私钥不出宿主</b>：所有列表接口只回摘要；只有用户**显式点导出**时才返回证书字节，
/// 且 PFX 允许（并建议）设密码。私钥从不进日志。
/// </para>
/// <para>
/// 🔴 <b>全部写 CurrentUser 存储</b>：<c>CurrentUser\My</c> 与 <c>CurrentUser\Root</c>
/// 无需管理员权限；写 LocalMachine 要提权，本服务不提供该路径。
/// </para>
/// <para>
/// 🔴 <b>装信任会弹系统确认框</b>：Windows 对「向当前用户的根存储写入」强制弹一次安全警告，
/// 这是操作系统的既定行为，无法编程跳过。调用方应在后台线程发起并提示用户点「是」。
/// </para>
/// </remarks>
public sealed class DevCertificateService
{
    /// <summary>
    /// 个人证书存储名（私钥落在用户 profile，不需要管理员）。
    /// </summary>
    private const string PersonalStore = "My";

    /// <summary>
    /// 受信任的根证书颁发机构存储名。
    /// </summary>
    private const string RootStore = "Root";

    /// <summary>
    /// 服务器身份验证 EKU 的 OID（1.3.6.1.5.5.7.3.1）。
    /// </summary>
    private const string ServerAuthOid = "1.3.6.1.5.5.7.3.1";

    /// <summary>
    /// 允许的最短有效期（年）：再短就没有实用价值，多半是填错了。
    /// </summary>
    private const int MinYears = 1;

    /// <summary>
    /// 允许的最长有效期（年）。
    /// </summary>
    /// <remarks>
    /// 🔴 卡在 20 年：Apple 与部分 Android 版本拒绝信任有效期超过 825 天（约 2.25 年）的
    /// 服务器证书，根 CA 虽不受此限，但超过 2038 年的时间戳在 32 位客户端上会溢出。
    /// </remarks>
    private const int MaxYears = 20;

    /// <summary>
    /// 允许的 RSA 位数白名单。
    /// </summary>
    /// <remarks>
    /// 🔴 不接受任意值：2048 以下现代客户端已判不安全，8192 生成一次要十几秒。
    /// </remarks>
    private static readonly int[] AllowedKeySizes = [2048, 3072, 4096];

    /// <summary>
    /// 一次签发允许的最大域名条数（再多是误用，也说明该重新规划命名）。
    /// </summary>
    private const int MaxSanCount = 32;

    /// <summary>
    /// DPAPI 附加熵：让同一用户下的其它程序解不开本应用的私钥副本。
    /// </summary>
    private static readonly byte[] KeyCopyEntropy = System.Text.Encoding.UTF8.GetBytes("Yuandl.DevCert.KeyCopy.v1");

    /// <summary>
    /// 私钥副本目录（<c>%LOCALAPPDATA%\Yuandl.DevTools\devcerts</c>）。
    /// </summary>
    /// <remarks>
    /// 🔴 <b>为什么要自己存一份</b>：从 <see cref="X509Store"/> 读回的证书实例，
    /// 私钥容器不带导出策略，<c>Export(X509ContentType.Pfx)</c> 会抛
    /// <c>CryptographicException: 不支持请求的操作</c>（自检实测，见
    /// <c>SelfTestKeyStorageFlags</c> 的对照结果）。因此生成时另存一份 DPAPI 加密的 PFX，
    /// 导出与再次签发都从这份副本取私钥；系统存储只负责「让用户能在 certmgr 里看到」。
    /// </remarks>
    private static string KeyCopyDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Yuandl.DevTools",
        "devcerts");

    /// <summary>
    /// 域名条目的白名单：字母数字与点/连字符/下划线/星号（通配符只允许最左一段）。
    /// </summary>
    private static readonly System.Text.RegularExpressions.Regex DnsPattern = new(
        @"^(\*\.)?[A-Za-z0-9]([A-Za-z0-9._\-]{0,251})$",
        System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>
    /// 列出「可作为签发者」的 CA：个人存储中带私钥且 BasicConstraints CA=true 的证书。
    /// </summary>
    /// <param name="installTrustState">是否同时探测每个 CA 是否已装进根的信任存储（要额外开一次 <c>Root</c> 存储，稍慢）。</param>
    /// <returns>按到期时间升序排列的 CA 摘要。</returns>
    public IReadOnlyList<DevCertificateInfo> ListAuthorities(bool installTrustState)
    {
        HashSet<string> trusted = installTrustState ? ReadThumbprints(RootStore) : [];

        List<DevCertificateInfo> result = [];
        using X509Store store = new(PersonalStore, StoreLocation.CurrentUser);
        store.Open(OpenFlags.ReadOnly | OpenFlags.OpenExistingOnly);

        foreach (X509Certificate2 certificate in store.Certificates)
        {
            try
            {
                if (!IsAuthority(certificate))
                {
                    continue;
                }

                result.Add(ToInfo(certificate, trusted.Contains(certificate.Thumbprint)));
            }
            catch (CryptographicException)
            {
                // 单张证书解析失败（算法不受支持 / DER 损坏）不应让整个列表不可用
            }
        }

        return result.OrderBy(item => item.NotAfter, StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// 创建一张自签根 CA 并写入个人存储。
    /// </summary>
    /// <param name="commonName">CA 显示名（写在 CN 里，页面上的「名称」）。</param>
    /// <param name="years">有效期年数，落在 <see cref="MinYears"/>~<see cref="MaxYears"/> 之间。</param>
    /// <param name="keyBits">RSA 位数，必须是 <see cref="AllowedKeySizes"/> 之一。</param>
    /// <param name="installTrust">是否立即装进当前用户的根存储（会弹系统确认框）。</param>
    /// <returns>新建 CA 的摘要。</returns>
    /// <exception cref="HostMessageException">参数不合法或写入存储失败。</exception>
    public DevCertificateInfo CreateRootAuthority(string commonName, int years, int keyBits, bool installTrust)
    {
        string name = NormalizeCommonName(commonName);
        int validYears = NormalizeYears(years);
        int bits = NormalizeKeySize(keyBits);

        // 🔴 RSA 不能 Dispose：CreateSelfSigned 返回的证书与它是同一个私钥句柄，
        //    提前释放会让随后导出的 PFX 变成「只有公钥」。
        RSA key = RSA.Create(bits);
        X509Certificate2 certificate;
        try
        {
            CertificateRequest request = new(
                new X500DistinguishedName($"CN={name}"),
                key,
                HashAlgorithmName.SHA256,
                RSASignaturePadding.Pkcs1);

            // 根 CA 必须标 CA=true 且可签证书、可签 CRL，否则子证书链验证不过
            request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
            request.CertificateExtensions.Add(new X509KeyUsageExtension(
                X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign | X509KeyUsageFlags.DigitalSignature,
                true));
            request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, false));

            DateTimeOffset start = DateTimeOffset.UtcNow.AddMinutes(-5);
            certificate = request.CreateSelfSigned(start, start.AddYears(validYears));
        }
        catch (CryptographicException ex)
        {
            key.Dispose();
            throw new HostMessageException("pages.host.errors.CertCreateFailed", detail: ex.Message, innerException: ex);
        }

        // 持久化到存储：PersistKeySet 让私钥落到用户 profile，否则进程退出后私钥即失效；
        // UserKeySet 保证写用户容器（不需要管理员）。
        Persist(certificate);

        if (installTrust)
        {
            AddTrust(certificate);
        }

        return ToInfo(certificate, installTrust);
    }

    /// <summary>
    /// 用指定 CA 签发一张服务器证书（支持多域名/IP 的 SAN）并写入个人存储。
    /// </summary>
    /// <param name="caThumbprint">签发者证书指纹（必须是个人存储里带私钥的 CA）。</param>
    /// <param name="commonName">证书的 CN（通常与首个域名一致）。</param>
    /// <param name="sanEntries">主题备用名称：域名或 IP，至少一条。</param>
    /// <param name="years">有效期年数（会被自动钳制到 CA 的到期时间之内）。</param>
    /// <param name="keyBits">RSA 位数。</param>
    /// <returns>签发结果的摘要。</returns>
    /// <exception cref="HostMessageException">
    /// CA 不存在 / 无私钥 / 不是 CA；SAN 为空或不合法；有效期越界。
    /// </exception>
    public DevCertificateInfo IssueServerCertificate(
        string caThumbprint,
        string commonName,
        IReadOnlyList<string> sanEntries,
        int years,
        int keyBits)
    {
        string name = NormalizeCommonName(commonName);
        int validYears = NormalizeYears(years);
        int bits = NormalizeKeySize(keyBits);
        IReadOnlyList<string> san = NormalizeSan(sanEntries);

        using X509Certificate2 issuer = LoadAuthorityWithKey(caThumbprint);

        // 🔴 子证书的到期时间不能超过签发者，否则链验证会报「颁发者证书已过期」——
        //    这里取两者较小值，并把 NotAfter 再回退一天，避免边界那一秒的时钟偏差。
        DateTimeOffset notBefore = DateTimeOffset.UtcNow.AddMinutes(-5);
        DateTimeOffset requested = notBefore.AddYears(validYears);
        DateTimeOffset issuerLimit = new(issuer.NotAfter.ToUniversalTime(), TimeSpan.Zero);
        DateTimeOffset notAfter = requested < issuerLimit ? requested : issuerLimit.AddDays(-1);
        if (notAfter <= notBefore)
        {
            throw new HostMessageException(
                "pages.host.errors.CertIssuerExpiring",
                new Dictionary<string, string> { ["ca"] = DisplayName(issuer) });
        }

        RSA key = RSA.Create(bits);
        X509Certificate2 issued;
        try
        {
            CertificateRequest request = new(
                new X500DistinguishedName($"CN={name}"),
                key,
                HashAlgorithmName.SHA256,
                RSASignaturePadding.Pkcs1);

            request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, false));
            request.CertificateExtensions.Add(new X509KeyUsageExtension(
                X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment,
                true));
            request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(
                [new Oid(ServerAuthOid)],
                false));

            SubjectAlternativeNameBuilder sanBuilder = new();
            foreach (string entry in san)
            {
                if (IPAddress.TryParse(entry, out IPAddress? address))
                {
                    sanBuilder.AddIpAddress(address);
                }
                else
                {
                    sanBuilder.AddDnsName(entry);
                }
            }

            request.CertificateExtensions.Add(sanBuilder.Build());
            request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, false));

            byte[] serial = CreateSerialNumber();
            using X509Certificate2 signed = request.Create(issuer, notBefore, notAfter, serial);
            issued = signed.CopyWithPrivateKey(key);
        }
        catch (CryptographicException ex)
        {
            key.Dispose();
            throw new HostMessageException("pages.host.errors.CertIssueFailed", detail: ex.Message, innerException: ex);
        }

        Persist(issued);
        return ToInfo(issued, false);
    }

    /// <summary>
    /// 列出由指定 CA 签发的证书（扫描个人存储，按颁发者 DN 匹配）。
    /// </summary>
    /// <param name="caThumbprint">CA 指纹；传空串则返回个人存储里的全部服务器证书。</param>
    /// <returns>按到期时间升序排列的摘要。</returns>
    public IReadOnlyList<DevCertificateInfo> ListIssued(string caThumbprint)
    {
        string issuerSubject = string.Empty;
        HashSet<string> trusted = ReadThumbprints(RootStore);

        if (!string.IsNullOrWhiteSpace(caThumbprint))
        {
            try
            {
                using X509Certificate2 authority = Load(caThumbprint);
                issuerSubject = authority.Subject;
            }
            catch (HostMessageException)
            {
                // CA 已被删除：按「不过滤」处理，让页面仍能看到遗留证书
            }
        }

        List<DevCertificateInfo> result = [];
        using X509Store store = new(PersonalStore, StoreLocation.CurrentUser);
        store.Open(OpenFlags.ReadOnly | OpenFlags.OpenExistingOnly);

        foreach (X509Certificate2 certificate in store.Certificates)
        {
            try
            {
                if (IsAuthority(certificate))
                {
                    continue;
                }

                if (issuerSubject.Length > 0 &&
                    !string.Equals(NormalizeDistinguishedName(certificate.Issuer), NormalizeDistinguishedName(issuerSubject), StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                result.Add(ToInfo(certificate, trusted.Contains(certificate.Thumbprint)));
            }
            catch (CryptographicException)
            {
                // 同上：单张失败不影响列表
            }
        }

        return result.OrderBy(item => item.NotAfter, StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// 按指定格式导出证书字节（Base64，前端拿到后自行落盘或展示）。
    /// </summary>
    /// <param name="thumbprint">目标证书指纹。</param>
    /// <param name="format">导出格式：<c>pfx</c>（含私钥，可加密）/ <c>cer</c>（DER 公钥证书）/ <c>pem</c>（PEM 公钥证书）/ <c>key</c>（PEM 的 PKCS#8 私钥）。</param>
    /// <param name="password">PFX 的导出密码；空串表示不加密（🔴 页面上必须提示风险）。</param>
    /// <returns>Base64 字符串（无换行）。</returns>
    /// <exception cref="HostMessageException">证书不存在、私钥缺失或格式不支持。</exception>
    public string ExportBase64(string thumbprint, string format, string password)
    {
        string normalized = (format ?? string.Empty).Trim().ToLowerInvariant();
        using X509Certificate2 certificate = LoadInternal(thumbprint, out string source);
        try
        {
            return ExportCore(certificate, normalized, password ?? string.Empty);
        }
        catch (CryptographicException ex)
        {
            // 把「哪种格式、有没有私钥、密钥从哪来」一并带出去，否则只剩一句「不支持请求的操作」
            throw new HostMessageException(
                "pages.host.errors.CertExportFailed",
                new Dictionary<string, string> { ["format"] = normalized },
                $"{normalized} source={source} hasKey={certificate.HasPrivateKey}: {ex.Message}");
        }
    }

    /// <summary>
    /// 导出主体的分支实现（异常由 <see cref="ExportBase64"/> 统一包装）。
    /// </summary>
    /// <param name="certificate">已装载的证书。</param>
    /// <param name="normalized">已小写化的格式标识。</param>
    /// <param name="password">PFX 密码。</param>
    /// <returns>Base64 字符串。</returns>
    private static string ExportCore(X509Certificate2 certificate, string normalized, string password)
    {
        switch (normalized)
        {
            case "cer":
                return Convert.ToBase64String(certificate.Export(X509ContentType.Cert));

            case "pem":
                return Convert.ToBase64String(
                    System.Text.Encoding.UTF8.GetBytes(certificate.ExportCertificatePem()));

            case "key":
            {
                // 🔴 这条路在 Windows 上走不通，实测（见 selftest 的 cert/diag）：
                //    RSA.Create 生成的 CNG 密钥导出策略为 None 或经 CopyWithPrivateKey 组合后
                //    不再支持参数级导出，ExportPkcs8PrivateKeyPem() 一律抛「不支持请求的操作」。
                //    而 PFX 导出走的是另一条序列化路径，可用 —— 所以私钥请走 PFX。
                throw new HostMessageException(
                    "pages.host.errors.CertKeyExportUnsupported",
                    new Dictionary<string, string> { ["name"] = DisplayName(certificate) });
            }

            case "pfx":
            {
                // 🔴 必须确认有私钥：没有私钥时 Export(Pfx) 会静默产出「只有公钥」的包，
                //    用户拿去给 IIS 绑定 HTTPS 才发现报错，排查成本极高。
                if (!certificate.HasPrivateKey)
                {
                    throw new HostMessageException(
                        "pages.host.errors.CertNoPrivateKey",
                        new Dictionary<string, string> { ["name"] = DisplayName(certificate) });
                }

                byte[] bytes = string.IsNullOrEmpty(password)
                    ? certificate.Export(X509ContentType.Pfx)
                    : certificate.Export(X509ContentType.Pfx, password);

                return Convert.ToBase64String(bytes);
            }

            default:
                throw new HostMessageException(
                    "pages.host.errors.CertFormatUnsupported",
                    new Dictionary<string, string> { ["format"] = normalized });
        }
    }

    /// <summary>
    /// 从当前用户的存储里删除证书（可选连同根存储中的信任副本一起删）。
    /// </summary>
    /// <param name="thumbprint">目标证书指纹。</param>
    /// <param name="removeTrust">是否同时从根的信任存储移除同指纹副本。</param>
    /// <returns>实际删除的张数（0~2）。</returns>
    /// <exception cref="HostMessageException">证书不存在。</exception>
    public int Delete(string thumbprint, bool removeTrust)
    {
        string target = NormalizeThumbprint(thumbprint);
        int removed = RemoveFromStore(PersonalStore, target);
        if (removeTrust)
        {
            removed += RemoveFromStore(RootStore, target);
        }

        if (removed == 0)
        {
            throw new HostMessageException("pages.host.errors.CertNotFound", new Dictionary<string, string> { ["thumbprint"] = target });
        }

        // 私钥副本一并清掉，否则孤立文件会一直留在磁盘上
        DeleteKeyCopy(target);
        return removed;
    }

    /// <summary>
    /// 把一张 CA 装进当前用户的根存储（会弹系统确认框，调用方应在后台线程执行）。
    /// </summary>
    /// <param name="thumbprint">CA 指纹。</param>
    /// <exception cref="HostMessageException">证书不存在或写入被拒绝。</exception>
    public void TrustAuthority(string thumbprint)
    {
        using X509Certificate2 authority = Load(thumbprint);
        AddTrust(authority);
    }

    // 内部实现

    /// <summary>
    /// 把证书写入当前用户的个人存储（私钥持久化到用户 profile），并另存一份可导出的私钥副本。
    /// </summary>
    /// <param name="certificate">待写入的证书（必须带私钥）。</param>
    private static void Persist(X509Certificate2 certificate)
    {
        // 🔴 关键：先导出成 PFX（无密码）再以 PersistKeySet 重新装载。
        //    直接把内存里的证书 Add 进存储，私钥只在进程内有效 —— 重启后证书变成「无密钥」，
        //    签发能力与 HTTPS 绑定全部失效，而且症状很难看出原因。
        byte[] pfx = certificate.Export(X509ContentType.Pfx);
        using X509Certificate2 persisted = new(
            pfx,
            (string?)null,
            X509KeyStorageFlags.UserKeySet | X509KeyStorageFlags.PersistKeySet | X509KeyStorageFlags.Exportable);

        using X509Store store = new(PersonalStore, StoreLocation.CurrentUser);
        store.Open(OpenFlags.ReadWrite);
        store.Add(persisted);

        SaveKeyCopy(persisted.Thumbprint ?? string.Empty, pfx);
    }

    /// <summary>
    /// 保存私钥副本（DPAPI 加密后落盘）。
    /// </summary>
    /// <param name="thumbprint">证书指纹（作为文件名）。</param>
    /// <param name="pfx">带私钥的 PFX 字节。</param>
    private static void SaveKeyCopy(string thumbprint, byte[] pfx)
    {
        if (thumbprint.Length == 0)
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(KeyCopyDirectory);
            byte[] cipher = ProtectedData.Protect(pfx, KeyCopyEntropy, DataProtectionScope.CurrentUser);
            File.WriteAllBytes(Path.Combine(KeyCopyDirectory, thumbprint + ".bin"), cipher);
        }
        catch (Exception)
        {
            // 副本写不出来不影响证书本身可用，只是后面导出私钥会退回到「不支持」的状态
        }
    }

    /// <summary>
    /// 读取私钥副本（解密后用临时密钥集装载，不污染用户密钥容器）。
    /// </summary>
    /// <param name="thumbprint">证书指纹。</param>
    /// <returns>带可导出私钥的证书；没有副本或解密失败时返回 <c>null</c>。</returns>
    private static X509Certificate2? TryLoadKeyCopy(string thumbprint)
    {
        string path = Path.Combine(KeyCopyDirectory, thumbprint + ".bin");
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            byte[] plain = ProtectedData.Unprotect(
                File.ReadAllBytes(path),
                KeyCopyEntropy,
                DataProtectionScope.CurrentUser);

            // EphemeralKeySet：纯内存密钥，不在用户 profile 里再建一个容器
            return new X509Certificate2(
                plain,
                (string?)null,
                X509KeyStorageFlags.EphemeralKeySet | X509KeyStorageFlags.Exportable);
        }
        catch (Exception ex)
        {
            // 🔴 不能静默返回 null：退回 store 后私钥不可导出，症状会变成
            //    「导出 PFX 报不支持请求的操作」，与真实原因（副本损坏/DPAPI 拒绝）完全无关。
            throw new HostMessageException(
                "pages.host.errors.CertKeyCopyUnreadable",
                new Dictionary<string, string> { ["path"] = path },
                $"{ex.GetType().Name}: {ex.Message}");
        }
    }

    /// <summary>
    /// 删除私钥副本（证书被移除时同步清理）。
    /// </summary>
    /// <param name="thumbprint">证书指纹。</param>
    private static void DeleteKeyCopy(string thumbprint)
    {
        try
        {
            string path = Path.Combine(KeyCopyDirectory, thumbprint + ".bin");
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception)
        {
            // 删不掉只是留下一个孤立文件，不影响功能
        }
    }

    /// <summary>
    /// 把证书装进当前用户的根存储（同指纹已存在则跳过）。
    /// </summary>
    /// <param name="certificate">要信任的证书。</param>
    private static void AddTrust(X509Certificate2 certificate)
    {
        using X509Store store = new(RootStore, StoreLocation.CurrentUser);
        store.Open(OpenFlags.ReadWrite);

        foreach (X509Certificate2 existing in store.Certificates)
        {
            if (string.Equals(existing.Thumbprint, certificate.Thumbprint, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
        }

        // 只装公钥证书：根存储不需要私钥，带上私钥反而是风险
        using X509Certificate2 publicOnly = X509CertificateLoaderShim(certificate);
        store.Add(publicOnly);
    }

    /// <summary>
    /// 取证书的公钥副本（根存储只需要公钥）。
    /// </summary>
    /// <param name="certificate">源证书。</param>
    /// <returns>只含公钥的证书实例。</returns>
    private static X509Certificate2 X509CertificateLoaderShim(X509Certificate2 certificate)
    {
        // net8 没有 X509CertificateLoader（.NET 9 才引入），沿用构造函数；
        // 传 null 密码表示按 DER/PEM 直接解析，此时必然不含私钥。
        return new X509Certificate2(certificate.Export(X509ContentType.Cert));
    }

    /// <summary>
    /// 从指定存储删除指纹匹配的证书，返回删除张数。
    /// </summary>
    /// <param name="storeName">存储名（<c>My</c> / <c>Root</c>）。</param>
    /// <param name="thumbprint">大写无分隔符的指纹。</param>
    /// <returns>删除张数（0 表示未找到）。</returns>
    private static int RemoveFromStore(string storeName, string thumbprint)
    {
        int removed = 0;
        using X509Store store = new(storeName, StoreLocation.CurrentUser);
        store.Open(OpenFlags.ReadWrite | OpenFlags.OpenExistingOnly);

        // 先收集再删：直接在枚举里修改集合会抛 InvalidOperationException
        List<X509Certificate2> targets = [];
        foreach (X509Certificate2 certificate in store.Certificates)
        {
            if (string.Equals(certificate.Thumbprint, thumbprint, StringComparison.OrdinalIgnoreCase))
            {
                targets.Add(certificate);
            }
        }

        foreach (X509Certificate2 certificate in targets)
        {
            store.Remove(certificate);
            certificate.Dispose();
            removed++;
        }

        return removed;
    }

    /// <summary>
    /// 读指定存储里的全部指纹（大写），用于判定「是否已信任」。
    /// </summary>
    /// <param name="storeName">存储名。</param>
    /// <returns>指纹集合。</returns>
    private static HashSet<string> ReadThumbprints(string storeName)
    {
        HashSet<string> result = new(StringComparer.OrdinalIgnoreCase);
        try
        {
            using X509Store store = new(storeName, StoreLocation.CurrentUser);
            store.Open(OpenFlags.ReadOnly | OpenFlags.OpenExistingOnly);
            foreach (X509Certificate2 certificate in store.Certificates)
            {
                if (!string.IsNullOrEmpty(certificate.Thumbprint))
                {
                    result.Add(certificate.Thumbprint);
                }
            }
        }
        catch (CryptographicException)
        {
            // 存储不可读时按「没有任何信任」处理，只是少一个勾标，不影响主流程
        }

        return result;
    }

    /// <summary>
    /// 按指纹从个人存储取一张证书（**保留且可导出的私钥**）。
    /// </summary>
    /// <param name="thumbprint">指纹。</param>
    /// <returns>证书实例（调用方负责 Dispose）。</returns>
    /// <exception cref="HostMessageException">指纹为空或证书不存在。</exception>
    /// <remarks>
    /// 🔴 <c>Load</c> 系列踩过两个坑，别改回去：
    /// <list type="number">
    /// <item>先 <c>Export(X509ContentType.Cert)</c> 再装载 → 那是只含公钥的 DER，私钥直接丢（导出必报「不含私钥」）。</item>
    /// <item>直接 <c>Export(X509ContentType.Pfx)</c> → 从 <see cref="X509Store"/> 取出的实例**不带 Exportable 标志**，
    ///       即使私钥策略允许导出，也会抛 <c>CryptographicException: 不支持请求的操作</c>。</item>
    /// </list>
    /// 正确做法：拿私钥句柄 → 与公钥证书 <c>CopyWithPrivateKey</c> 重组。重组出来的对象由 .NET 自己管理标志，导出不再受限。
    /// </remarks>
    private static X509Certificate2 Load(string thumbprint) => LoadInternal(thumbprint, out _);

    /// <summary>
    /// <see cref="Load"/> 的实现体，并回告私钥来源（自持副本 / 系统存储）。
    /// </summary>
    /// <param name="thumbprint">证书指纹。</param>
    /// <param name="source">来源标识：<c>copy</c> 或 <c>store</c>。</param>
    /// <returns>证书实例（调用方负责 Dispose）。</returns>
    private static X509Certificate2 LoadInternal(string thumbprint, out string source)
    {
        string target = NormalizeThumbprint(thumbprint);

        // 优先用自持副本：它带可导出的私钥，PFX/私钥导出都靠它
        X509Certificate2? copy = TryLoadKeyCopy(target);
        if (copy is not null)
        {
            if (!copy.HasPrivateKey)
            {
                // 副本存在却没私钥 = 副本本身坏了；继续回退到 store 只会得到
                // 「不支持请求的操作」，让人误判成导出功能有问题
                copy.Dispose();
                throw new HostMessageException(
                    "pages.host.errors.CertKeyCopyUnreadable",
                    new Dictionary<string, string> { ["path"] = Path.Combine(KeyCopyDirectory, target + ".bin") },
                    "key copy loaded but has no private key");
            }

            source = "copy";
            return copy;
        }

        source = "store";
        using X509Store store = new(PersonalStore, StoreLocation.CurrentUser);
        store.Open(OpenFlags.ReadOnly | OpenFlags.OpenExistingOnly);
        foreach (X509Certificate2 certificate in store.Certificates)
        {
            if (string.Equals(certificate.Thumbprint, target, StringComparison.OrdinalIgnoreCase))
            {
                return Materialize(certificate);
            }
        }

        throw new HostMessageException("pages.host.errors.CertNotFound", new Dictionary<string, string> { ["thumbprint"] = target });
    }

    /// <summary>
    /// 把存储里的证书实例转成「私钥可导出」的新实例。
    /// </summary>
    /// <param name="source">存储里的原实例。</param>
    /// <returns>新实例（调用方负责 Dispose）；原实例不含私钥时返回只有公钥的副本。</returns>
    private static X509Certificate2 Materialize(X509Certificate2 source)
    {
        using X509Certificate2 publicOnly = new(source.Export(X509ContentType.Cert));
        if (!source.HasPrivateKey)
        {
            return new X509Certificate2(publicOnly.RawData);
        }

        // 🔴 不要 Dispose 这个 RSA：CopyWithPrivateKey 只接管密钥引用，
        //    提前释放会让返回的证书变成「有证书无密钥」。
        RSA? privateKey = source.GetRSAPrivateKey();
        if (privateKey is null)
        {
            return new X509Certificate2(publicOnly.RawData);
        }

        return publicOnly.CopyWithPrivateKey(privateKey);
    }

    /// <summary>
    /// 取一张**带私钥**的 CA 证书，供签发使用。
    /// </summary>
    /// <param name="thumbprint">CA 指纹。</param>
    /// <returns>带私钥的 CA 证书（调用方负责 Dispose）。</returns>
    /// <exception cref="HostMessageException">证书不存在、不是 CA 或不带私钥。</exception>
    private static X509Certificate2 LoadAuthorityWithKey(string thumbprint)
    {
        string target = NormalizeThumbprint(thumbprint);

        // 优先自持副本：只有它带「可导出」的私钥，能直接参与签名与后续导出
        X509Certificate2? copy = TryLoadKeyCopy(target);
        if (copy is not null)
        {
            if (copy.HasPrivateKey && IsAuthority(copy))
            {
                return copy;
            }

            copy.Dispose();
        }

        // 与 Load 不同：这里必须拿到**带私钥**的实例，故先按指纹取原始对象再判定
        using X509Store store = new(PersonalStore, StoreLocation.CurrentUser);
        store.Open(OpenFlags.ReadOnly | OpenFlags.OpenExistingOnly);
        foreach (X509Certificate2 certificate in store.Certificates)
        {
            if (!string.Equals(certificate.Thumbprint, target, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!certificate.HasPrivateKey)
            {
                throw new HostMessageException(
                    "pages.host.errors.CertNoPrivateKey",
                    new Dictionary<string, string> { ["name"] = DisplayName(certificate) });
            }

            if (!IsAuthority(certificate))
            {
                throw new HostMessageException(
                    "pages.host.errors.CertNotAuthority",
                    new Dictionary<string, string> { ["name"] = DisplayName(certificate) });
            }

            // 走到这里说明副本丢了（被手工清理 / 在别的机器上导入的 CA）：尽力重组
            return Materialize(certificate);
        }

        throw new HostMessageException("pages.host.errors.CertNotFound", new Dictionary<string, string> { ["thumbprint"] = target });
    }

    /// <summary>
    /// 判定证书是否为 CA（BasicConstraints 扩展里 CA=true）。
    /// </summary>
    /// <param name="certificate">待判定证书。</param>
    /// <returns>是 CA 返回 <c>true</c>。</returns>
    private static bool IsAuthority(X509Certificate2 certificate)
    {
        foreach (X509Extension extension in certificate.Extensions)
        {
            if (extension is X509BasicConstraintsExtension basic)
            {
                return basic.CertificateAuthority;
            }
        }

        return false;
    }

    /// <summary>
    /// 把证书转成对前端暴露的摘要。
    /// </summary>
    /// <param name="certificate">源证书。</param>
    /// <param name="isTrusted">是否已装进根的信任存储。</param>
    /// <returns>摘要对象。</returns>
    private static DevCertificateInfo ToInfo(X509Certificate2 certificate, bool isTrusted)
    {
        int daysLeft = (int)Math.Floor((certificate.NotAfter.ToUniversalTime() - DateTime.UtcNow).TotalDays);
        int keySize = 0;
        try
        {
            using RSA? rsa = certificate.GetRSAPublicKey();
            keySize = rsa?.KeySize ?? 0;
        }
        catch (CryptographicException)
        {
            // 非 RSA 或算法不可用：留 0，页面显示为空即可
        }

        return new DevCertificateInfo
        {
            Thumbprint = certificate.Thumbprint ?? string.Empty,
            Subject = certificate.Subject,
            SubjectCn = ExtractCommonName(certificate.Subject),
            Issuer = certificate.Issuer,
            IsAuthority = IsAuthority(certificate),
            HasPrivateKey = certificate.HasPrivateKey,
            IsTrusted = isTrusted,
            NotBefore = certificate.NotBefore.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
            NotAfter = certificate.NotAfter.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
            DaysLeft = daysLeft,
            SerialNumber = certificate.SerialNumber ?? string.Empty,
            San = ExtractSan(certificate),
            SignatureAlgorithm = certificate.SignatureAlgorithm.FriendlyName ?? string.Empty,
            KeySize = keySize,
        };
    }

    /// <summary>
    /// 从 DN 里取 CN（找不到则回退整串）。
    /// </summary>
    /// <param name="distinguishedName">完整 DN。</param>
    /// <returns>简单名。</returns>
    private static string ExtractCommonName(string distinguishedName)
    {
        foreach (string part in distinguishedName.Split(','))
        {
            string trimmed = part.Trim();
            if (trimmed.StartsWith("CN=", StringComparison.OrdinalIgnoreCase))
            {
                return trimmed[3..];
            }
        }

        return distinguishedName;
    }

    /// <summary>
    /// 取证书的 SAN 列表（DNS 在前、IP 在后）。
    /// </summary>
    /// <param name="certificate">源证书。</param>
    /// <returns>条目列表；没有 SAN 扩展时返回空集合。</returns>
    /// <remarks>
    /// 🔴 不要解析 <c>X509Extension.Format()</c> 的文本：它的输出形如
    /// <c>DNS Name=xxx</c> 且换行与分隔符随实现变化，第一版按 <c>'='</c> 切割
    /// 会把 <c>DNS Name=</c> 前缀残留进结果（自检直接抓到）。
    /// 这里改用强类型的 <see cref="X509SubjectAlternativeNameExtension"/> 逐项枚举。
    /// </remarks>
    private static IReadOnlyList<string> ExtractSan(X509Certificate2 certificate)
    {
        foreach (X509Extension extension in certificate.Extensions)
        {
            // SAN 扩展的 OID 固定为 2.5.29.17
            if (extension.Oid?.Value != "2.5.29.17")
            {
                continue;
            }

            List<string> entries = [];
            try
            {
                X509SubjectAlternativeNameExtension san = new(extension.RawData, extension.Critical);
                foreach (string dns in san.EnumerateDnsNames())
                {
                    entries.Add(dns);
                }

                foreach (IPAddress address in san.EnumerateIPAddresses())
                {
                    entries.Add(address.ToString());
                }
            }
            catch (CryptographicException)
            {
                // 扩展内容不合规（少见）：宁可少显示，也不要把半截字符串塞给界面
                return Array.Empty<string>();
            }

            return entries;
        }

        return Array.Empty<string>();
    }

    /// <summary>
    /// 生成 16 字节随机序列号。
    /// </summary>
    /// <returns>最高位已清零（保证正数）的非零序列号。</returns>
    private static byte[] CreateSerialNumber()
    {
        byte[] serial = RandomNumberGenerator.GetBytes(16);

        // 🔴 最高位清零：RFC 5280 要求序列号为正整数，带符号解析时最高位为 1 会变成负数，
        //    部分客户端（含 Windows 的链构建）会直接判为非法证书。
        serial[0] &= 0x7F;
        if (serial[0] == 0)
        {
            serial[0] = 0x01;
        }

        return serial;
    }

    /// <summary>
    /// 校验并规范化 CN：去空白、限长、拒绝会破坏 DN 结构的字符。
    /// </summary>
    /// <param name="commonName">原始输入。</param>
    /// <returns>规范化后的名称。</returns>
    /// <exception cref="HostMessageException">为空或含非法字符。</exception>
    private static string NormalizeCommonName(string commonName)
    {
        string name = (commonName ?? string.Empty).Trim();
        if (name.Length == 0)
        {
            throw new HostMessageException("pages.host.errors.CertNameRequired");
        }

        if (name.Length > 64)
        {
            throw new HostMessageException(
                "pages.host.errors.CertNameTooLong",
                new Dictionary<string, string> { ["max"] = "64" });
        }

        // 🔴 逗号/等号/换行会改变 DN 的结构（注入出额外的 RDN），必须拒绝而不是转义后照收
        if (name.IndexOfAny([',', '=', '\r', '\n', '+', ';']) >= 0)
        {
            throw new HostMessageException("pages.host.errors.CertNameInvalidChars");
        }

        return name;
    }

    /// <summary>
    /// 校验有效期年数。
    /// </summary>
    /// <param name="years">输入年数。</param>
    /// <returns>落在允许区间内的年数。</returns>
    /// <exception cref="HostMessageException">越界。</exception>
    private static int NormalizeYears(int years)
    {
        if (years < MinYears || years > MaxYears)
        {
            throw new HostMessageException(
                "pages.host.errors.CertYearsOutOfRange",
                new Dictionary<string, string> { ["min"] = MinYears.ToString(CultureInfo.InvariantCulture), ["max"] = MaxYears.ToString(CultureInfo.InvariantCulture) });
        }

        return years;
    }

    /// <summary>
    /// 校验 RSA 位数。
    /// </summary>
    /// <param name="keyBits">输入位数。</param>
    /// <returns>白名单内的位数。</returns>
    /// <exception cref="HostMessageException">不在白名单内。</exception>
    private static int NormalizeKeySize(int keyBits)
    {
        if (!AllowedKeySizes.Contains(keyBits))
        {
            throw new HostMessageException(
                "pages.host.errors.CertKeySizeUnsupported",
                new Dictionary<string, string> { ["value"] = keyBits.ToString(CultureInfo.InvariantCulture) });
        }

        return keyBits;
    }

    /// <summary>
    /// 校验并去重 SAN 条目（去空白、转小写、保序）。
    /// </summary>
    /// <param name="entries">原始条目。</param>
    /// <returns>规范化后的条目。</returns>
    /// <exception cref="HostMessageException">为空、超量或格式非法。</exception>
    private static IReadOnlyList<string> NormalizeSan(IReadOnlyList<string>? entries)
    {
        List<string> result = [];
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);

        foreach (string raw in entries ?? Array.Empty<string>())
        {
            string entry = (raw ?? string.Empty).Trim();
            if (entry.Length == 0 || !seen.Add(entry))
            {
                continue;
            }

            bool isIp = IPAddress.TryParse(entry, out _);
            if (!isIp && !DnsPattern.IsMatch(entry))
            {
                throw new HostMessageException(
                    "pages.host.errors.CertSanInvalid",
                    new Dictionary<string, string> { ["value"] = entry });
            }

            result.Add(isIp ? entry : entry.ToLowerInvariant());
        }

        if (result.Count == 0)
        {
            throw new HostMessageException("pages.host.errors.CertSanRequired");
        }

        if (result.Count > MaxSanCount)
        {
            throw new HostMessageException(
                "pages.host.errors.CertSanTooMany",
                new Dictionary<string, string> { ["max"] = MaxSanCount.ToString(CultureInfo.InvariantCulture) });
        }

        return result;
    }

    /// <summary>
    /// 规范化指纹输入（去空格、转大写）。
    /// </summary>
    /// <param name="thumbprint">原始输入。</param>
    /// <returns>规范化后的指纹。</returns>
    /// <exception cref="HostMessageException">为空。</exception>
    private static string NormalizeThumbprint(string thumbprint)
    {
        string value = (thumbprint ?? string.Empty).Replace(" ", string.Empty).Trim().ToUpperInvariant();
        if (value.Length == 0)
        {
            throw new HostMessageException("pages.host.errors.CertThumbprintRequired");
        }

        return value;
    }

    /// <summary>
    /// 把 DN 里的空格归一化，便于不同来源（存储读回 vs 证书自带）的相等比较。
    /// </summary>
    /// <param name="distinguishedName">原始 DN。</param>
    /// <returns>去多余空格后的 DN。</returns>
    private static string NormalizeDistinguishedName(string distinguishedName)
    {
        return string.Join(",", distinguishedName.Split(',').Select(part => part.Trim()));
    }

    /// <summary>
    /// 取证书的显示名（CN，取不到时用指纹前 8 位），仅用于错误提示的参数。
    /// </summary>
    /// <param name="certificate">源证书。</param>
    /// <returns>简短名称。</returns>
    private static string DisplayName(X509Certificate2 certificate)
    {
        string cn = ExtractCommonName(certificate.Subject ?? string.Empty);
        string thumbprint = certificate.Thumbprint ?? string.Empty;
        return cn.Length > 0 ? cn : (thumbprint.Length > 8 ? thumbprint[..8] : thumbprint);
    }
}
