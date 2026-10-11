using System.Text.Json;
using System.Text.Json.Nodes;
using Yuandl.Entity.Enums;

namespace Yuandl.DevTools.Services.Chat;

/// <summary>
/// AI 供应商注册表 —— 内置供应商清单 + 用户在设置页添加的自定义供应商。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么要有这一层</b>：旧版 <c>AIPlatformType</c> 只有 4 个硬编码枚举成员，
/// 基地址写在 DI 注册里（<c>DefaultBaseUrls</c>）。用户要接 GLM / Kimi / MiniMax / 硅基
/// 等更多 OpenAI 兼容服务时无处可填。本类把"供应商清单"变成**数据**：
/// 内置项来自代码常量，自定义项来自 <c>appsettings.json</c> 的
/// <c>AiProviders</c> 段（<c>{ 名称: { BaseUrl, Model } }</c>）。
/// </para>
/// <para>
/// 🔴 <b>枚举兼容</b>：内置四家仍用 <see cref="AIPlatformType"/> 的成员名当键
/// （<c>DeepSeek</c> / <c>GiteeAI</c> / <c>AliyunAI</c> / <c>Siliconflow</c>），
/// 自定义项的键是用户起的名字。键**大小写不敏感**，但配置文件里的 Key 名
/// （<c>AiApiKeys:&lt;键&gt;</c>）按原样写 —— 与 <see cref="ChatAiOptions.ResolveApiKey"/> 一致。
/// </para>
/// <para>
/// <b>自定义项的基地址与模型名</b>存在 <c>AiProviders:&lt;键&gt;:{BaseUrl,Model}</c>，
/// API Key 仍走 <c>AiApiKeys:&lt;键&gt;</c>（沿用既有段，避免又开一个密钥段）。
/// </para>
/// </remarks>
internal static class AiProviderRegistry
{
    /// <summary>自定义供应商所在的配置段名。</summary>
    public const string ProvidersSection = "AiProviders";

    /// <summary>内置供应商（键 = 枚举成员名，基地址 = 代码常量，不可改不可删）。</summary>
    private static readonly string[] BuiltInKeys =
    [
        nameof(AIPlatformType.DeepSeek),
        nameof(AIPlatformType.GiteeAI),
        nameof(AIPlatformType.AliyunAI),
        nameof(AIPlatformType.Siliconflow),
    ];

    /// <summary>内置供应商的中文显示名（仅用于界面，不参与协议）。</summary>
    private static readonly Dictionary<string, string> BuiltInLabels = new(StringComparer.OrdinalIgnoreCase)
    {
        [nameof(AIPlatformType.DeepSeek)] = "深度求索 DeepSeek",
        [nameof(AIPlatformType.GiteeAI)] = "Gitee AI",
        [nameof(AIPlatformType.AliyunAI)] = "阿里云百炼（千问）",
        [nameof(AIPlatformType.Siliconflow)] = "硅基流动 Siliconflow",
    };

    /// <summary>内置项的中文名（找不到时回键名）。</summary>
    public static string LabelOf(string key) =>
        BuiltInLabels.TryGetValue(key, out string? label) ? label : key;

    /// <summary>是否是内置供应商（内置项不允许在设置页删除）。</summary>
    public static bool IsBuiltIn(string key) =>
        BuiltInKeys.Contains(key, StringComparer.OrdinalIgnoreCase);

    /// <summary>内置供应商键（供设置页列出"可添加的预置项"）。</summary>
    public static IReadOnlyList<string> BuiltIn => BuiltInKeys;

    /// <summary>读一条自定义供应商（不存在时回 null）。</summary>
    /// <param name="key">供应商键。</param>
    public static AiProviderEntry? Find(string key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return null;
        }

        JsonNode? section = Config.AppSettingsStore.ReadSection(ProvidersSection);
        if (section is JsonObject obj)
        {
            foreach ((string name, JsonNode? value) in obj)
            {
                if (string.Equals(name, key.Trim(), StringComparison.OrdinalIgnoreCase) &&
                    value is JsonObject entry)
                {
                    return new AiProviderEntry(
                        Name: name,
                        BaseUrl: entry["BaseUrl"]?.ToString()?.Trim() ?? string.Empty,
                        Model: entry["Model"]?.ToString()?.Trim() ?? string.Empty);
                }
            }
        }

