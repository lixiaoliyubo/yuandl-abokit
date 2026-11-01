// 【宿主桥接】Yuandl.DevTools/Bridge/network/NativeBridge.WebServerConfig.cs
// 【前端入口】Yuandl.Web/src/api/host.ts —— hostApi.native.*
// 【调用链】页面 .vue → hostApi.<域>.<方法> → invokeDomain → 本文件方法 → Yuandl.Platform / Yuandl.Services 服务层
using Yuandl.Common.Bridge;
using Yuandl.Services.Network;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>native</c> 域 —— Nginx / Caddy 配置校验（§2.7）。
/// </summary>
public sealed partial class NativeBridge
{
    /// <summary>
    /// 探测本机 nginx / caddy 安装情况。
    /// </summary>
    /// <returns>桥接 JSON：成功为探测结果（各引擎是否安装及路径），失败为错误码 <c>WebServerDetectFailed</c> 与异常信息。</returns>
    public async Task<string> WebServerDetect()
    {
        try
        {
            WebServerDetectResult result = await Task.Run(WebServerConfigService.Detect);
            return BridgeResult.OkJson(result);
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson("WebServerDetectFailed", ex.Message);
        }
    }

    /// <summary>
    /// 用本机 nginx / caddy 真校验配置文本。
    /// </summary>
    /// <param name="requestJson"><c>{ "engine": "nginx" | "caddy", "configText": "..." }</c></param>
    /// <returns>桥接 JSON：成功为校验结果（是否通过 + 原始输出），配置为空回 <c>InvalidParams</c>，失败为错误码 <c>WebServerValidateFailed</c>。</returns>
    public async Task<string> WebServerValidate(string requestJson)
    {
        try
        {
            WebServerValidateRequest request = BridgeJson.Deserialize<WebServerValidateRequest>(requestJson ?? string.Empty)
                ?? throw new ArgumentException("requestJson is required");

            if (string.IsNullOrWhiteSpace(request.ConfigText))
            {
                return BridgeResult.FailJson("InvalidParams", string.Empty);
            }

            WebServerValidateResult result = request.Engine == "caddy"
                ? await WebServerConfigService.ValidateCaddy(request.ConfigText)
                : await WebServerConfigService.ValidateNginx(request.ConfigText);
            return BridgeResult.OkJson(result);
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson("WebServerValidateFailed", ex.Message);
        }
    }
}

/// <summary>
/// 校验请求。
/// </summary>
/// <param name="Engine">nginx / caddy。</param>
/// <param name="ConfigText">配置文本。</param>
public sealed record WebServerValidateRequest(string Engine, string ConfigText);
