// 【模块】Yuandl.Services/Crypto/SignatureService.cs
// 【前端入口】经宿主桥接 NativeBridge.Signature 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
using System.Security.Cryptography;
using System.Text.Json;

namespace Yuandl.Services.Crypto;

/// <summary>
/// RSA / ECDSA 签名与验签（#36）：密钥对生成、PEM/JWK 导入导出、数据签名、验签。
/// </summary>
/// <remarks>
/// 填充策略（RSA）：
/// <list type="bullet">
/// <item>签名用请求指定的 padding（默认 PSS —— 现代首选）；</item>
/// <item>验签**两种 padding 都试**（PSS → PKCS#1），报告实际命中的那种 —— 收到的签名
///       往往不知道对方用什么 padding，能验上就是成功，不是安全问题。</item>
/// </list>
/// ECDSA 验签额外兼容 r||s 裸签名（raw, IEEE P1363）：先按标准 ASN.1/DER 试，
/// 失败且长度为偶数时按裸 r||s 再试（OpenSSL <c>-sign</c> 默认输出裸格式，很常见）。
/// </remarks>
public static class SignatureService
{
    /// <summary>
    /// 单次签名/验签的数据上限（Base64 解码后 8MB，防止内存被大输入打爆）。
    /// </summary>
    private const int MaxDataBytes = 8 * 1024 * 1024;

    /// <summary>
    /// RSA 合法密钥长度（位）。
    /// </summary>
    private static readonly int[] RsaKeySizes = [2048, 3072, 4096];

    /// <summary>
    /// ECDSA 合法曲线。
    /// </summary>
    private static readonly string[] EcCurves = ["P-256", "P-384", "P-521"];

    /// <summary>
    /// 生成密钥对。
    /// </summary>
    /// <param name="request">算法与参数（algo=r|ec；rsaKeySize / ecCurve）。</param>
    /// <returns>私钥/公钥的 PEM 与 JWK。</returns>
    public static SignatureKeyPairResult GenerateKeyPair(GenerateKeyPairRequest request)
    {
        if (request.Algo == "rsa")
        {
            if (!RsaKeySizes.Contains(request.RsaKeySize))
            {
                throw new ArgumentException("rsaKeySize");
            }

            using var rsa = RSA.Create(request.RsaKeySize);
            return ToResult(rsa, "RSA");
        }

        if (request.Algo == "ec")
        {
            string curve = string.IsNullOrEmpty(request.EcCurve) ? "P-256" : request.EcCurve;
            if (!EcCurves.Contains(curve))
            {
                throw new ArgumentException("ecCurve");
            }

            ECCurve named = curve switch
            {
                "P-384" => ECCurve.NamedCurves.nistP384,
                "P-521" => ECCurve.NamedCurves.nistP521,
                _ => ECCurve.NamedCurves.nistP256,
            };
            using var ecdsa = ECDsa.Create(named);
            return ToResult(ecdsa, "EC");
        }

        throw new ArgumentException("algo");
    }

