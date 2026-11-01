// 【模块】Yuandl.Services/Chat/ChatAiOptions.cs
// 【前端入口】经宿主桥接 NativeBridge.Settings、NativeBridge.Chat 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
using Yuandl.Services.Config;
using Yuandl.Entity.Enums;


namespace Yuandl.Services.Chat;

/// <summary>
/// AI 平台接入配置 —— 基地址与 API Key 的唯一来源。
/// </summary>
/// <remarks>
/// <para>
/// 🔴 <b>密钥绝不进前端</b>：Key 存在 exe 同目录的 <c>appsettings.json</c>
/// （<c>AiApiKeys:GiteeAI / :AliyunAI / :Siliconflow</c>）。
/// 页面源是 <c>https://app.yuandl/</c>，
/// 若把 Key 交给 Vue 就等于把密钥发进渲染进程（可被脚本读取、会出现在 DevTools 里），
/// 因此**整条 AI 请求链路都在宿主侧**，前端只知道"平台名 + 模型名"。
/// </para>
/// <para>
/// <b>解析顺序</b>（先命中者生效）：
/// <list type="number">
///   <item>环境变量 <c>YUANDL_AI_KEY_&lt;平台名大写&gt;</c> / <c>YUANDL_AI_BASE_&lt;平台名大写&gt;</c>
///         —— 便于排障、指向本地桩服务做端到端验证（<c>tools/stub-ai-server.mjs</c>），**不改盘上文件**；</item>
///   <item><c>appsettings.json</c> 的 <c>AiApiKeys:&lt;平台名&gt;</c>（仅 Key；基地址是代码常量）。</item>
/// </list>
/// </para>
/// <para>
/// ⚠️ <b>基地址为何是常量而不是配置</b>：基地址属"协议事实"而非"部署参数"。
/// 只有测试/排障才需要改，那种场景用环境变量更合适，也就不必为它增加配置面。
/// </para>
/// <para>
/// ⚠️ 无 Key 时**不报错**：<see cref="ChatAiTarget.ApiKey"/> 回空串，客户端据此不发
/// <c>Authorization</c> 头 —— DeepSeek 即此形态（未配置 Key，请求会以 401 返回，属既有现状）。
/// </para>
/// </remarks>
internal static class ChatAiOptions
{
    /// <summary>
    /// 覆盖 API Key 的环境变量前缀（后接平台名大写，如 <c>YUANDL_AI_KEY_GITEEAI</c>）。
    /// </summary>
    public const string ApiKeyEnvPrefix = "YUANDL_AI_KEY_";

    /// <summary>
    /// 覆盖基地址的环境变量前缀（后接平台名大写）。
    /// </summary>
    public const string BaseUrlEnvPrefix = "YUANDL_AI_BASE_";

    /// <summary>
    /// 配置文件中存放密钥的段名。
    /// </summary>
    public const string ApiKeysSection = "AiApiKeys";

    /// <summary>
    /// 各平台默认基地址（含结尾的 <c>/</c>）。
    /// </summary>
    private static readonly Dictionary<AIPlatformType, string> DefaultBaseUrls = new()
    {
        [AIPlatformType.DeepSeek] = "https://api.deepseek.com/v1/",
        [AIPlatformType.GiteeAI] = "https://ai.gitee.com/api/v1/",
        [AIPlatformType.AliyunAI] = "https://dashscope.aliyuncs.com/compatible-mode/v1/",
        [AIPlatformType.Siliconflow] = "https://api.siliconflow.cn/v1/",
    };

    /// <summary>
    /// 平台枚举的解析缓存（避免每次请求都 <c>Enum.TryParse</c>）。
    /// </summary>
    private static readonly Dictionary<string, AIPlatformType> Platforms = BuildPlatformMap();

    /// <summary>
    /// 平台下拉框的候选（顺序 = <see cref="AIPlatformType"/> 的 int 值升序）。
    /// </summary>
    public static IReadOnlyList<AIPlatformType> AllPlatforms { get; } =
        [.. Enum.GetValues<AIPlatformType>().OrderBy(value => (int)value)];

    /// <summary>
    /// 解析平台名（前端传来的是字符串）。
    /// </summary>
    /// <param name="name">平台名，如 <c>GiteeAI</c>；大小写不敏感。</param>
    /// <param name="platform">解析结果。</param>
    /// <returns>名称非空且能匹配到平台枚举时为 <c>true</c>；否则 <c>false</c> 且 <paramref name="platform"/> 为默认值。</returns>
    public static bool TryParsePlatform(string? name, out AIPlatformType platform)
    {
        platform = default;
        return !string.IsNullOrWhiteSpace(name) && Platforms.TryGetValue(name.Trim(), out platform);
    }

