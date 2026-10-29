using Yuandl.Common.Bridge;
using Yuandl.Services.Network;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>native</c> 域 —— Nginx / Caddy 配置校验（§2.7）。
/// </summary>
public sealed partial class NativeBridge
{
    /// <summary>探测本机 nginx / caddy 安装情况。</summary>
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

    /// <summary>用本机 nginx / caddy 真校验配置文本。</summary>
    /// <param name="requestJson"><c>{ "engine": "nginx" | "caddy", "configText": "..." }</c></param>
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

/// <summary>校验请求。</summary>
/// <param name="Engine">nginx / caddy。</param>
/// <param name="ConfigText">配置文本。</param>
public sealed record WebServerValidateRequest(string Engine, string ConfigText);
