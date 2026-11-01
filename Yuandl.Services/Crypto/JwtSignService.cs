// 【模块】Yuandl.Services/Crypto/JwtSignService.cs
// 【前端入口】经宿主桥接 NativeBridge.JwtSign 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
using System.Security.Cryptography;
using System.Text;
using Yuandl.Common.Bridge;

namespace Yuandl.Services.Crypto;

/// <summary>
/// JWT 非对称签发（#40）：用 PEM / JWK 私钥对 <c>base64url(header).base64url(payload)</c> 签名。
/// </summary>
/// <remarks>
/// <para>
/// <b>只做签名这一段</b>。header / payload 的 JSON 组装、`exp`/`kid` 的增删、Base64URL 编码
/// 全部在前端完成：这些都需要"边改边看"的即时预览，放宿主反而多一次往返。
/// </para>
/// <para>
/// <b>对称算法（HS*）不经过这里</b>：浏览器的 `crypto.subtle` 就能签，没必要绕一圈宿主。
/// 本服务只处理 JWA 里需要私钥的 RS / PS / ES 三类。
/// </para>
/// <para>
/// 签名格式遵循 RFC 7515：RS* 用 PKCS#1 v1.5、PS* 用 PSS（salt 长度 = 摘要长度）、
/// ES* 用 **r||s 裸拼接**（.NET 默认输出 DER，必须显式改成 IEEE P1363 才是合法 JWS）。
/// </para>
/// </remarks>
public static class JwtSignService
{
    /// <summary>
    /// 签名内容上限（64KB；正常 JWT 远小于此，上限只为防误贴大文件）。
    /// </summary>
    private const int MaxSigningInputBytes = 64 * 1024;

    /// <summary>
    /// RSA 密钥最小位数（JWA 要求 2048 起）。
    /// </summary>
    private const int MinRsaKeySize = 2048;

