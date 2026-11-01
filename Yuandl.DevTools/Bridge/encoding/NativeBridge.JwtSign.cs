// 【宿主桥接】Yuandl.DevTools/Bridge/encoding/NativeBridge.JwtSign.cs
// 【前端入口】Yuandl.Web/src/api/host.ts —— hostApi.native.*
// 【调用链】页面 .vue → hostApi.<域>.<方法> → invokeDomain → 本文件方法 → Yuandl.Platform / Yuandl.Services 服务层
using Yuandl.Common.Bridge;
using Yuandl.Services.Crypto;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>native</c> 域 —— JWT 非对称签发（#40）。
/// </summary>
/// <remarks>
/// 只有"签名"这一步需要宿主：RS / PS / ES 都要私钥，而前端不该持有用户的私钥副本。
/// 组装 header/payload、Base64URL 编码、`exp`/`kid` 处理都在前端完成，
/// 这里收到的就是待签名的 `header.payload` 文本。
/// </remarks>
public sealed partial class NativeBridge
{
    /// <summary>
    /// 用私钥给 JWT 的 `header.payload` 签名，返回 Base64URL 签名片段。
    /// </summary>
    /// <param name="requestJson"><see cref="JwtSignRequest"/> 的 JSON。</param>
    /// <returns>成功时 <see cref="JwtSignResult"/>；失败时带词条键的错误信封。</returns>
    public async Task<string> JwtSign(string requestJson)
    {
        try
        {
            JwtSignRequest request = BridgeJson.Deserialize<JwtSignRequest>(requestJson ?? string.Empty)
                ?? throw new HostMessageException("pages.jwtIssue.errors.privateKey");

            JwtSignResult result = await Task.Run(() => JwtSignService.Sign(request));
            return BridgeResult.OkJson(result);
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJsonFromException("JwtSignFailed", ex);
        }
    }
}
