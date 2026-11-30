// 【模块】src/Yuandl.Services/Translate/TranslateService.cs
// 【前端入口】经宿主桥接 NativeBridge.Translate 暴露 —— 前端 hostApi.translator.*（Yuandl.Web/src/api/host.ts）
// 【来源】移植自「开发工具集」Yuandl.Extensions.Translator（原库与 WPF/MVVM/Newtonsoft 深耦合，
//         此处只保留引擎请求逻辑，改用 HttpClient + System.Text.Json，配置落 appsettings 的 Translator 段）
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Yuandl.Services.Config;

namespace Yuandl.Services.Translate;

/// <summary>
/// 翻译请求。
/// </summary>
/// <param name="Engine">引擎键：<c>bing</c> / <c>microsoft</c> / <c>baidu</c> / <c>youdao</c> / <c>deepl</c> / <c>api</c>。</param>
/// <param name="Text">原文。</param>
/// <param name="From">源语言（规范代码，<c>auto</c> 表示自动检测）。</param>
/// <param name="To">目标语言（规范代码）。</param>
public sealed record TranslateRequest(string Engine, string Text, string From, string To);

/// <summary>
/// 翻译结果。
/// </summary>
/// <param name="Ok">是否成功。</param>
/// <param name="Text">译文；失败时为空。</param>
/// <param name="Detected">引擎检测到的源语言（引擎返回才有）。</param>
/// <param name="Error">失败原因；成功时为 <c>null</c>。</param>
public sealed record TranslateOutcome(bool Ok, string Text, string? Detected, string? Error);

/// <summary>
/// 翻译引擎配置（appsettings.json 的 <c>Translator</c> 段）。
/// </summary>
public static class TranslateConfigStore
{
    /// <summary>
    /// 配置根段名（须与 <c>AppSettingsStore.WritableRoots</c> 的登记一致）。
    /// </summary>
    public const string Section = "Translator";

    /// <summary>
    /// 读取整段配置（缺段时返回空对象结构，前端按空串渲染表单）。
    /// </summary>
    /// <returns>配置树 JSON 节点；文件缺段时为空对象。</returns>
    public static JsonObject Read()
    {
        JsonObject tree = AppSettingsStore.ReadTree();
        return tree[Section] as JsonObject ?? [];
    }

    /// <summary>
    /// 合并保存配置（按键合并，不抹掉未提交的键）。
    /// </summary>
    /// <param name="patch">要写入的子树（如 <c>{ "Baidu": { "AppId": "…" } }</c>）。</param>
    /// <returns>实际写入的根段名列表（空列表表示白名单未放行，调用方须判假成功）。</returns>
    public static IReadOnlyList<string> Save(JsonObject patch)
    {
        string wrapper = new JsonObject { [Section] = patch.DeepClone() }.ToJsonString();
        return AppSettingsStore.Merge(wrapper);
    }
}