    /// <summary>
    /// 取某平台的接入点。
    /// </summary>
    /// <param name="platform">平台。</param>
    /// <returns>该平台的基地址（含结尾 <c>/</c>）与 API Key（未配置时为空串）。</returns>
    public static ChatAiTarget Resolve(AIPlatformType platform) =>
        new(ResolveBaseUrl(platform), ResolveApiKey(platform));

    /// <summary>
    /// 取某平台的基地址（环境变量优先，否则代码常量）。
    /// </summary>
    /// <param name="platform">平台。</param>
    /// <returns>基地址，始终以 <c>/</c> 结尾，可直接与相对路径拼接。</returns>
    public static string ResolveBaseUrl(AIPlatformType platform)
    {
        string? overridden = TrimToNull(Environment.GetEnvironmentVariable(BaseUrlEnvPrefix + EnvSuffix(platform)));
        if (overridden is null)
        {
            return DefaultBaseUrls[platform];
        }

        // 基地址必须能以 Uri 相对拼接出 "models" / "chat/completions"，缺尾斜杠会导致拼出
        // "…/v1chat/completions" 这种地址 —— 这里补上，省得让每个调用方记这条规则
        return overridden.EndsWith('/') ? overridden : overridden + "/";
    }

    /// <summary>
    /// 取某平台的 API Key（环境变量优先，否则读 <c>appsettings.json</c>，都没有则空串）。
    /// </summary>
    /// <remarks>
    /// 🔴 <b>两处"名字"的大小写不同，不能混用</b>：
    /// <list type="bullet">
    ///   <item>环境变量后缀是**大写**（<c>YUANDL_AI_KEY_GITEEAI</c>）；</item>
    ///   <item>配置文件的键是**枚举成员名原样**（<c>AiApiKeys:GiteeAI</c>）——
    ///         而 <c>JsonElement.TryGetProperty</c> 是**大小写敏感**的，
    ///         把大写的名字拿去查配置会静默查不到（表现为"请求少了 Authorization 头"）。</item>
    /// </list>
    /// </remarks>
    /// <param name="platform">平台。</param>
    /// <returns>密钥原文；两处都未配置时返回空串（调用方据此不发 <c>Authorization</c> 头）。</returns>
    public static string ResolveApiKey(AIPlatformType platform) =>
        TrimToNull(Environment.GetEnvironmentVariable(ApiKeyEnvPrefix + EnvSuffix(platform)))
        ?? TrimToNull(AppSettingsFile.ReadString(ApiKeysSection, platform.ToString()))
        ?? string.Empty;

    /// <summary>
    /// 平台名的大写形态 —— **仅用于环境变量后缀**（如 <c>YUANDL_AI_KEY_GITEEAI</c>）。
    /// </summary>
    /// <param name="platform">平台。</param>
    /// <returns>枚举成员名的全大写形式，不含前缀（如 <c>GITEEAI</c>）。</returns>
    /// <remarks>
    /// ⚠️ 不要拿它去查 <c>appsettings.json</c>：那是大小写敏感的，键名是枚举成员名原样。
    /// </remarks>
    private static string EnvSuffix(AIPlatformType platform) => platform.ToString().ToUpperInvariant();

    /// <summary>
    /// 构建「平台名 → 枚举」的大小写不敏感查找表。
    /// </summary>
    /// <returns>键为枚举成员原名、比较器为 <see cref="StringComparer.OrdinalIgnoreCase"/> 的字典。</returns>
    private static Dictionary<string, AIPlatformType> BuildPlatformMap()
    {
        Dictionary<string, AIPlatformType> map = new(StringComparer.OrdinalIgnoreCase);
        foreach (AIPlatformType platform in Enum.GetValues<AIPlatformType>())
        {
            map[platform.ToString()] = platform;
        }

        return map;
    }

    /// <summary>
    /// 去掉首尾空白，空白串归一为 <c>null</c>。
    /// </summary>
    /// <param name="value">原始字符串，可为 <c>null</c>。</param>
    /// <returns>修剪后的非空串；输入为 <c>null</c> 或仅空白时返回 <c>null</c>。</returns>
    private static string? TrimToNull(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
