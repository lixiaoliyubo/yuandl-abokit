// 【宿主桥接】Yuandl.DevTools/Bridge/ai/NativeBridge.Translate.cs
// 【前端入口】Yuandl.Web/src/api/host.ts —— hostApi.translator.*
// 【调用链】页面 .vue → hostApi.translator.<方法> → invokeDomain → 本文件方法 → Yuandl.Services.Translate
using System.Text.Json.Nodes;
using Yuandl.Services.Translate;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>native</c> 域 —— 多引擎翻译（移植自「开发工具集」Yuandl.Extensions.Translator）。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么放宿主</b>：Bing / DeepL 网页端点无 CORS 头，页面 fetch 必被浏览器拦；
/// HttpClient 只有原生进程能用。引擎实现见 <see cref="TranslateService"/>。
/// </para>
/// <para>
/// <b>密钥边界</b>：百度 / 有道 / 微软 / DeepL / 自定义 API 的密钥落在
/// <c>appsettings.json</c> 的 <c>Translator</c> 段（与 AI Key 同一文件同一纪律）——
/// 只许出现在 <see cref="GetTranslatorConfig"/> 的返回里，不进日志、不进事件回推。
/// </para>
/// </remarks>
public sealed partial class NativeBridge
{
    /// <summary>
    /// 翻译一段文本（按引擎键分发到各引擎）。
    /// </summary>
    /// <param name="requestJson"><c>{ "engine": "bing", "text": "hello", "from": "auto", "to": "zh-CN" }</c>。</param>
    /// <returns>返回 <c>{ ok, text, detected, error }</c>；参数缺失回 <c>InvalidParams</c>，引擎异常折成 <c>ok:false</c> 的成功 JSON。</returns>
    public async Task<string> Translate(string requestJson)
    {
        TranslateRequest? request;
        try
        {
            request = BridgeJson.Deserialize<TranslateRequest>(requestJson ?? string.Empty);
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson("InvalidParams", ex.Message);
        }

        if (request is null || string.IsNullOrWhiteSpace(request.Engine) || string.IsNullOrWhiteSpace(request.Text))
        {
            return BridgeResult.FailJson("InvalidParams", string.Empty, "pages.host.errors.InvalidParams");
        }

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        TranslateOutcome outcome = await TranslateService
            .TranslateAsync(request, timeout.Token)
            .ConfigureAwait(false);
        return BridgeResult.OkJson(outcome);
    }

    /// <summary>
    /// 读取翻译引擎配置（appsettings 的 <c>Translator</c> 段原值，与设置页「原值回读」同一纪律）。
    /// </summary>
    /// <returns>返回 <c>{ config }</c>；读取异常回 <c>TranslatorConfigReadFailed</c>。</returns>
    public Task<string> GetTranslatorConfig()
    {
        try
        {
            return Task.FromResult(BridgeResult.OkJson(new { config = TranslateConfigStore.Read() }));
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJson("TranslatorConfigReadFailed", ex.Message, "pages.host.detail.readFailed", new { detail = ex.Message }));
        }
    }

    /// <summary>
    /// 合并保存翻译引擎配置（按键合并，不抹掉未提交的键）。
    /// </summary>
    /// <param name="json"><c>{ "Baidu": { "AppId": "…", "Key": "…" } }</c> 形状的子树。</param>
    /// <returns>返回 <c>{ saved, applied }</c>；JSON 非法回 <c>InvalidParams</c>，未落盘回 <c>TranslatorConfigWriteFailed</c>。</returns>
    public Task<string> SaveTranslatorConfig(string json)
    {
        if (string.IsNullOrWhiteSpace(json) || JsonNode.Parse(json) is not JsonObject patch)
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidParams", string.Empty, "pages.host.errors.InvalidParams"));
        }

        try
        {
            IReadOnlyList<string> applied = TranslateConfigStore.Save(patch);
            if (applied.Count == 0)
            {
                return Task.FromResult(BridgeResult.FailJson("TranslatorConfigWriteFailed", string.Empty, "pages.host.errors.SettingsWriteRejected"));
            }

            return Task.FromResult(BridgeResult.OkJson(new { saved = true, applied }));
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJson("TranslatorConfigWriteFailed", ex.Message, "pages.host.detail.writeFailed", new { detail = ex.Message }));
        }
    }
}