        return null;
    }

    /// <summary>列出全部自定义供应商（按配置里的先后顺序）。</summary>
    public static IReadOnlyList<AiProviderEntry> ListCustom()
    {
        List<AiProviderEntry> result = [];

        if (Config.AppSettingsStore.ReadSection(ProvidersSection) is JsonObject obj)
        {
            foreach ((string name, JsonNode? value) in obj)
            {
                if (value is JsonObject entry)
                {
                    result.Add(new AiProviderEntry(
                        Name: name,
                        BaseUrl: entry["BaseUrl"]?.ToString()?.Trim() ?? string.Empty,
                        Model: entry["Model"]?.ToString()?.Trim() ?? string.Empty));
                }
            }
        }

        return result;
    }

    /// <summary>
    /// 解析一个供应商键的接入点（基地址 + Key）。
    /// </summary>
    /// <remarks>
    /// 内置项走 <see cref="ChatAiOptions.ResolveBaseUrl"/>（环境变量优先 + 代码常量）；
    /// 自定义项走配置里的 <c>BaseUrl</c>，Key 仍按 <c>AiApiKeys:&lt;键&gt;</c> 取。
    /// </remarks>
    /// <param name="key">供应商键。</param>
    public static ChatAiTarget Resolve(string key)
    {
        if (ChatAiOptions.TryParsePlatform(key, out AIPlatformType platform))
        {
            return ChatAiOptions.Resolve(platform);
        }

        AiProviderEntry? custom = Find(key);
        string baseUrl = custom?.BaseUrl ?? string.Empty;

        // 与 ChatAiOptions 同规则：缺尾斜杠会让相对拼接出 "…/v1chat/completions"
        if (baseUrl.Length > 0 && !baseUrl.EndsWith('/'))
        {
            baseUrl += "/";
        }

        string apiKey = ResolveApiKey(key);
        return new ChatAiTarget(baseUrl, apiKey);
    }

    /// <summary>取自定义供应商的 API Key（<c>AiApiKeys:&lt;键&gt;</c>，与内置同一段）。</summary>
    public static string ResolveApiKey(string key) =>
        Config.AppSettingsFile.ReadString(ChatAiOptions.ApiKeysSection, key)?.Trim() ?? string.Empty;

    /// <summary>某个键是否可用（内置，或有 BaseUrl 的自定义项）。</summary>
    public static bool IsKnown(string key) =>
        ChatAiOptions.TryParsePlatform(key, out _) || Find(key) is not null;

    /// <summary>把注册表（内置 + 自定义）导出成设置页要的 JSON 结构。</summary>
    public static object DescribeForSettings()
    {
        List<object> providers = [];

        foreach (string key in BuiltInKeys)
        {
            providers.Add(new
            {
                name = key,
                label = LabelOf(key),
                builtIn = true,
                baseUrl = ChatAiOptions.ResolveBaseUrl(ToPlatform(key)),
                // 内置项基地址是代码常量（可被环境变量覆盖）——界面只读展示生效值
                editableBaseUrl = false,
                configured = ChatAiOptions.ResolveApiKey(ToPlatform(key)).Length > 0,
            });
        }

        foreach (AiProviderEntry custom in ListCustom())
        {
            providers.Add(new
            {
                name = custom.Name,
                label = custom.Name,
                builtIn = false,
                baseUrl = custom.BaseUrl,
                editableBaseUrl = true,
                model = custom.Model,
                configured = ResolveApiKey(custom.Name).Length > 0,
            });
        }

        return providers;
    }

    private static AIPlatformType ToPlatform(string key)
    {
        _ = ChatAiOptions.TryParsePlatform(key, out AIPlatformType platform);
        return platform;
    }

    /// <summary>读取 <c>AiProviders</c> 段的原始 JSON（供桥接层按键合并用）。</summary>
    public static JsonObject ReadRawSection() =>
        Config.AppSettingsStore.ReadSection(ProvidersSection) as JsonObject ?? new JsonObject();
}

/// <summary>一条 AI 供应商配置（自定义项）。</summary>
/// <param name="Name">供应商键（用户起名，同时是 <c>AiApiKeys</c> 里的键）。</param>
/// <param name="BaseUrl">OpenAI 兼容基地址（如 <c>https://open.bigmodel.cn/api/paas/v4/</c>）。</param>
/// <param name="Model">默认模型名（如 <c>glm-4-plus</c>）。</param>
internal sealed record AiProviderEntry(string Name, string BaseUrl, string Model);
