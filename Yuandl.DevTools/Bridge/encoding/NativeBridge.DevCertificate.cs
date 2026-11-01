// 【宿主桥接】Yuandl.DevTools/Bridge/encoding/NativeBridge.DevCertificate.cs
// 【前端入口】Yuandl.Web/src/api/host.ts —— hostApi.native.*
// 【调用链】页面 .vue → hostApi.<域>.<方法> → invokeDomain → 本文件方法 → Yuandl.Platform / Yuandl.Services 服务层
using System.Text.Json;
using System.IO;
using Yuandl.Common.Bridge;
using Yuandl.Services.Crypto;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>native</c> 域宿主对象 —— 本地开发证书颁发中心。
/// </summary>
/// <remarks>
/// <para>
/// <b>解决什么问题</b>：<c>dotnet dev-certs https</c> 只发 localhost 一张证书，而本地多域名
/// 开发（<c>api.xxx.local</c> / <c>admin.xxx.local</c>）需要自己的 CA 体系，还要把 PFX
/// 分发给同事。这里把「建 CA → 签域名证书 → 装信任 → 导出」串成一条链路。
/// </para>
/// <para>
/// 🔴 <b>必须走 <c>Task.Run</c></b>：生成 4096 位密钥、以及向根存储写入（会弹系统确认框）
/// 都是秒级甚至阻塞到用户点确认的操作。COM 宿主对象方法体在 UI 线程执行，
/// 直接同步跑会把主窗口连同 WebView 一起冻住。
/// </para>
/// <para>
/// 🔴 <b>私钥只走显式导出</b>：列表接口一律只回摘要；只有用户点了「导出」才返回证书字节。
/// </para>
/// </remarks>
public sealed partial class NativeBridge
{
    /// <summary>
    /// 服务实例（无状态，可安全复用）。
    /// </summary>
    private static readonly DevCertificateService DevCertificates = new();

    /// <summary>
    /// 列出可作为签发者的根 CA。
    /// </summary>
    /// <param name="withTrustState"><c>"true"</c> 时额外探测每个 CA 是否已装进根的信任存储（要多开一次存储，稍慢）。</param>
    /// <returns>统一桥接结果 JSON。</returns>
    public Task<string> DevCertListAuthorities(string withTrustState = "true") =>
        Task.Run(() =>
        {
            try
            {
                bool withTrust = !bool.TryParse(withTrustState, out bool parsed) || parsed;
                IReadOnlyList<DevCertificateInfo> items = DevCertificates.ListAuthorities(withTrust);
                return BridgeResult.OkJson(new { items });
            }
            catch (Exception ex)
            {
                return BridgeResult.FailJsonFromException("DevCertListFailed", ex);
            }
        });

    /// <summary>
    /// 创建自签根 CA 并写入个人存储。
    /// </summary>
    /// <param name="json">入参 JSON：<c>{ commonName, years, keyBits, installTrust }</c>。</param>
    /// <returns>统一桥接结果 JSON，<c>data</c> 为新建 CA 的摘要。</returns>
    /// <remarks>
    /// 🔴 <c>installTrust=true</c> 时 Windows 会弹「安全警告」确认框，调用会一直等到用户点「是」。
    /// 这是操作系统的既定行为，无法编程跳过。
    /// </remarks>
    public Task<string> DevCertCreateRoot(string json) =>
        Task.Run(() =>
        {
            DevRootRequest? request;
            try
            {
                request = BridgeJson.Deserialize<DevRootRequest>(json ?? string.Empty);
            }
            catch (JsonException ex)
            {
                return BridgeResult.FailJson("InvalidParams", ex.Message, "pages.host.detail.paramInvalid");
            }

            if (request is null)
            {
                return BridgeResult.FailJson("InvalidParams", string.Empty, "pages.host.detail.paramInvalid");
            }

            try
            {
                DevCertificateInfo created = DevCertificates.CreateRootAuthority(
                    request.CommonName ?? string.Empty,
                    request.Years,
                    request.KeyBits,
                    request.InstallTrust);
                return BridgeResult.OkJson(created);
            }
            catch (Exception ex)
            {
                return BridgeResult.FailJsonFromException("DevCertCreateFailed", ex);
            }
        });