/// <summary>
/// 多引擎翻译服务（Bing 免密钥 / 微软 / 百度 / 有道 / DeepL / 自定义 API）。
/// </summary>
/// <remarks>
/// <para>
/// <b>引擎来源</b>：请求构造与签名算法逐一移植自原「开发工具集」的
/// TranslatorBing / TranslatorMicrosoft / TranslatorBaidu / TranslatorYoudao / TranslatorDeepL / TranslatorApi；
/// 引擎各自的语种代码映射随移植（各家代码表不一致，不能共用一份）。
/// </para>
/// <para>
/// <b>为什么放宿主</b>：Bing / DeepL 网页端点不允许浏览器跨域（无 CORS 头），
/// 页面直接 fetch 必被拦；只有原生进程的 HttpClient 不受 CORS 约束。
/// </para>
/// </remarks>
public static class TranslateService
{
    /// <summary>
    /// 共享 HttpClient（进程级复用，避免每请求握手）。
    /// </summary>
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };

    /// <summary>
    /// 桌面浏览器 UA（Bing 网页端点会按 UA 发牌，缺 UA 直接 403）。
    /// </summary>
    private const string DesktopUa =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0.0.0 Safari/537.36";

    /// <summary>
    /// 统一入口：按引擎键分发（引擎内已含密钥校验，缺密钥回失败结果而非抛异常）。
    /// </summary>
    /// <param name="request">翻译请求（引擎键 + 原文 + 规范语种对）。</param>
    /// <param name="cancel">取消令牌。</param>
    /// <returns>翻译结果（永不抛异常 —— 引擎异常统一折成 <see cref="TranslateOutcome"/>）。</returns>
    public static async Task<TranslateOutcome> TranslateAsync(TranslateRequest request, CancellationToken cancel)
    {
        string text = request.Text ?? string.Empty;
        if (text.Length == 0)
        {
            return new TranslateOutcome(false, string.Empty, null, "Text is empty");
        }

        try
        {
            return request.Engine switch
            {
                "bing" => await BingAsync(text, request.From, request.To, cancel).ConfigureAwait(false),
                "microsoft" => await MicrosoftAsync(text, request.From, request.To, cancel).ConfigureAwait(false),
                "baidu" => await BaiduAsync(text, request.From, request.To, cancel).ConfigureAwait(false),
                "youdao" => await YoudaoAsync(text, request.From, request.To, cancel).ConfigureAwait(false),
                "deepl" => await DeepLAsync(text, request.From, request.To, cancel).ConfigureAwait(false),
                "api" => await GenericApiAsync(text, request.From, request.To, cancel).ConfigureAwait(false),
                _ => new TranslateOutcome(false, string.Empty, null, $"Unknown engine: {request.Engine}"),
            };
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new TranslateOutcome(false, string.Empty, null, ex.Message);
        }
    }

    /* Bing（免密钥）                                                            */

    /// <summary>
    /// Bing 网页翻译（cn.bing.com/ttranslatev3，免密钥）。
    /// </summary>
    /// <remarks>
    /// 两段式：先 GET /translator/ 抓 <c>IG</c> 与 <c>AbusePreventionHelper</c> 里的 token/key，
    /// 再 POST 正文。token 有时效（约 1 小时），每次请求现抓不缓存 —— 量大时可加缓存。
    /// </remarks>
    /// <param name="text">原文。</param>
    /// <param name="from">规范源语言。</param>
    /// <param name="to">规范目标语言。</param>
    /// <param name="cancel">取消令牌。</param>
    /// <returns>翻译结果。</returns>
    private static async Task<TranslateOutcome> BingAsync(string text, string from, string to, CancellationToken cancel)
    {
        using HttpRequestMessage init = new(HttpMethod.Get, "https://cn.bing.com/translator/");
        init.Headers.UserAgent.ParseAdd(DesktopUa);
        init.Headers.Referrer = new Uri("https://cn.bing.com/translator/");
        using HttpResponseMessage initResp = await Http.SendAsync(init, cancel).ConfigureAwait(false);
        string initBody = await initResp.Content.ReadAsStringAsync(cancel).ConfigureAwait(false);

        string ig = Regex.Match(initBody, ",IG:\"(.*?)\",").Groups[1].Value;
        Match tokenMatch = Regex.Match(initBody, "AbusePreventionHelper = \\[(\\d+),\\\"([A-Za-z0-9-_]+)");
        string token = tokenMatch.Groups[2].Value;
        string key = tokenMatch.Groups[1].Value;

        if (ig.Length == 0 || token.Length == 0)
        {
            return new TranslateOutcome(false, string.Empty, null, "Bing token not found (page structure changed?)");
        }

        var form = new Dictionary<string, string>
        {
            ["fromLang"] = BingLang(from),
            ["text"] = text,
            ["to"] = BingLang(to),
            ["token"] = token,
            ["key"] = key,
            ["tryFetchingGenderDebiasedTranslations"] = "true",
        };

        using HttpRequestMessage post = new(HttpMethod.Post, $"https://cn.bing.com/ttranslatev3?isVertical=1&IG={ig}&IID=translator.5025.1");
        post.Headers.UserAgent.ParseAdd(DesktopUa);
        post.Headers.Referrer = new Uri("https://cn.bing.com/translator/");
        post.Content = new FormUrlEncodedContent(form);

        using HttpResponseMessage resp = await Http.SendAsync(post, cancel).ConfigureAwait(false);
        string body = await resp.Content.ReadAsStringAsync(cancel).ConfigureAwait(false);
        if (JsonNode.Parse(body) is not JsonArray arr || arr.Count == 0)
        {
            return new TranslateOutcome(false, string.Empty, null, $"Bing response unexpected: {Truncate(body)}");
        }

        JsonObject first = arr[0] as JsonObject ?? [];
        string result = first["translations"]?[0]?["text"]?.ToString() ?? string.Empty;
        string detected = first["detectedLanguage"]?["language"]?.ToString() ?? string.Empty;
        return result.Length == 0
            ? new TranslateOutcome(false, string.Empty, null, $"Bing returned no text: {Truncate(body)}")
            : new TranslateOutcome(true, result, detected, null);
    }

    /// <summary>
    /// 规范语种 → Bing 代码。
    /// </summary>
    /// <param name="lang">规范语种代码。</param>
    /// <returns>Bing 端语种代码（不支持时原样返回，由引擎报错）。</returns>
    private static string BingLang(string lang) => lang switch
    {
        "auto" => "auto-detect",
        "zh-CN" => "zh-Hans",
        "zh-TW" => "zh-Hant",
        "pt" => "pt-PT",
        "mn" => "mn-Cyrl",
        _ => lang,
    };

    /* 微软官方（需 Key + Region）                                                */

    /// <summary>
    /// 微软 Azure 文本翻译官方 API（需订阅 Key 与区域）。
    /// </summary>
    /// <param name="text">原文。</param>
    /// <param name="from">规范源语言（auto 省略 from 参数）。</param>
    /// <param name="to">规范目标语言。</param>
    /// <param name="cancel">取消令牌。</param>
    /// <returns>翻译结果。</returns>
    private static async Task<TranslateOutcome> MicrosoftAsync(string text, string from, string to, CancellationToken cancel)
    {
        JsonObject cfg = TranslateConfigStore.Read()["Microsoft"] as JsonObject ?? [];
        string key = cfg["Key"]?.ToString() ?? string.Empty;
        string region = cfg["Region"]?.ToString() ?? string.Empty;
        if (key.Length == 0)
        {
            return new TranslateOutcome(false, string.Empty, null, "Microsoft key not configured");
        }

        string query = "api-version=3.0&to=" + Uri.EscapeDataString(MicrosoftLang(to));
        if (from != "auto")
        {
            query += "&from=" + Uri.EscapeDataString(MicrosoftLang(from));
        }

        using HttpRequestMessage req = new(HttpMethod.Post, "https://api.cognitive.microsofttranslator.com/translate?" + query);
        req.Headers.Add("Ocp-Apim-Subscription-Key", key);
        if (region.Length > 0)
        {
            req.Headers.Add("Ocp-Apim-Subscription-Region", region);
        }

        req.Content = new StringContent(JsonSerializer.Serialize(new[] { new { Text = text } }), Encoding.UTF8, "application/json");

        using HttpResponseMessage resp = await Http.SendAsync(req, cancel).ConfigureAwait(false);
        string body = await resp.Content.ReadAsStringAsync(cancel).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
        {
            return new TranslateOutcome(false, string.Empty, null, $"Microsoft {((int)resp.StatusCode)}: {Truncate(body)}");
        }

        if (JsonNode.Parse(body) is not JsonArray arr || arr.Count == 0)
        {
            return new TranslateOutcome(false, string.Empty, null, "Microsoft response unexpected");
        }

        JsonObject first = arr[0] as JsonObject ?? [];
        string result = first["translations"]?[0]?["text"]?.ToString() ?? string.Empty;
        string detected = first["detectedLanguage"]?["language"]?.ToString() ?? string.Empty;
        return new TranslateOutcome(true, result, detected, null);
    }

    /// <summary>
    /// 规范语种 → 微软代码。
    /// </summary>
    /// <param name="lang">规范语种代码。</param>
    /// <returns>微软端语种代码。</returns>
    private static string MicrosoftLang(string lang) => lang switch
    {
        "zh-TW" => "zh-Hant",
        "pt" => "pt-PT",
        "mn" => "mn-Cyrl",
        _ => lang,
    };

    /* 百度（需 AppId + Key，MD5 签名）                                            */

    /// <summary>
    /// 百度翻译开放平台 API（通用翻译版）。
    /// </summary>
    /// <remarks>
    /// 签名 = MD5(appid + q + salt + 密钥)（32 位小写）。多行文本按 <c>\n</c> 拆成多段，
    /// 响应 <c>trans_result</c> 是数组，逐段拼接回去。
    /// </remarks>
    /// <param name="text">原文。</param>
    /// <param name="from">规范源语言。</param>
    /// <param name="to">规范目标语言。</param>
    /// <param name="cancel">取消令牌。</param>
    /// <returns>翻译结果。</returns>
    private static async Task<TranslateOutcome> BaiduAsync(string text, string from, string to, CancellationToken cancel)
    {
        JsonObject cfg = TranslateConfigStore.Read()["Baidu"] as JsonObject ?? [];
        string appId = cfg["AppId"]?.ToString() ?? string.Empty;
        string appKey = cfg["Key"]?.ToString() ?? string.Empty;
        if (appId.Length == 0 || appKey.Length == 0)
        {
            return new TranslateOutcome(false, string.Empty, null, "Baidu AppId/Key not configured");
        }

        string salt = Random.Shared.Next(100000).ToString(CultureInfo.InvariantCulture);
        string sign = Md5Hex(appId + text + salt + appKey);

        var form = new Dictionary<string, string>
        {
            ["q"] = text,
            ["from"] = BaiduLang(from),
            ["to"] = BaiduLang(to),
            ["appid"] = appId,
            ["salt"] = salt,
            ["sign"] = sign,
        };

        using HttpResponseMessage resp = await Http.PostAsync("https://fanyi-api.baidu.com/api/trans/vip/translate", new FormUrlEncodedContent(form), cancel).ConfigureAwait(false);
        string body = await resp.Content.ReadAsStringAsync(cancel).ConfigureAwait(false);

        if (JsonNode.Parse(body) is not JsonObject obj)
        {
            return new TranslateOutcome(false, string.Empty, null, $"Baidu response unexpected: {Truncate(body)}");
        }

        string? errorCode = obj["error_code"]?.ToString();
        if (errorCode is not null)
        {
            string msg = obj["error_msg"]?.ToString() ?? errorCode;
            return new TranslateOutcome(false, string.Empty, null, $"Baidu {errorCode}: {msg}");
        }

        if (obj["trans_result"] is not JsonArray rows || rows.Count == 0)
        {
            return new TranslateOutcome(false, string.Empty, null, "Baidu returned no result");
        }

        string result = string.Join("\n", rows.Select(r => r?["dst"]?.ToString() ?? string.Empty));
        return new TranslateOutcome(true, result, obj["from"]?.ToString(), null);
    }

    /// <summary>
    /// 规范语种 → 百度代码。
    /// </summary>
    /// <param name="lang">规范语种代码。</param>
    /// <returns>百度端语种代码；不支持返回原值。</returns>
    private static string BaiduLang(string lang) => lang switch
    {
        "zh-CN" => "zh",
        "zh-TW" => "cht",
        "pt" => "pt",
        "mn" => "mn",
        "km" => "hkm",
        _ => lang,
    };

    /* 有道（需 AppId + Key，V3 签名）                                            */

    /// <summary>
    /// 有道智云文本翻译 API（V3 签名）。
    /// </summary>
    /// <remarks>
    /// 签名 = SHA256(appKey + input(q) + salt + curtime + appSecret)，其中
    /// <c>input</c>：q 长度 ≤ 20 原样，否则取前 10 + 长度 + 后 10（官方防截断规则）。
    /// </remarks>
    /// <param name="text">原文。</param>
    /// <param name="from">规范源语言。</param>
    /// <param name="to">规范目标语言。</param>
    /// <param name="cancel">取消令牌。</param>
    /// <returns>翻译结果。</returns>
    private static async Task<TranslateOutcome> YoudaoAsync(string text, string from, string to, CancellationToken cancel)
    {
        JsonObject cfg = TranslateConfigStore.Read()["Youdao"] as JsonObject ?? [];
        string appId = cfg["AppId"]?.ToString() ?? string.Empty;
        string appKey = cfg["Key"]?.ToString() ?? string.Empty;
        if (appId.Length == 0 || appKey.Length == 0)
        {
            return new TranslateOutcome(false, string.Empty, null, "Youdao AppId/Key not configured");
        }

        string salt = Guid.NewGuid().ToString("N");
        string curtime = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        string input = text.Length <= 20 ? text : text[..10] + text.Length + text[^10..];
        string sign = Sha256Hex(appKey + input + salt + curtime + appKey);

        var form = new Dictionary<string, string>
        {
            ["q"] = text,
            ["from"] = YoudaoLang(from),
            ["to"] = YoudaoLang(to),
            ["appKey"] = appId,
            ["salt"] = salt,
            ["curtime"] = curtime,
            ["signType"] = "v3",
            ["sign"] = sign,
        };

        using HttpResponseMessage resp = await Http.PostAsync("https://openapi.youdao.com/api", new FormUrlEncodedContent(form), cancel).ConfigureAwait(false);
        string body = await resp.Content.ReadAsStringAsync(cancel).ConfigureAwait(false);

        if (JsonNode.Parse(body) is not JsonObject obj)
        {
            return new TranslateOutcome(false, string.Empty, null, $"Youdao response unexpected: {Truncate(body)}");
        }

        string? errorCode = obj["errorCode"]?.ToString();
        if (errorCode is not null && errorCode != "0")
        {
            return new TranslateOutcome(false, string.Empty, null, $"Youdao errorCode {errorCode}");
        }

        if (obj["translation"] is not JsonArray rows || rows.Count == 0)
        {
            return new TranslateOutcome(false, string.Empty, null, "Youdao returned no result");
        }

        string result = string.Join("\n", rows.Select(r => r?.ToString() ?? string.Empty));
        return new TranslateOutcome(true, result, obj["l"]?.ToString(), null);
    }

    /// <summary>
    /// 规范语种 → 有道代码。
    /// </summary>
    /// <param name="lang">规范语种代码。</param>
    /// <returns>有道端语种代码；不支持返回原值。</returns>
    private static string YoudaoLang(string lang) => lang switch
    {
        "zh-CN" => "zh-CHS",
        "zh-TW" => "zh-CHT",
        "ja" => "jp",
        "ko" => "kor",
        "fr" => "fra",
        "es" => "spa",
        "pt" => "pt",
        "vi" => "vie",
        "ms" => "may",
        "mn" => "mn",
        _ => lang,
    };

    /* DeepL（免密钥走网页 jsonrpc；配了 Key 走官方 REST）                          */

    /// <summary>
    /// DeepL 翻译。
    /// </summary>
    /// <remarks>
    /// 未配 Key：走网页端 <c>www2.deepl.com/jsonrpc</c>（LMT_handle_texts，请求体里的
    /// "method" 须按 id 规则加空格 —— 服务端按请求体形状反爬，移植自原库，勿"美化"）。
    /// 配了 Key：官方 REST <c>/v2/translate</c>，免费 Key（<c>:fx</c> 结尾）走 api-free 域。
    /// </remarks>
    /// <param name="text">原文。</param>
    /// <param name="from">规范源语言。</param>
    /// <param name="to">规范目标语言。</param>
    /// <param name="cancel">取消令牌。</param>
    /// <returns>翻译结果。</returns>
    private static async Task<TranslateOutcome> DeepLAsync(string text, string from, string to, CancellationToken cancel)
    {
        JsonObject cfg = TranslateConfigStore.Read()["DeepL"] as JsonObject ?? [];
        string key = cfg["Key"]?.ToString() ?? string.Empty;

        if (key.Length == 0)
        {
            return await DeepLWebAsync(text, from, to, cancel).ConfigureAwait(false);
        }

        string host = key.EndsWith(":fx", StringComparison.Ordinal) ? "https://api-free.deepl.com" : "https://api.deepl.com";
        var form = new Dictionary<string, string>
        {
            ["text"] = text,
            ["target_lang"] = DeepLLang(to),
        };
        if (from != "auto")
        {
            form["source_lang"] = DeepLLang(from);
        }

        using HttpRequestMessage req = new(HttpMethod.Post, host + "/v2/translate");
        req.Headers.Add("Authorization", "DeepL-Auth-Key " + key);
        req.Content = new FormUrlEncodedContent(form);

        using HttpResponseMessage resp = await Http.SendAsync(req, cancel).ConfigureAwait(false);
        string body = await resp.Content.ReadAsStringAsync(cancel).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
        {
            return new TranslateOutcome(false, string.Empty, null, $"DeepL {((int)resp.StatusCode)}: {Truncate(body)}");
        }

        string result = (JsonNode.Parse(body) as JsonObject)?["translations"]?[0]?["text"]?.ToString() ?? string.Empty;
        string detected = (JsonNode.Parse(body) as JsonObject)?["translations"]?[0]?["detected_source_language"]?.ToString() ?? string.Empty;
        return result.Length == 0
            ? new TranslateOutcome(false, string.Empty, null, "DeepL returned no text")
            : new TranslateOutcome(true, result, detected, null);
    }

    /// <summary>
    /// DeepL 网页端 jsonrpc（免密钥）。
    /// </summary>
    /// <param name="text">原文（按行拆成多段，服务端逐段回译后拼接）。</param>
    /// <param name="from">规范源语言。</param>
    /// <param name="to">规范目标语言。</param>
    /// <param name="cancel">取消令牌。</param>
    /// <returns>翻译结果。</returns>
    private static async Task<TranslateOutcome> DeepLWebAsync(string text, string from, string to, CancellationToken cancel)
    {
        int id = Convert.ToInt32((Math.Floor(Random.Shared.NextSingle() * 99999f) + 100000.0) * 1000.0, CultureInfo.InvariantCulture);
        string[] lines = text.Split('\n');
        int iCount = lines.Sum(l => l.Split('i').Length - 1);
        long ts = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        if (iCount != 0)
        {
            iCount++;
            ts = ts - (ts % iCount) + iCount;
        }

        var payload = new
        {
            id,
            jsonrpc = "2.0",
            method = "LMT_handle_texts",
            @params = new
            {
                splitting = "newlines",
                lang = new
                {
                    source_lang_user_selected = from == "auto" ? "auto" : DeepLLang(from),
                    target_lang = DeepLLang(to),
                },
                timestamp = ts,
                texts = lines.Select(l => new { text = l, requestAlternatives = 0 }),
            },
        };

        string json = JsonSerializer.Serialize(payload);
        // 🔴 反爬形状：按 id 规则在 "method" 后插空格 —— 原库注释明言勿改，移植保留
        json = ((id + 5) % 29 != 0 && (id + 3) % 13 != 0)
            ? json.Replace("\"method\":\"", "\"method\": \"")
            : json.Replace("\"method\":\"", "\"method\" : \"");

        using HttpRequestMessage req = new(HttpMethod.Post, "https://www2.deepl.com/jsonrpc");
        req.Content = new StringContent(json, Encoding.UTF8, "application/json");

        using HttpResponseMessage resp = await Http.SendAsync(req, cancel).ConfigureAwait(false);
        string body = await resp.Content.ReadAsStringAsync(cancel).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
        {
            return new TranslateOutcome(false, string.Empty, null, $"DeepL {((int)resp.StatusCode)}: {Truncate(body)}");
        }

        if (JsonNode.Parse(body) is not JsonObject obj)
        {
            return new TranslateOutcome(false, string.Empty, null, "DeepL response unexpected");
        }

        if (obj["result"]?["texts"] is not JsonArray texts || texts.Count == 0)
        {
            return new TranslateOutcome(false, string.Empty, null, $"DeepL returned no text: {Truncate(body)}");
        }

        string result = string.Join("\n", texts.Select(t2 => t2?["text"]?.ToString() ?? string.Empty));
        return new TranslateOutcome(true, result, null, null);
    }

    /// <summary>
    /// 规范语种 → DeepL 代码（不支持返回 <c>null</c>，由调用方报错）。
    /// </summary>
    /// <param name="lang">规范语种代码。</param>
    /// <returns>DeepL 端语种代码；auto 原样。</returns>
    private static string DeepLLang(string lang) => lang switch
    {
        "auto" => "auto",
        "zh-CN" => "ZH",
        "zh-TW" => "ZH",
        "yue" => "ZH",
        "pt" => "PT-PT",
        _ => lang.ToUpperInvariant(),
    };

    /* 自定义 API（与原 TranslatorApi 协议兼容）                                   */

    /// <summary>
    /// 自定义翻译 API（协议：<c>POST {text, source_lang, target_lang}</c> → <c>{ data }</c>，可选 Bearer Token）。
    /// </summary>
    /// <param name="text">原文。</param>
    /// <param name="from">规范源语言。</param>
    /// <param name="to">规范目标语言。</param>
    /// <param name="cancel">取消令牌。</param>
    /// <returns>翻译结果。</returns>
    private static async Task<TranslateOutcome> GenericApiAsync(string text, string from, string to, CancellationToken cancel)
    {
        JsonObject cfg = TranslateConfigStore.Read()["Api"] as JsonObject ?? [];
        string url = cfg["Url"]?.ToString() ?? string.Empty;
        string token = cfg["Token"]?.ToString() ?? string.Empty;
        if (url.Length == 0)
        {
            return new TranslateOutcome(false, string.Empty, null, "Custom API URL not configured");
        }

        using HttpRequestMessage req = new(HttpMethod.Post, url);
        if (token.Length > 0)
        {
            req.Headers.Add("Authorization", "Bearer " + token);
        }

        req.Content = new StringContent(
            JsonSerializer.Serialize(new { text, source_lang = from, target_lang = to }),
            Encoding.UTF8,
            "application/json");

        using HttpResponseMessage resp = await Http.SendAsync(req, cancel).ConfigureAwait(false);
        string body = await resp.Content.ReadAsStringAsync(cancel).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
        {
            return new TranslateOutcome(false, string.Empty, null, $"API {((int)resp.StatusCode)}: {Truncate(body)}");
        }

        string result = (JsonNode.Parse(body) as JsonObject)?["data"]?.ToString() ?? string.Empty;
        return result.Length == 0
            ? new TranslateOutcome(false, string.Empty, null, $"API returned no data: {Truncate(body)}")
            : new TranslateOutcome(true, result, null, null);
    }

    /* 哈希工具                                                                   */

    /// <summary>
    /// UTF-8 文本的 MD5 摘要（32 位小写十六进制）。
    /// </summary>
    /// <param name="value">原文。</param>
    /// <returns>32 位小写十六进制串。</returns>
    private static string Md5Hex(string value) => HashHex(MD5.HashData(Encoding.UTF8.GetBytes(value)));

    /// <summary>
    /// UTF-8 文本的 SHA-256 摘要（64 位大写十六进制，有道 V3 要求大写）。
    /// </summary>
    /// <param name="value">原文。</param>
    /// <returns>64 位大写十六进制串。</returns>
    private static string Sha256Hex(string value) => HashHex(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    /// <summary>
    /// 字节数组转十六进制（小写），有道签名处再统一转大写。
    /// </summary>
    /// <param name="data">哈希字节。</param>
    /// <returns>小写十六进制串。</returns>
    private static string HashHex(byte[] data) => Convert.ToHexString(data).ToLowerInvariant();

    /// <summary>
    /// 截断响应体（错误信息里只带前 200 字符，避免整页 HTML 刷屏）。
    /// </summary>
    /// <param name="body">原始响应体。</param>
    /// <returns>截断后的单行文本。</returns>
    private static string Truncate(string body)
    {
        string single = body.Replace('\n', ' ').Replace('\r', ' ');
        return single.Length <= 200 ? single : single[..200] + "…";
    }
}
