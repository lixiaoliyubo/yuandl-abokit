// 【宿主桥接】Yuandl.DevTools/Bridge/encoding/NativeBridge.Signature.cs
// 【前端入口】Yuandl.Web/src/api/host.ts —— hostApi.native.*
// 【调用链】页面 .vue → hostApi.<域>.<方法> → invokeDomain → 本文件方法 → Yuandl.Platform / Yuandl.Services 服务层
using System.Security.Cryptography;
using Yuandl.Common.Bridge;
using Yuandl.Services.Crypto;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>native</c> 域 —— RSA / ECDSA 签名验证（#36）。
/// </summary>
public sealed partial class NativeBridge
{
    /// <summary>
    /// 生成密钥对（RSA/ECDSA，输出 PEM + JWK）。
    /// </summary>
    /// <param name="requestJson"><c>{ "algo": "rsa", "rsaKeySize": 2048, "ecCurve": "P-256" }</c></param>
    /// <returns>桥接 JSON：成功为密钥对结果（PEM + JWK），失败为错误码 <c>SignatureKeyGenFailed</c> 与异常信息。</returns>
    public async Task<string> SignatureGenerateKeyPair(string requestJson)
    {
        try
        {
            GenerateKeyPairRequest request = BridgeJson.Deserialize<GenerateKeyPairRequest>(requestJson ?? string.Empty)
                ?? throw new ArgumentException("requestJson is required");

            SignatureKeyPairResult result = await Task.Run(() => SignatureService.GenerateKeyPair(request));
            return BridgeResult.OkJson(result);
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson("SignatureKeyGenFailed", ex.Message);
        }
    }

    /// <summary>
    /// 对数据签名。
    /// </summary>
    /// <param name="requestJson"><see cref="SignRequest"/></param>
    /// <returns>桥接 JSON：成功为签名结果，失败为错误码 <c>SignatureSignFailed</c> 与异常信息。</returns>
    public async Task<string> SignatureSign(string requestJson)
    {
        try
        {
            SignRequest request = BridgeJson.Deserialize<SignRequest>(requestJson ?? string.Empty)
                ?? throw new ArgumentException("requestJson is required");

            SignatureSignResult result = await Task.Run(() => SignatureService.Sign(request));
            return BridgeResult.OkJson(result);
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson("SignatureSignFailed", ex.Message);
        }
    }

    /// <summary>
    /// 验签（RSA 自动试 PSS/PKCS1，ECDSA 自动试 DER/裸 r||s）。
    /// </summary>
    /// <param name="requestJson"><see cref="VerifyRequest"/></param>
    /// <returns>桥接 JSON：成功为验签结果（含命中的填充/编码方式），失败为错误码 <c>SignatureVerifyFailed</c> 与异常信息。</returns>
    public async Task<string> SignatureVerify(string requestJson)
    {
        try
        {
            VerifyRequest request = BridgeJson.Deserialize<VerifyRequest>(requestJson ?? string.Empty)
                ?? throw new ArgumentException("requestJson is required");

            SignatureVerifyResult result = await Task.Run(() => SignatureService.Verify(request));
            return BridgeResult.OkJson(result);
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson("SignatureVerifyFailed", ex.Message);
        }
    }
}