    /// <summary>
    /// 用指定 CA 签发服务器证书。
    /// </summary>
    /// <param name="json">入参 JSON：<c>{ caThumbprint, commonName, san: [], years, keyBits }</c>。</param>
    /// <returns>统一桥接结果 JSON，<c>data</c> 为新证书的摘要。</returns>
    public Task<string> DevCertIssue(string json) =>
        Task.Run(() =>
        {
            DevIssueRequest? request;
            try
            {
                request = BridgeJson.Deserialize<DevIssueRequest>(json ?? string.Empty);
            }
            catch (JsonException ex)
            {
                return BridgeResult.FailJson("InvalidParams", ex.Message, "pages.host.detail.paramInvalid");
            }

            if (request is null)
            {
                return BridgeResult.FailJson("InvalidParams", string.Empty, "pages.host.detail.paramInvalid");
            }

            try
            {
                DevCertificateInfo issued = DevCertificates.IssueServerCertificate(
                    request.CaThumbprint ?? string.Empty,
                    request.CommonName ?? string.Empty,
                    request.San ?? [],
                    request.Years,
                    request.KeyBits);
                return BridgeResult.OkJson(issued);
            }
            catch (Exception ex)
            {
                return BridgeResult.FailJsonFromException("DevCertIssueFailed", ex);
            }
        });

    /// <summary>
    /// 列出由指定 CA 签发的证书（指纹传空串则返回个人存储里的全部服务器证书）。
    /// </summary>
    /// <param name="caThumbprint">CA 指纹。</param>
    /// <returns>统一桥接结果 JSON。</returns>
    public Task<string> DevCertListIssued(string caThumbprint) =>
        Task.Run(() =>
        {
            try
            {
                IReadOnlyList<DevCertificateInfo> items = DevCertificates.ListIssued(caThumbprint ?? string.Empty);
                return BridgeResult.OkJson(new { items });
            }
            catch (Exception ex)
            {
                return BridgeResult.FailJsonFromException("DevCertListFailed", ex);
            }
        });

    /// <summary>
    /// 导出证书字节（Base64，前端自行落盘）。
    /// </summary>
    /// <param name="json">入参 JSON：<c>{ thumbprint, format, password }</c>；<c>format</c> 取 <c>pfx</c> / <c>cer</c> / <c>pem</c>。</param>
    /// <returns>统一桥接结果 JSON，<c>data.base64</c> 为内容。</returns>
    /// <remarks>
    /// 🔴 <b>没有 <c>key</c>（单独导私钥）</b>：Windows 上的 CNG 密钥导出策略不允许
    /// 参数级导出，<c>ExportPkcs8PrivateKeyPem()</c> 一律失败（宿主自检已实测）。
    /// 旧的 <c>key</c> 入参仍会被识别，但直接返回 <c>CertKeyExportUnsupported</c>
    /// 引导用户改走 PFX，而不是抛一个看不懂的 <c>CryptographicException</c>。
    /// </remarks>
    public Task<string> DevCertExport(string json) =>
        Task.Run(() =>
        {
            DevExportRequest? request;
            try
            {
                request = BridgeJson.Deserialize<DevExportRequest>(json ?? string.Empty);
            }
            catch (JsonException ex)
            {
                return BridgeResult.FailJson("InvalidParams", ex.Message, "pages.host.detail.paramInvalid");
            }

            if (request is null)
            {
                return BridgeResult.FailJson("InvalidParams", string.Empty, "pages.host.detail.paramInvalid");
            }

            try
            {
                string base64 = DevCertificates.ExportBase64(
                    request.Thumbprint ?? string.Empty,
                    request.Format ?? string.Empty,
                    request.Password ?? string.Empty);
                return BridgeResult.OkJson(new { base64 });
            }
            catch (Exception ex)
            {
                return BridgeResult.FailJsonFromException("DevCertExportFailed", ex);
            }
        });

    /// <summary>
    /// 删除证书（可选连同根存储里的信任副本一起删）。
    /// </summary>
    /// <param name="json">入参 JSON：<c>{ thumbprint, removeTrust }</c>。</param>
    /// <returns>统一桥接结果 JSON，<c>data.removed</c> 为实际删除张数。</returns>
    public Task<string> DevCertDelete(string json) =>
        Task.Run(() =>
        {
            DevDeleteRequest? request;
            try
            {
                request = BridgeJson.Deserialize<DevDeleteRequest>(json ?? string.Empty);
            }
            catch (JsonException ex)
            {
                return BridgeResult.FailJson("InvalidParams", ex.Message, "pages.host.detail.paramInvalid");
            }

            if (request is null)
            {
                return BridgeResult.FailJson("InvalidParams", string.Empty, "pages.host.detail.paramInvalid");
            }

            try
            {
                int removed = DevCertificates.Delete(request.Thumbprint ?? string.Empty, request.RemoveTrust);
                return BridgeResult.OkJson(new { removed });
            }
            catch (Exception ex)
            {
                return BridgeResult.FailJsonFromException("DevCertDeleteFailed", ex);
            }
        });