    /// <summary>
    /// 对数据签名。
    /// </summary>
    /// <param name="request">签名请求（privateKey 必填）。</param>
    /// <returns>签名的 Base64 与十六进制。</returns>
    public static SignatureSignResult Sign(SignRequest request)
    {
        byte[] data = DecodeData(request.DataBase64);
        using AsymmetricAlgorithm key = ImportPrivateKey(request.PrivateKey);
        switch (key)
        {
            case RSA rsa:
            {
                RSASignaturePadding padding = request.Padding == "pkcs1"
                    ? RSASignaturePadding.Pkcs1
                    : RSASignaturePadding.Pss;
                byte[] sig = rsa.SignData(data, HashAlgorithmName.SHA256, padding);
                return new SignatureSignResult(
                    Convert.ToBase64String(sig),
                    Convert.ToHexString(sig).ToLowerInvariant(),
                    "RSA-" + rsa.KeySize,
                    padding == RSASignaturePadding.Pss ? "pss" : "pkcs1",
                    "sha256");
            }
            case ECDsa ec:
            {
                // 🔴 byte[] 重载默认格式是 IEEE P1363（裸 r||s），不是 DER —— 必须
                //    显式 Rfc3279DerSequence 才是真 DER，与 padding 标签 "asn1" 一致
                byte[] sig = ec.SignData(data, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
                return new SignatureSignResult(
                    Convert.ToBase64String(sig),
                    Convert.ToHexString(sig).ToLowerInvariant(),
                    "ECDSA-" + ec.KeySize,
                    "asn1",
                    "sha256");
            }
            default:
                throw new ArgumentException("privateKey");
        }
    }

    /// <summary>
    /// 验签。RSA 两种 padding、ECDSA DER/裸 r||s 都会尝试。
    /// </summary>
    /// <param name="request">验签请求（publicKey + signatureBase64）。</param>
    /// <returns>是否通过 + 尝试详情。</returns>
    public static SignatureVerifyResult Verify(VerifyRequest request)
    {
        byte[] data = DecodeData(request.DataBase64);
        byte[] signature = Convert.FromBase64String(request.SignatureBase64 ?? string.Empty);
        using AsymmetricAlgorithm key = ImportPublicKey(request.PublicKey);

        var tried = new List<string>();
        switch (key)
        {
            case RSA rsa:
            {
                foreach (var (name, padding) in new[]
                         {
                             (Name: "pss", Padding: RSASignaturePadding.Pss),
                             (Name: "pkcs1", Padding: RSASignaturePadding.Pkcs1),
                         })
                {
                    tried.Add($"rsa-{name}");
                    if (rsa.VerifyData(data, signature, HashAlgorithmName.SHA256, padding))
                    {
                        return new SignatureVerifyResult(true, $"rsa-{name}", tried);
                    }
                }

                return new SignatureVerifyResult(false, string.Empty, tried);
            }
            case ECDsa ec:
            {
                // 🔴 byte[] 重载默认 P1363，DER / 裸 r||s 两种格式必须显式指定，不能用默认重载
                tried.Add("ecdsa-asn1");
                if (ec.VerifyData(data, signature, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence))
                {
                    return new SignatureVerifyResult(true, "ecdsa-asn1", tried);
                }

                // OpenSSL -sign 输出裸 r||s；长度为偶数且恰好 2×坐标长才尝试
                int coordLen = ec.KeySize / 8;
                if (signature.Length == coordLen * 2)
                {
                    tried.Add("ecdsa-raw");
                    if (ec.VerifyData(data, signature, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation))
                    {
                        return new SignatureVerifyResult(true, "ecdsa-raw", tried);
                    }
                }

                return new SignatureVerifyResult(false, string.Empty, tried);
            }
            default:
                throw new ArgumentException("publicKey");
        }
    }

    /// <summary>
    /// PEM/JWK 双向转换不做独立 API，前端拿 GenerateKeyPair 输出即可；这里只留 JWK → PEM 的导入判定。
    /// </summary>

    /// <summary>
    /// 导入私钥：JWK JSON 或 PEM（Pkcs8/Pkcs1Sec1 自动识别）。
    /// </summary>
    /// <param name="text">私钥文本（PEM 或 JWK JSON）。</param>
    /// <returns>可用的非对称密钥（调用方负责释放）。</returns>
    /// <remarks>
    /// <c>internal</c> 而非 <c>private</c>：<see cref="JwtSignService"/> 的 JWT 签发同样要
    /// "PEM 与 JWK 都能吃"，密钥格式识别逻辑只有这一份。
    /// </remarks>
    internal static AsymmetricAlgorithm ImportPrivateKey(string text)
    {
        AsymmetricAlgorithm? key = TryImportJwk(text, private_: true) ?? TryImportPem(text, private_: true);
        return key ?? throw new ArgumentException("key");
    }

    /// <summary>
    /// 导入公钥：JWK JSON 或 PEM（SubjectPublicKeyInfo / Pkcs1）。
    /// </summary>
    /// <param name="text">公钥文本（PEM 或 JWK JSON）。</param>
    /// <returns>可用的非对称密钥（调用方负责释放）；两种格式都识别不出时抛 <see cref="ArgumentException"/>。</returns>
    private static AsymmetricAlgorithm ImportPublicKey(string text)
    {
        AsymmetricAlgorithm? key = TryImportJwk(text, private_: false) ?? TryImportPem(text, private_: false);
        return key ?? throw new ArgumentException("key");
    }

    /// <summary>
    /// 尝试按 JWK 解析（以 '{' 开头且含 kty 字段）。
    /// </summary>
    /// <param name="text">待解析文本。</param>
    /// <param name="private_">为 <c>true</c> 时同时导入私钥参数（d / p / q / dp / dq / qi）。</param>
    /// <returns>密钥对象（调用方负责释放）；不是 JWK 或 kty 不认识时返回 <c>null</c>。</returns>
    private static AsymmetricAlgorithm? TryImportJwk(string text, bool private_)
    {
        string trimmed = text.TrimStart();
        if (!trimmed.StartsWith('{'))
        {
            return null;
        }

        using JsonDocument doc = JsonDocument.Parse(text);
        JsonElement root = doc.RootElement;
        string kty = root.TryGetProperty("kty", out var ktyEl) ? ktyEl.GetString() ?? string.Empty : string.Empty;
        if (kty == "RSA")
        {
            var rsa = RSA.Create();
            rsa.ImportParameters(new RSAParameters
            {
                Modulus = B64Url(root.GetProperty("n")),
                Exponent = B64Url(root.GetProperty("e")),
                D = private_ && root.TryGetProperty("d", out var d) ? B64Url(d) : null,
                P = private_ && root.TryGetProperty("p", out var p) ? B64Url(p) : null,
                Q = private_ && root.TryGetProperty("q", out var q) ? B64Url(q) : null,
                DP = private_ && root.TryGetProperty("dp", out var dp) ? B64Url(dp) : null,
                DQ = private_ && root.TryGetProperty("dq", out var dq) ? B64Url(dq) : null,
                InverseQ = private_ && root.TryGetProperty("qi", out var qi) ? B64Url(qi) : null,
            });
            return rsa;
        }

        if (kty == "EC")
        {
            var ec = ECDsa.Create();
            ec.ImportParameters(new ECParameters
            {
                Curve = root.TryGetProperty("crv", out var crv) ? CrvToCurve(crv.GetString()) : ECCurve.NamedCurves.nistP256,
                Q = new ECPoint { X = B64Url(root.GetProperty("x")), Y = B64Url(root.GetProperty("y")) },
                D = private_ && root.TryGetProperty("d", out var d) ? B64Url(d) : null,
            });
            return ec;
        }

        return null;
    }

    /// <summary>
    /// 尝试按 PEM 解析（自动识别 4 种块）。
    /// </summary>
    /// <param name="text">待解析文本。</param>
    /// <param name="private_">为 <c>true</c> 时按 PKCS#8 私钥导入，否则按 SPKI 公钥导入。</param>
    /// <returns>密钥对象（调用方负责释放）；不含 PEM 头时返回 <c>null</c>，格式错误时抛 <see cref="CryptographicException"/>。</returns>
    private static AsymmetricAlgorithm? TryImportPem(string text, bool private_)
    {
        if (!text.Contains("-----BEGIN"))
        {
            return null;
        }

        bool isRsaPkcs1 = text.Contains("BEGIN RSA PRIVATE KEY") || text.Contains("BEGIN RSA PUBLIC KEY");
        if (isRsaPkcs1)
        {
            var rsa = RSA.Create();
            if (private_)
            {
                rsa.ImportFromPem(text);
            }
            else
            {
                rsa.ImportFromPem(text);
            }

            return rsa;
        }

        // 先试 RSA（Pkcs8 公私钥同形），失败再试 EC
        try
        {
            var rsa = RSA.Create();
            if (private_)
            {
                rsa.ImportPkcs8PrivateKey(PemBody(text), out _);
            }
            else
            {
                rsa.ImportSubjectPublicKeyInfo(PemBody(text), out _);
            }

            return rsa;
        }
        catch (CryptographicException)
        {
            var ec = ECDsa.Create();
            if (private_)
            {
                ec.ImportPkcs8PrivateKey(PemBody(text), out _);
            }
            else
            {
                ec.ImportSubjectPublicKeyInfo(PemBody(text), out _);
            }

            return ec;
        }
    }

    /// <summary>
    /// 提取 PEM body（Base64 段）。ImportFromPem 需要整段，Pkcs8 导入需要裸字节。
    /// </summary>
    /// <param name="text">含 <c>-----BEGIN/END-----</c> 的 PEM 文本。</param>
    /// <returns>解码后的 DER 字节。</returns>
    private static byte[] PemBody(string text)
    {
        int start = text.IndexOf('\n', text.IndexOf("-----", StringComparison.Ordinal)) + 1;
        int end = text.IndexOf("-----END", StringComparison.Ordinal);
        string base64 = text[start..end].Trim();
        return Convert.FromBase64String(base64);
    }

    /// <summary>
    /// JWK 的 crv 名 → ECCurve。
    /// </summary>
    /// <param name="crv">JWK 的 <c>crv</c> 值，可为 <c>null</c>。</param>
    /// <returns>对应命名曲线；<c>null</c> 或未知取值一律退回 P-256。</returns>
    private static ECCurve CrvToCurve(string? crv) => crv switch
    {
        "P-384" => ECCurve.NamedCurves.nistP384,
        "P-521" => ECCurve.NamedCurves.nistP521,
        _ => ECCurve.NamedCurves.nistP256,
    };

    /// <summary>
    /// Base64url（无填充）解码。
    /// </summary>
    /// <param name="el">JWK 中的 Base64url 字符串节点。</param>
    /// <returns>解码后的字节；节点为空串时返回空数组。</returns>
    private static byte[] B64Url(JsonElement el)
    {
        string s = el.GetString() ?? string.Empty;
        return Convert.FromBase64String(s.Replace('-', '+').Replace('_', '/').PadRight(s.Length + ((4 - (s.Length % 4)) % 4), '='));
    }

    /// <summary>
    /// 统一组装密钥对结果（PEM + JWK）。
    /// </summary>
    /// <param name="rsa">已生成的 RSA 密钥。</param>
    /// <param name="algo">结果里的算法标识（此处应为 <c>RSA</c>）。</param>
    /// <returns>私钥/公钥的 PKCS#8、SPKI PEM 与 JWK JSON。</returns>
    private static SignatureKeyPairResult ToResult(RSA rsa, string algo)
    {
        RSAParameters priv = rsa.ExportParameters(true);
        RSAParameters pub = rsa.ExportParameters(false);
        var publicJwk = new Dictionary<string, string>
        {
            ["kty"] = "RSA",
            ["n"] = B64UrlEncode(pub.Modulus ?? []),
            ["e"] = B64UrlEncode(pub.Exponent ?? []),
        };
        var privateJwk = new Dictionary<string, string>(publicJwk)
        {
            ["d"] = B64UrlEncode(priv.D ?? []),
            ["p"] = B64UrlEncode(priv.P ?? []),
            ["q"] = B64UrlEncode(priv.Q ?? []),
            ["dp"] = B64UrlEncode(priv.DP ?? []),
            ["dq"] = B64UrlEncode(priv.DQ ?? []),
            ["qi"] = B64UrlEncode(priv.InverseQ ?? []),
        };
        return new SignatureKeyPairResult(
            algo,
            rsa.ExportPkcs8PrivateKeyPem(),
            rsa.ExportSubjectPublicKeyInfoPem(),
            JsonSerializer.Serialize(privateJwk),
            JsonSerializer.Serialize(publicJwk));
    }

    /// <summary>
    /// 统一组装 EC 密钥对结果。
    /// </summary>
    /// <param name="ec">已生成的 ECDSA 密钥。</param>
    /// <param name="algo">结果里的算法标识（此处应为 <c>EC</c>）。</param>
    /// <returns>私钥/公钥的 PKCS#8、SPKI PEM 与 JWK JSON（含 <c>crv</c>）。</returns>
    private static SignatureKeyPairResult ToResult(ECDsa ec, string algo)
    {
        ECParameters priv = ec.ExportParameters(true);
        ECParameters pub = ec.ExportParameters(false);
        string crv = ec.KeySize switch
        {
            384 => "P-384",
            521 => "P-521",
            _ => "P-256",
        };
        var publicJwk = new Dictionary<string, string>
        {
            ["kty"] = "EC",
            ["crv"] = crv,
            ["x"] = B64UrlEncode(pub.Q.X ?? []),
            ["y"] = B64UrlEncode(pub.Q.Y ?? []),
        };
        var privateJwk = new Dictionary<string, string>(publicJwk)
        {
            ["d"] = B64UrlEncode(priv.D ?? []),
        };
        return new SignatureKeyPairResult(
            algo,
            ec.ExportPkcs8PrivateKeyPem(),
            ec.ExportSubjectPublicKeyInfoPem(),
            JsonSerializer.Serialize(privateJwk),
            JsonSerializer.Serialize(publicJwk));
    }

    /// <summary>
    /// Base64url 编码（无填充）。
    /// </summary>
    /// <param name="bytes">原始字节。</param>
    /// <returns>去掉 <c>=</c> 填充、<c>+</c> / <c>/</c> 换成 <c>-</c> / <c>_</c> 的字符串。</returns>
    private static string B64UrlEncode(byte[] bytes)
        => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>
    /// 解码请求数据并检查上限。
    /// </summary>
    /// <param name="base64">待签/待验数据的 Base64，可为 <c>null</c>（按空串处理）。</param>
    /// <returns>解码后的原始字节，长度不超过 8 MB。</returns>
    private static byte[] DecodeData(string? base64)
    {
        byte[] data = Convert.FromBase64String(base64 ?? string.Empty);
        if (data.Length > MaxDataBytes)
        {
            throw new ArgumentException("data too large");
        }

        return data;
    }
}

/// <summary>
/// 密钥对生成请求。
/// </summary>
/// <param name="Algo">"rsa" 或 "ec"。</param>
/// <param name="RsaKeySize">RSA 位长（2048/3072/4096）。</param>
/// <param name="EcCurve">EC 曲线（P-256/P-384/P-521）。</param>
public sealed record GenerateKeyPairRequest(string Algo, int RsaKeySize = 2048, string EcCurve = "P-256");

/// <summary>
/// 密钥对生成结果。
/// </summary>
/// <param name="Algo">算法。</param>
/// <param name="PrivatePem">私钥 PEM（PKCS#8）。</param>
/// <param name="PublicPem">公钥 PEM（SPKI）。</param>
/// <param name="PrivateJwk">私钥 JWK JSON。</param>
/// <param name="PublicJwk">公钥 JWK JSON。</param>
public sealed record SignatureKeyPairResult(
    string Algo,
    string PrivatePem,
    string PublicPem,
    string PrivateJwk,
    string PublicJwk);

/// <summary>
/// 签名请求。
/// </summary>
/// <param name="PrivateKey">PEM 或 JWK。</param>
/// <param name="DataBase64">待签数据。</param>
/// <param name="Padding">RSA 填充：pss（默认）/ pkcs1；ECDSA 忽略。</param>
public sealed record SignRequest(string PrivateKey, string DataBase64, string Padding = "pss");

/// <summary>
/// 签名结果。
/// </summary>
/// <param name="SignatureBase64">签名（Base64）。</param>
/// <param name="SignatureHex">签名（小写十六进制）。</param>
/// <param name="KeyInfo">密钥描述。</param>
/// <param name="Padding">实际使用的填充 / 编码。</param>
/// <param name="Hash">哈希算法。</param>
public sealed record SignatureSignResult(
    string SignatureBase64,
    string SignatureHex,
    string KeyInfo,
    string Padding,
    string Hash);

/// <summary>
/// 验签请求。
/// </summary>
/// <param name="PublicKey">PEM 或 JWK。</param>
/// <param name="DataBase64">数据。</param>
/// <param name="SignatureBase64">签名（Base64）。</param>
public sealed record VerifyRequest(string PublicKey, string DataBase64, string SignatureBase64);

/// <summary>
/// 验签结果。
/// </summary>
/// <param name="Valid">是否通过。</param>
/// <param name="Matched">命中的方案（如 rsa-pss）。</param>
/// <param name="Tried">尝试过的方案列表。</param>
public sealed record SignatureVerifyResult(bool Valid, string Matched, IReadOnlyList<string> Tried);
