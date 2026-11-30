// 【模块】src/Yuandl.Services/Chat/AiProviderRegistry.cs
// 【前端入口】经宿主桥接 NativeBridge.Settings 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
using System.Text.Json;
using System.Text.Json.Nodes;
using Yuandl.Entity.Enums;


namespace Yuandl.Services.Chat;

/// <summary>
/// AI 供应商注册表 —— 内置供应商清单 + 用户在设置页添加的自定义供应商。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么要有这一层</b>：供应商清单需要作为**数据**可扩展
/// —— 内置项来自代码常量，自定义项来自 <c>appsettings.json</c> 的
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
    /// <summary>
    /// 自定义供应商所在的配置段名。
    /// </summary>
    public const string ProvidersSection = "AiProviders";

    /// <summary>
    /// 内置供应商（键 = 枚举成员名，基地址 = 代码常量，不可改不可删）。
    /// </summary>
    private static readonly string[] BuiltInKeys =
    [
        nameof(AIPlatformType.DeepSeek),
        nameof(AIPlatformType.GiteeAI),
        nameof(AIPlatformType.AliyunAI),
        nameof(AIPlatformType.Siliconflow),
    ];

    /// <summary>
    /// 是否是内置供应商（内置项不允许在设置页删除）。
    /// </summary>
    /// <param name="key">供应商键，比较时忽略大小写与首尾空白。</param>
    /// <returns>是内置的四家之一返回 <c>true</c>。</returns>
    public static bool IsBuiltIn(string key) =>
        BuiltInKeys.Contains(key, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 内置供应商键（供设置页列出"可添加的预置项"）。
    /// </summary>
    public static IReadOnlyList<string> BuiltIn => BuiltInKeys;

    /// <summary>
    /// 读一条自定义供应商（不存在时回 null）。
    /// </summary>
    /// <param name="key">供应商键。</param>
    /// <returns>匹配到的自定义供应商；键为空或配置里没有该项时返回 <c>null</c>。</returns>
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

    /// <summary>
    /// 列出全部自定义供应商（按配置里的先后顺序）。
    /// </summary>
    /// <returns>自定义供应商列表；配置段缺失时为空列表。</returns>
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
    /// <returns>该供应商的基地址与 API Key；自定义项缺配置时基地址为空字符串。</returns>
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

    /// <summary>
    /// 取自定义供应商的 API Key（<c>AiApiKeys:&lt;键&gt;</c>，与内置同一段）。
    /// </summary>
    /// <param name="key">供应商键，同时作为配置里的键名。</param>
    /// <returns>去空白后的 Key；未配置时返回空字符串。</returns>
    public static string ResolveApiKey(string key) =>
        Config.AppSettingsFile.ReadString(ChatAiOptions.ApiKeysSection, key)?.Trim() ?? string.Empty;

    /// <summary>
    /// 某个键是否可用（内置，或有 BaseUrl 的自定义项）。
    /// </summary>
    /// <param name="key">供应商键。</param>
    /// <returns>内置项或已登记的自定义项返回 <c>true</c>。</returns>
    public static bool IsKnown(string key) =>
        ChatAiOptions.TryParsePlatform(key, out _) || Find(key) is not null;

    /// <summary>
    /// 把注册表（内置 + 自定义）导出成设置页要的 JSON 结构。
    /// </summary>
    /// <returns>匿名对象列表，每项含 <c>name</c> / <c>label</c> / <c>builtIn</c> / <c>baseUrl</c> / <c>configured</c> 等字段。</returns>
    public static object DescribeForSettings()
    {
        List<object> providers = [];

        foreach (string key in BuiltInKeys)
        {
            providers.Add(new
            {
                name = key,
                // 内置项只回标识符，显示名由前端词条（pages.settings.aiProvider.<key>）渲染
                label = key,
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

    /// <summary>
    /// 把供应商键解析成内置枚举值；解析失败时得到枚举默认值。
    /// </summary>
    /// <param name="key">供应商键。</param>
    /// <returns>对应的 <see cref="AIPlatformType"/>；解析失败时为默认成员。</returns>
    private static AIPlatformType ToPlatform(string key)
    {
        _ = ChatAiOptions.TryParsePlatform(key, out AIPlatformType platform);
        return platform;
    }

    /// <summary>
    /// 读取 <c>AiProviders</c> 段的原始 JSON（供桥接层按键合并用）。
    /// </summary>
    /// <returns>该配置段的 JSON 对象；段不存在时返回空对象。</returns>
    public static JsonObject ReadRawSection() =>
        Config.AppSettingsStore.ReadSection(ProvidersSection) as JsonObject ?? new JsonObject();
}

/// <summary>
/// 一条 AI 供应商配置（自定义项）。
/// </summary>
/// <param name="Name">供应商键（用户起名，同时是 <c>AiApiKeys</c> 里的键）。</param>
/// <param name="BaseUrl">OpenAI 兼容基地址（如 <c>https://open.bigmodel.cn/api/paas/v4/</c>）。</param>
/// <param name="Model">默认模型名（如 <c>glm-4-plus</c>）。</param>
internal sealed record AiProviderEntry(string Name, string BaseUrl, string Model);