    /// <summary>
    /// 把一张 CA 装进当前用户的根存储（已存在则跳过）。
    /// </summary>
    /// <param name="thumbprint">CA 指纹。</param>
    /// <returns>统一桥接结果 JSON。</returns>
    /// <remarks>
    /// 🔴 Windows 会弹一次「安全警告」确认框，调用会等待用户点击，故走后台线程。
    /// </remarks>
    public Task<string> DevCertTrust(string thumbprint) =>
        Task.Run(() =>
        {
            try
            {
                DevCertificates.TrustAuthority(thumbprint ?? string.Empty);
                return BridgeResult.OkJson(new { trusted = true });
            }
            catch (Exception ex)
            {
                return BridgeResult.FailJsonFromException("DevCertTrustFailed", ex);
            }
        });

    /// <summary>
    /// 创建根 CA 的入参。
    /// </summary>
    private sealed record DevRootRequest
    {
        /// <summary>
        /// CA 显示名（写入 CN）。
        /// </summary>
        public string? CommonName { get; init; }

        /// <summary>
        /// 有效期年数。
        /// </summary>
        public int Years { get; init; }

        /// <summary>
        /// RSA 位数。
        /// </summary>
        public int KeyBits { get; init; }

        /// <summary>
        /// 是否立即装进根的信任存储。
        /// </summary>
        public bool InstallTrust { get; init; }
    }

    /// <summary>
    /// 签发服务器证书的入参。
    /// </summary>
    private sealed record DevIssueRequest
    {
        /// <summary>
        /// 签发者证书指纹。
        /// </summary>
        public string? CaThumbprint { get; init; }

        /// <summary>
        /// 证书 CN。
        /// </summary>
        public string? CommonName { get; init; }

        /// <summary>
        /// 主题备用名称（域名或 IP）。
        /// </summary>
        public IReadOnlyList<string>? San { get; init; }

        /// <summary>
        /// 有效期年数。
        /// </summary>
        public int Years { get; init; }

        /// <summary>
        /// RSA 位数。
        /// </summary>
        public int KeyBits { get; init; }
    }

    /// <summary>
    /// 导出证书的入参。
    /// </summary>
    private sealed record DevExportRequest
    {
        /// <summary>
        /// 目标证书指纹。
        /// </summary>
        public string? Thumbprint { get; init; }

        /// <summary>
        /// 导出格式（pfx/cer/pem/key）。
        /// </summary>
        public string? Format { get; init; }

        /// <summary>
        /// PFX 密码（其余格式忽略）。
        /// </summary>
        public string? Password { get; init; }
    }

    /// <summary>
    /// 删除证书的入参。
    /// </summary>
    private sealed record DevDeleteRequest
    {
        /// <summary>
        /// 目标证书指纹。
        /// </summary>
        public string? Thumbprint { get; init; }

        /// <summary>
        /// 是否同时移除根存储里的信任副本。
        /// </summary>
        public bool RemoveTrust { get; init; }
    }