    /// <summary>
    /// 对签名内容签名，返回 Base64URL 编码的签名（不含填充字符）。
    /// </summary>
    /// <param name="request">签名内容 + JWA 算法 + 私钥（PEM 或 JWK）。</param>
    /// <returns>签名片段与密钥描述。</returns>
    /// <exception cref="HostMessageException">算法未知、私钥无法解析、密钥与算法不匹配。</exception>
    public static JwtSignResult Sign(JwtSignRequest request)
    {
        JwaAlgorithm algorithm = Resolve(request.Algorithm);

        byte[] input = Encoding.UTF8.GetBytes(request.SigningInput ?? string.Empty);
        if (input.Length == 0)
        {
            throw new HostMessageException("pages.jwtIssue.errors.signingInput");
        }

        if (input.Length > MaxSigningInputBytes)
        {
            throw new HostMessageException(
                "pages.jwtIssue.errors.signingInputTooLong",
                new Dictionary<string, string> { ["max"] = (MaxSigningInputBytes / 1024).ToString() });
        }

        AsymmetricAlgorithm key;
        try
        {
            key = SignatureService.ImportPrivateKey(request.PrivateKey ?? string.Empty);
        }
        catch (Exception ex) when (ex is ArgumentException or CryptographicException or FormatException)
        {
            throw new HostMessageException("pages.jwtIssue.errors.privateKey", null, ex.Message, ex);
        }

        using (key)
        {
            if (key is RSA rsa)
            {
                if (algorithm.Curve is not null)
                {
                    throw new HostMessageException("pages.jwtIssue.errors.keyMismatch", KeyParams(algorithm));
                }

                if (rsa.KeySize < MinRsaKeySize)
                {
                    throw new HostMessageException(
                        "pages.jwtIssue.errors.rsaKeyTooSmall",
                        new Dictionary<string, string> { ["size"] = rsa.KeySize.ToString(), ["min"] = MinRsaKeySize.ToString() });
                }

                byte[] signature = rsa.SignData(input, algorithm.Hash, algorithm.Pss
                    ? RSASignaturePadding.Pss
                    : RSASignaturePadding.Pkcs1);
                return new JwtSignResult(Base64Url(signature), algorithm.Name, $"RSA-{rsa.KeySize}");
            }

            if (key is ECDsa ec)
            {
                if (algorithm.Curve is null)
                {
                    throw new HostMessageException("pages.jwtIssue.errors.keyMismatch", KeyParams(algorithm));
                }

                if (probeCurve(ec) != algorithm.Curve)
                {
                    throw new HostMessageException(
                        "pages.jwtIssue.errors.curveMismatch",
                        new Dictionary<string, string> { ["algorithm"] = algorithm.Name, ["curve"] = algorithm.Curve });
                }

                // JWS 要求 r||s 裸拼接；.NET 默认给 DER，这里显式指定 P1363
                byte[] signature = ec.SignData(input, algorithm.Hash, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
                return new JwtSignResult(Base64Url(signature), algorithm.Name, $"ECDSA-{algorithm.Curve}");
            }
        }

        throw new HostMessageException("pages.jwtIssue.errors.privateKey");
    }

    /// <summary>
    /// 解析 JWA 算法名，得到摘要 / 填充 / 曲线要求。
    /// </summary>
    /// <param name="name">如 RS256 / PS384 / ES512（大小写不敏感）。</param>
    /// <returns>算法描述。</returns>
    /// <exception cref="HostMessageException">不支持的算法。</exception>
    private static JwaAlgorithm Resolve(string? name)
    {
        switch ((name ?? string.Empty).Trim().ToUpperInvariant())
        {
            case "RS256":
                return new JwaAlgorithm("RS256", HashAlgorithmName.SHA256, false, null);
            case "RS384":
                return new JwaAlgorithm("RS384", HashAlgorithmName.SHA384, false, null);
            case "RS512":
                return new JwaAlgorithm("RS512", HashAlgorithmName.SHA512, false, null);
            case "PS256":
                return new JwaAlgorithm("PS256", HashAlgorithmName.SHA256, true, null);
            case "PS384":
                return new JwaAlgorithm("PS384", HashAlgorithmName.SHA384, true, null);
            case "PS512":
                return new JwaAlgorithm("PS512", HashAlgorithmName.SHA512, true, null);
            case "ES256":
                return new JwaAlgorithm("ES256", HashAlgorithmName.SHA256, false, "P-256");
            case "ES384":
                return new JwaAlgorithm("ES384", HashAlgorithmName.SHA384, false, "P-384");
            case "ES512":
                return new JwaAlgorithm("ES512", HashAlgorithmName.SHA512, false, "P-521");
            default:
                throw new HostMessageException(
                    "pages.jwtIssue.errors.unsupportedAlgorithm",
                    new Dictionary<string, string> { ["algorithm"] = name ?? "-" });
        }
    }

    /// <summary>
    /// 读密钥实际曲线名（.NET 无公开属性，只能按 KeySize 反推）。
    /// </summary>
    /// <param name="ec">ECDSA 密钥。</param>
    /// <returns>P-256 / P-384 / P-521。</returns>
    private static string probeCurve(ECDsa ec) => ec.KeySize switch
    {
        384 => "P-384",
        521 => "P-521",
        _ => "P-256",
    };

    /// <summary>
    /// 构造"算法 ↔ 密钥不匹配"的词条参数。
    /// </summary>
    /// <param name="algorithm">目标算法。</param>
    /// <returns>词条占位符。</returns>
    private static Dictionary<string, string> KeyParams(JwaAlgorithm algorithm) => new()
    {
        ["algorithm"] = algorithm.Name,
        ["keyType"] = algorithm.Curve is null ? "ECDSA" : "RSA",
    };

    /// <summary>
    /// Base64URL（无填充）。
    /// </summary>
    /// <param name="bytes">签名字节。</param>
    /// <returns>URL 安全 Base64。</returns>
    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>
    /// JWA 算法解析结果。
    /// </summary>
    /// <param name="Name">算法名。</param>
    /// <param name="Hash">摘要算法。</param>
    /// <param name="Pss">RSA 是否用 PSS 填充。</param>
    /// <param name="Curve">ECDSA 需要的曲线；RSA 算法为 <c>null</c>。</param>
    private sealed record JwaAlgorithm(string Name, HashAlgorithmName Hash, bool Pss, string? Curve);
}

/// <summary>
/// JWT 签名请求。
/// </summary>
/// <param name="SigningInput">待签名内容（`header.payload` 两段的原始文本）。</param>
/// <param name="Algorithm">JWA 算法（RS* / PS* / ES*）。</param>
/// <param name="PrivateKey">PEM 或 JWK 私钥。</param>
public sealed record JwtSignRequest(string SigningInput, string Algorithm, string PrivateKey);

/// <summary>
/// JWT 签名结果。
/// </summary>
/// <param name="Signature">Base64URL 编码的签名（JWS 第三段）。</param>
/// <param name="Algorithm">实际使用的算法。</param>
/// <param name="KeyInfo">密钥描述（如 <c>RSA-2048</c> / <c>ECDSA-P-256</c>）。</param>
public sealed record JwtSignResult(string Signature, string Algorithm, string KeyInfo);