    /// <summary>
    /// 证书链路自检：创建 CA → 签发 → 回读私钥 → 导出 → 清理。
    /// </summary>
    /// <returns>自检报告（逐行）。</returns>
    /// <remarks>
    /// 🔴 <b>为什么需要它</b>：证书链路的错误形态都是"静默失败"——导出时没私钥、
    /// 私钥不持久、链验证不过，界面上看不出来，等到部署 HTTPS 才爆。
    /// 这段自检走完整流程并**从存储回读**验证私钥确实落盘，跑完自己清理，不留垃圾。
    /// </remarks>
    internal static string SelfTestDevCertificate()
    {
        System.Text.StringBuilder sb = new();
        string stamp = DateTime.Now.ToString("HHmmss", System.Globalization.CultureInfo.InvariantCulture);
        string caName = $"Yuandl Selftest CA {stamp}";
        string domain = $"api.selftest{stamp}.local";
        string caThumbprint = string.Empty;
        string leafThumbprint = string.Empty;

        void Emit(string line)
        {
            sb.AppendLine(line);
            try
            {
                string dir = Path.Combine(AppContext.BaseDirectory, "logs");
                Directory.CreateDirectory(dir);
                File.AppendAllText(Path.Combine(dir, "selftest.log"), line + Environment.NewLine, System.Text.Encoding.UTF8);
            }
            catch
            {
                // 报告写不出来不影响自检本身
            }
        }

        Emit($"[cert] === 开发证书链路自检 {stamp} ===");

        try
        {
            DevCertificateInfo ca = DevCertificates.CreateRootAuthority(caName, 1, 2048, installTrust: false);
            caThumbprint = ca.Thumbprint;
            Emit($"[cert/ca] 创建成功 cn={ca.SubjectCn} isAuthority={ca.IsAuthority} hasKey={ca.HasPrivateKey} bits={ca.KeySize}");

            DevCertificateInfo leaf = DevCertificates.IssueServerCertificate(
                caThumbprint,
                $"api.selftest{stamp}.local",
                [domain, $"admin.selftest{stamp}.local", "127.0.0.1"],
                1,
                2048);
            leafThumbprint = leaf.Thumbprint;
            Emit($"[cert/leaf] 签发成功 cn={leaf.SubjectCn} san=[{string.Join(", ", leaf.San)}] bits={leaf.KeySize}");

            // 🔴 关键校验：从存储重新读出来，私钥必须仍在（PersistKeySet 是否真的生效）
            IReadOnlyList<DevCertificateInfo> issued = DevCertificates.ListIssued(caThumbprint);
            DevCertificateInfo? reloaded = issued.FirstOrDefault(item => item.Thumbprint == leafThumbprint);
            Emit($"[cert/reload] 该 CA 名下 {issued.Count} 张，回读命中={reloaded is not null} 私钥={reloaded?.HasPrivateKey}");

            // 私钥副本目录：导出能力完全依赖它，必须先确认真的写进去了
            string copyDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Yuandl.DevTools",
                "devcerts");
            bool copyDirExists = Directory.Exists(copyDir);
            string[] copyFiles = copyDirExists ? Directory.GetFiles(copyDir, "*.bin") : [];
            bool leafCopy = copyDirExists && File.Exists(Path.Combine(copyDir, leafThumbprint + ".bin"));
            Emit($"[cert/copy] dir存在={copyDirExists} 文件数={copyFiles.Length} 本证书副本={leafCopy}");

            int pfxBytes = Convert.FromBase64String(DevCertificates.ExportBase64(leafThumbprint, "pfx", "selftest")).Length;
            int cerBytes = Convert.FromBase64String(DevCertificates.ExportBase64(leafThumbprint, "cer", string.Empty)).Length;
            int pemBytes = Convert.FromBase64String(DevCertificates.ExportBase64(leafThumbprint, "pem", string.Empty)).Length;
            Emit($"[cert/export] pfx={pfxBytes}B cer={cerBytes}B pem={pemBytes}B");

            // 🔴 光看长度不够：导出的 PFX 必须能重新导入并带回私钥，否则交给 IIS/Kestrel 也是白搭
            byte[] pfxBlob = Convert.FromBase64String(DevCertificates.ExportBase64(leafThumbprint, "pfx", "selftest"));
            using (System.Security.Cryptography.X509Certificates.X509Certificate2 reimported = new(
                pfxBlob,
                "selftest",
                System.Security.Cryptography.X509Certificates.X509KeyStorageFlags.EphemeralKeySet
                    | System.Security.Cryptography.X509Certificates.X509KeyStorageFlags.Exportable))
            {
                Emit($"[cert/pfxcheck] 重新导入 私钥={reimported.HasPrivateKey} 指纹一致={reimported.Thumbprint == leafThumbprint}");
            }
        }
        catch (Exception ex)
        {
            Emit($"[cert] 失败：{ex.GetType().Name}: {ex.Message}");
        }
        finally
        {
            // 清理：两张都要删，失败的残留靠 CN 前缀（Yuandl Selftest CA / selftest*.local）可人工识别
            foreach (string thumbprint in new[] { leafThumbprint, caThumbprint })
            {
                if (thumbprint.Length == 0)
                {
                    continue;
                }

                try
                {
                    int removed = DevCertificates.Delete(thumbprint, removeTrust: true);
                    Emit($"[cert/cleanup] 删除 {thumbprint[..Math.Min(8, thumbprint.Length)]}… 共 {removed} 张");
                }
                catch (Exception ex)
                {
                    Emit($"[cert/cleanup] 删除失败：{ex.Message}");
                }
            }
        }

        return sb.ToString();
    }
}
