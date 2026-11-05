// 【宿主桥接】Yuandl.DevTools/Bridge/common/NativeBridge.Settings.cs
// 【前端入口】Yuandl.Web/src/api/host.ts —— hostApi.native.*
// 【调用链】页面 .vue → hostApi.<域>.<方法> → invokeDomain → 本文件方法 → Yuandl.Platform / Yuandl.Services 服务层
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using SqlSugar;
using Yuandl.Services.Chat;
using Yuandl.Services.Config;
using Yuandl.Services.Data;
using Yuandl.Entity.Enums;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>native</c> 域宿主对象 —— 应用设置（`SettingsView` 的后端）。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么配置读写必须走宿主</b>：配置文件 <c>appsettings.json</c> 在项目根 / exe 目录，
/// 页面（<c>https://app.yuandl/</c> 虚拟主机）没有文件系统权限；而且"改哪里、写回哪里"
/// 必须与宿主启动时读到的那一份完全一致。
/// </para>
/// <para>
/// <b>能力边界（v3 —— 全量回读）</b>：设置页是 <c>appsettings.json</c> 的**唯一视图**，
/// 因此 <c>GetAppSettings</c> 把页面管理的**全部段**整树交给前端，**含 <c>Database</c> 的
/// 连接串与 <c>AiApiKeys</c> 的密钥原值**：
/// <list type="bullet">
///   <item>读：<c>App</c> / <c>Features</c> / <c>Ffmpeg</c> / <c>Adb</c> / <c>Music</c> /
///         <c>Database</c> / <c>AiApiKeys</c> 全部原值（用户 2026-10-12 定案："所有设置页面
///         中的配置都需要从 appsettings.json 读取，包括数据库配置"）；</item>
///   <item>写：白名单根段（<see cref="AppSettingsStore"/> 的 <c>WritableRoots</c>），
///         对象段**按键合并** —— 写一把 Key 不会抹掉其它 Key；</item>
///   <item>测试：AI 平台连通性（走模型列表接口）、数据库连通性（SqlSugar 试连）；</item>
///   <item>关于：版本 / 运行时 / WebView2 / 官网信息。</item>
/// </list>
/// </para>
/// <para>
/// 🔴 <b>v2 的"敏感段只回脱敏快照"已撤销</b>（那条规则v2当时写的是"明文永不进渲染进程"）：
/// 它让设置页出现"连接串只写不读、Key 只显示掩码"的**半盲表单** —— 用户打开设置页看不到
/// 文件里真正存的是什么。本应用是**本机桌面程序**（宿主与渲染进程同一台机器、同一个用户，
/// 配置文件本来就是这个用户可读可写的普通文件），把值挡住并不增加任何安全性，只妨碍编辑。
/// 因此改为与原值一致的回读；掩码机制（<c>sensitive</c> / <c>Mask</c>）整段删除，
/// 避免"两套视图"再次分叉。
/// </para>
/// <para>
/// ⚠️ <b>随之而来的纪律</b>：这些原值**只许出现在 <c>GetAppSettings</c> 的返回里** ——
/// 不许写进 <c>StartupDiagnostics</c>、错误消息、日志或事件回推。数据库那份已经有现成的
/// 脱敏描述可用：<see cref="AppDatabase.Description"/>。
/// </para>
/// </remarks>
public sealed partial class NativeBridge
{
    /// <summary>
    /// 设置页管理的段 —— <c>GetAppSettings</c> 整树回读的就是这些（**含原值**）。
    /// </summary>
    /// <remarks>
    /// 与 <see cref="AppSettingsStore"/> 的 <c>WritableRoots</c> 对齐（能写的就得能读，
    /// 否则又会出现"填进去看不到"的半盲表单）。<c>AiProviders</c> 不在内：自定义供应商的
    /// 清单/基地址/模型名由 <c>ListAiProviders</c> 从注册表给，页面不直接消费原始段。
    /// </remarks>
    private static readonly string[] ReadableRoots =
        ["App", "Features", "Ffmpeg", "Adb", "Scrcpy", "Music", "Database", "AiApiKeys", "Translator", "ScreenAdjust"];

    /// <summary>
    /// 读取设置页需要的全部配置（**含敏感段原值**）。
    /// </summary>
    /// <returns>成功时返回 <c>{ path, exists, sections, database }</c>，<c>sections</c> 为全部可读段原值。</returns>
    /// <remarks>
    /// 一次往返给齐：文件路径与是否存在、全部可读段整树、数据库当前生效状态。
    /// 分多次调用会让"路径改了但快照没刷新"这类不一致出现在界面上。
    /// </remarks>
    public Task<string> GetAppSettings()
    {
        try
        {
            JsonObject tree = AppSettingsStore.ReadTree();
            string path = AppSettingsStore.ResolveWritableFilePath();

            // 全部段整树给前端（前端要按 schema 画表单，也要把文件里的值**原样显示**）
            JsonObject sections = [];
            foreach (string name in ReadableRoots)
            {
                if (tree[name] is JsonNode node)
                {
                    sections[name] = node.DeepClone();
                }
            }

            return Task.FromResult(BridgeResult.OkJson(new
            {
                path,
                exists = AppSettingsStore.Exists(),
                sections,
                database = BuildDatabaseSnapshot(),
            }));
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJson("SettingsReadFailed", ex.Message, "pages.host.detail.readFailed", new { detail = ex.Message }));
        }
    }

    /// <summary>
    /// 合并保存配置（只写白名单根段）。
    /// </summary>
    /// <param name="patchJson">JSON 对象：<c>{ "App": { ... }, "AiApiKeys": { "GiteeAI": "sk-…" } }</c>。段值为 <c>null</c> 表示删除该段；对象段内部 <c>null</c> 值删除该键。非白名单根段一律被忽略。敏感段（Database / AiApiKeys）**允许读写原值** ——用户在设置页改库连接 / AI Key 是正当需求，且 v3 起这两段本来就整树回读（见 <see cref="GetAppSettings"/>）。</param>
    /// <returns>成功时返回 <c>{ saved: true, applied, path }</c>，<c>applied</c> 为实际写入的根段名。</returns>
    public Task<string> SaveAppSettings(string patchJson)
    {
        if (string.IsNullOrWhiteSpace(patchJson))
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidParams", string.Empty, "pages.settings.errors.contentEmpty"));
        }

        try
        {
            if (JsonNode.Parse(patchJson) is not JsonObject)
            {
                return Task.FromResult(BridgeResult.FailJson("InvalidParams", string.Empty, "pages.settings.errors.patchNotObject"));
            }
        }
        catch (JsonException ex)
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidParams", string.Empty, "pages.host.detail.paramParseFailed", new { detail = ex.Message }));
        }

        try
        {
            IReadOnlyList<string> applied = AppSettingsStore.Merge(patchJson);
            return Task.FromResult(BridgeResult.OkJson(new
            {
                saved = true,
                applied,
                path = AppSettingsStore.ResolveWritableFilePath(),
            }));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException or HostMessageException)
        {
            return Task.FromResult(BridgeResult.FailJsonFromException("SettingsWriteFailed", ex));
        }
    }

    /// <summary>
    /// 打开配置文件所在目录（资源管理器）。
    /// </summary>
    /// <returns>成功时返回资源管理器定位结果 JSON；失败返回 <c>OpenFailed</c> 错误码。</returns>
    /// <remarks>
    /// 敏感段要手工编辑，界面给了"帮我打开文件"这条最省事的路径 ——
    /// 比让用户自己在 <c>bin\...\</c> 里翻要可靠得多。
    /// </remarks>
    public Task<string> OpenAppSettingsFile()
    {
        try
        {
            string path = AppSettingsStore.ResolveWritableFilePath();
            if (!File.Exists(path))
            {
                // 还没落盘过：先把文件写出来（含默认值），免得用户面对空目录
                AppSettingsStore.EnsureFile();
            }

            return Task.FromResult(RevealInExplorerJson(path));
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJson("OpenFailed", ex.Message, "pages.settings.errors.openFailed", new { detail = ex.Message }));
        }
    }

    /// <summary>
    /// 数据库当前生效状态（脱敏）—— 与只读入口同源，不额外解析。
    /// </summary>
    /// <returns>含 <c>configured</c>、<c>provider</c>、脱敏描述、来源与未配置原因词条键的对象。</returns>
    private static object BuildDatabaseSnapshot()
    {
        AppDatabase db = AppDatabase.Shared;
        return new
        {
            configured = db.IsConfigured,
            provider = db.Provider.ToString(),
            description = db.Description,
            source = db.Source,
            // 未配置原因只回词条键与参数（原文仅进日志），文案由前端渲染
            problemKey = db.ProblemKey,
            problemParams = db.ProblemParams,
        };
    }

    /* AI 连通性测试                                                            */

    /// <summary>
    /// 测试 AI 供应商连通性：拉一次模型列表（OpenAI 兼容 <c>GET {base}models</c>）。
    /// </summary>
    /// <param name="provider">供应商键：内置 4 家（DeepSeek / GiteeAI / AliyunAI / Siliconflow）或设置页添加的自定义项。</param>
    /// <param name="apiKey">要测试的 Key；**传空串则用已保存的 Key**（用户"还没保存就想先测"的场景按已存值测）。</param>
    /// <returns>始终返回 <c>ok</c> 结果 JSON，含 <c>ok</c>、<c>latencyMs</c>、消息与词条键；参数非法时为失败 JSON。</returns>
    /// <remarks>
    /// 复用 <see cref="ChatAiClient.ListModelsAsync"/>——与 AI 助手页同一条链路。
    /// 15 秒硬超时，不让界面干等 100 秒。
    /// </remarks>
    public async Task<string> TestAiConnect(string provider, string apiKey)
    {
        if (string.IsNullOrWhiteSpace(provider))
        {
            return BridgeResult.FailJson("InvalidParams", string.Empty, "pages.settings.errors.providerNameRequired");
        }

        string key = provider.Trim();

        // 自定义供应商：先确认它在注册表里（否则基地址为空，测了也是白测）
        if (!ChatAiOptions.TryParsePlatform(key, out AIPlatformType platform))
        {
            AiProviderEntry? custom = AiProviderRegistry.Find(key);
            if (custom is null)
            {
                return BridgeResult.FailJson("InvalidParams", string.Empty, "pages.settings.errors.unknownProvider", new { provider });
            }

            if (string.IsNullOrWhiteSpace(custom.BaseUrl))
            {
                return BridgeResult.FailJson("InvalidParams", string.Empty, "pages.settings.errors.noBaseAddress", new { provider = key });
            }

            return await TestCustomProviderAsync(custom, key, apiKey).ConfigureAwait(false);
        }

        string resolvedKey = string.IsNullOrWhiteSpace(apiKey)
            ? ChatAiOptions.ResolveApiKey(platform)
            : apiKey.Trim();

        if (resolvedKey.Length == 0)
        {
            return BridgeResult.FailJson("NoApiKey", string.Empty, "pages.host.errors.NoApiKey");
        }

        ChatAiClient client = new(p => new ChatAiTarget(ChatAiOptions.ResolveBaseUrl(p), resolvedKey));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        long start = Environment.TickCount64;

        try
        {
            ModelResponse? models = await client.ListModelsAsync(platform, timeout.Token).ConfigureAwait(false);
            long latency = Environment.TickCount64 - start;

            if (models is null)
            {
                return BridgeResult.OkJson(new
                {
                    ok = false,
                    latencyMs = latency,
                    // 外部 API 的真实错误属「数据」，原样回传；空值时由前端词条兜底
                    message = client.ErrorMsg ?? string.Empty,
                    messageKey = string.IsNullOrWhiteSpace(client.ErrorMsg)
                        ? "pages.settings.ai.requestFailed"
                        : null,
                });
            }

            // ModelResponse.Data 是数组（OpenAI 兼容）；只取名字，绝不回传任何敏感信息
            string[] names = [.. models.Data.Select(m => m.Id).Where(id => !string.IsNullOrEmpty(id)).Select(id => id!).Take(12)];
            return BridgeResult.OkJson(new
            {
                ok = true,
                latencyMs = latency,
                models = names,
                message = $"Connected ({models.Data.Count} model(s))",
                messageKey = "pages.settings.ai.connected",
                messageParams = new { count = models.Data.Count },
            });
        }
        catch (OperationCanceledException)
        {
            return BridgeResult.OkJson(new
            {
                ok = false,
                latencyMs = Environment.TickCount64 - start,
                message = "Connection timed out (15 seconds)",
                messageKey = "pages.settings.ai.timeout",
                messageParams = new { seconds = 15 },
            });
        }
        catch (Exception ex)
        {
            return BridgeResult.OkJson(new { ok = false, latencyMs = Environment.TickCount64 - start, message = ex.Message });
        }
    }

    /// <summary>
    /// 测一个自定义供应商（基地址来自配置）。
    /// </summary>
    /// <param name="custom">自定义供应商登记项，提供基地址。</param>
    /// <param name="name">供应商键，用于取已保存的 Key。</param>
    /// <param name="apiKey">本次要测试的 Key；为空时回退到已保存的值。</param>
    /// <returns>含 <c>ok</c>、<c>latencyMs</c>、模型列表与词条键的结果 JSON。</returns>
    /// <remarks>
    /// 🔴 <b>为什么用反射调 <c>ListModelsAsync</c> 之外的路子</b>：那个方法签名收
    /// <see cref="AIPlatformType"/>，而自定义供应商不属任何枚举成员。这里直接发
    /// <c>GET {baseUrl}models</c>（OpenAI 兼容协议事实），只取 <c>data[].id</c>。
    /// </remarks>
    private static async Task<string> TestCustomProviderAsync(AiProviderEntry custom, string name, string apiKey)
    {
        string resolvedKey = string.IsNullOrWhiteSpace(apiKey) ? AiProviderRegistry.ResolveApiKey(name) : apiKey.Trim();
        if (resolvedKey.Length == 0)
        {
            return BridgeResult.FailJson("NoApiKey", string.Empty, "pages.settings.errors.noApiKeyForProvider", new { provider = name });
        }

        string baseUrl = custom.BaseUrl.EndsWith('/') ? custom.BaseUrl : custom.BaseUrl + "/";
        long start = Environment.TickCount64;

        try
        {
            using HttpClient http = new() { Timeout = TimeSpan.FromSeconds(15) };
            using HttpRequestMessage request = new(HttpMethod.Get, baseUrl + "models");
            request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + resolvedKey);
            request.Headers.TryAddWithoutValidation("Accept", "application/json");

            using HttpResponseMessage response = await http.SendAsync(request).ConfigureAwait(false);
            string body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
            long latency = Environment.TickCount64 - start;

            if (!response.IsSuccessStatusCode)
            {
                // 外部 API 的真实错误属「数据」，作为参数填进前端词条
                string detail = $"{(int)response.StatusCode} {body}".Trim();
                return BridgeResult.OkJson(new
                {
                    ok = false,
                    latencyMs = latency,
                    message = detail,
                    messageKey = "pages.settings.ai.requestFailedDetail",
                    messageParams = new { msg = detail },
                });
            }

            // 回应体只取模型 id：不管各家多给什么字段，都不回传给前端
            List<string> ids = [];
            if (JsonNode.Parse(body) is JsonObject obj && obj["data"] is JsonArray data)
            {
                foreach (JsonNode? item in data)
                {
                    if (item?["id"]?.ToString() is string id && id.Length > 0)
                    {
                        ids.Add(id);
                    }
                }
            }

            return BridgeResult.OkJson(new
            {
                ok = true,
                latencyMs = latency,
                models = ids.Take(12).ToList(),
                message = ids.Count > 0 ? $"Connected ({ids.Count} model(s))" : "Connected (no model list returned)",
                messageKey = ids.Count > 0
                    ? "pages.settings.ai.connected"
                    : "pages.settings.ai.connectedNoModels",
                messageParams = new { count = ids.Count },
            });
        }
        catch (TaskCanceledException)
        {
            return BridgeResult.OkJson(new
            {
                ok = false,
                latencyMs = Environment.TickCount64 - start,
                message = "Connection timed out (15 seconds)",
                messageKey = "pages.settings.ai.timeout",
                messageParams = new { seconds = 15 },
            });
        }
        catch (Exception ex)
        {
            return BridgeResult.OkJson(new { ok = false, latencyMs = Environment.TickCount64 - start, message = ex.Message });
        }
    }

    /* 数据库连通性测试                                                          */

    /// <summary>
    /// 测试数据库连接串：用临时 SqlSugar 客户端跑一次 <c>select 1</c>。
    /// </summary>
    /// <param name="provider">数据库类型名，对应 <see cref="DbType"/> 的枚举名（如 <c>Sqlite</c>、<c>MySql</c>）。</param>
    /// <param name="connectionString">待测试的连接串，测试结束即释放连接。</param>
    /// <returns>含 <c>ok</c>、<c>latencyMs</c> 与消息的结果 JSON；连接失败时 <c>ok</c> 为 <c>false</c> 并带异常原文。</returns>
    /// <remarks>
    /// 用**临时**客户端而不是 <see cref="AppDatabase.Shared"/>：测的是"表单里还没保存的值"。
    /// 测试结束即释放连接。Sqlite 文件不存在会被自动创建（SqlSugar 行为），测试后不清理 ——
    /// 用户指向哪里就测哪里，与保存后的行为一致。
    /// </remarks>
    public Task<string> TestDatabaseConnection(string provider, string connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidParams", string.Empty, "pages.settings.errors.connectionStringRequired"));
        }

        if (!Enum.TryParse(provider, ignoreCase: true, out DbType dbType))
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidParams", string.Empty, "pages.settings.errors.unsupportedDb", new { provider }));
        }

        return Task.Run(async () =>
        {
            long start = Environment.TickCount64;
            try
            {
                var client = new SqlSugarScope(new ConnectionConfig
                {
                    ConnectionString = connectionString.Trim(),
                    DbType = dbType,
                    IsAutoCloseConnection = true,
                });

                await client.Ado.GetStringAsync("select 1").ConfigureAwait(false);
                return BridgeResult.OkJson(new
                {
                    ok = true,
                    latencyMs = Environment.TickCount64 - start,
                    message = "Connection succeeded",
                    messageKey = "pages.settings.db.testSucceeded",
                });
            }
            catch (Exception ex)
            {
                return BridgeResult.OkJson(new
                {
                    ok = false,
                    latencyMs = Environment.TickCount64 - start,
                    message = ex.Message,
                });
            }
        });
    }

    /* 关于                                                                     */

    /// <summary>
    /// 设置页「关于」卡片的信息（一次往返给齐，避免多个只读小桥接）。
    /// </summary>
    /// <returns>含版本、.NET 运行时、操作系统、WebView2 版本、官网与许可证的结果 JSON。</returns>
    public Task<string> GetAboutInfo()
    {
        try
        {
            // 兜底为空串：前端按 webview2Key 渲染「未知」，宿主不留文案
            string webview2 = string.Empty;
            string webview2Key = "pages.settings.about.unknown";
            try
            {
                // 运行时版本（非 SDK 版本）：显示的是用户机器上实际加载的 WebView2 Runtime
                webview2 = Microsoft.Web.WebView2.Core.CoreWebView2Environment.GetAvailableBrowserVersionString();
                webview2Key = string.Empty;
            }
            catch (InvalidOperationException)
            {
                // Runtime 未安装 —— 显示"未知"即可，别让关于页整个挂掉
            }

            return Task.FromResult(BridgeResult.OkJson(new
            {
                version = GetType().Assembly.GetName().Version?.ToString(3) ?? "0.0.0",
                dotnet = Environment.Version.ToString(),
                os = $"{Environment.OSVersion.VersionString} ({(Environment.Is64BitOperatingSystem ? "x64" : "x86")})",
                webview2,
                // 空串 = 有真实版本号；非空 = 前端按此词条显示「未知」
                webview2Key,
                site = "https://yuandl.cn",
                license = "MIT",
            }));
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJson("AboutFailed", ex.Message, "pages.settings.errors.aboutFailed", new { detail = ex.Message }));
        }
    }

    /// <summary>
    /// 校验工具路径（FFmpeg / ADB 的 exe 路径是否真实存在）。
    /// </summary>
    /// <param name="kind">工具类型：<c>ffmpeg</c> / <c>adb</c> / <c>scrcpy</c>（大小写不敏感）。</param>
    /// <param name="path">用户填写的路径。</param>
    /// <returns>含 <c>exists</c>、<c>looksRight</c> 与结果词条键的结果 JSON。</returns>
    public Task<string> CheckToolPath(string kind, string path)
    {
        string expected = kind?.Trim().ToLowerInvariant() switch
        {
            "ffmpeg" => "ffmpeg.exe",
            "adb" => "adb.exe",
            "scrcpy" => "scrcpy.exe",
            "ytdlp" => "yt-dlp.exe",
            _ => string.Empty,
        };

        if (expected.Length == 0)
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidParams", string.Empty, "pages.settings.errors.unknownTool", new { kind }));
        }

        if (string.IsNullOrWhiteSpace(path))
        {
            return Task.FromResult(BridgeResult.OkJson(new
            {
                exists = false,
                message = string.Empty,
                messageKey = "pages.settings.tools.pathRequired",
            }));
        }

        string trimmed = path.Trim();
        bool isExe = trimmed.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
        bool exists = File.Exists(trimmed);
        bool looksRight = Path.GetFileName(trimmed).Equals(expected, StringComparison.OrdinalIgnoreCase);

        // 🔴 只回词条键 + 参数，结果文案由前端按当前语言渲染
        string resultKey = exists switch
        {
            true when looksRight => "pages.settings.tools.pathValid",
            true => "pages.settings.tools.pathWrongFile",
            false when isExe => "pages.settings.tools.pathMissing",
            _ => "pages.settings.tools.pathMissingExpected",
        };

        return Task.FromResult(BridgeResult.OkJson(new
        {
            exists,
            looksRight,
            message = string.Empty,
            messageKey = resultKey,
            messageParams = new { expected },
        }));
    }

    /* AI 供应商清单（内置 + 自定义）                                            */

    /// <summary>
    /// 列出全部 AI 供应商（内置 4 家 + 用户在设置页添加的自定义项）。
    /// </summary>
    /// <returns>成功时返回 <c>{ providers }</c>，每项含键、显示名、基地址、模型与是否已配置 Key。</returns>
    /// <remarks>
    /// 只回"键 / 显示名 / 基地址 / 模型名 / 是否已配置 Key"，**绝不回 Key 明文**。
    /// </remarks>
    public Task<string> ListAiProviders()
    {
        try
        {
            return Task.FromResult(BridgeResult.OkJson(new
            {
                providers = AiProviderRegistry.DescribeForSettings(),
            }));
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJson("SettingsReadFailed", ex.Message, "pages.host.detail.readFailed", new { detail = ex.Message }));
        }
    }

    /// <summary>
    /// 新增/更新一条自定义 AI 供应商。
    /// </summary>
    /// <param name="json"><c>{ name, baseUrl, model }</c>。内置项（DeepSeek / GiteeAI / AliyunAI / Siliconflow）不允许覆盖 —— 它们的基地址是代码常量。</param>
    /// <returns>成功时返回 <c>{ saved: true, applied, name }</c>；内置项返回 <c>BuiltInProvider</c>，未落盘返回 <c>SettingsWriteRejected</c>。</returns>
    public Task<string> SaveAiProvider(string json)
    {
        AiProviderPatch? patch = BridgeJson.Deserialize<AiProviderPatch>(json);
        if (patch is null || string.IsNullOrWhiteSpace(patch.Name))
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidParams", string.Empty, "pages.settings.errors.providerNameRequired"));
        }

        string name = patch.Name.Trim();
        if (string.IsNullOrWhiteSpace(patch.BaseUrl))
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidParams", string.Empty, "pages.settings.errors.baseAddressRequired"));
        }

        if (AiProviderRegistry.IsBuiltIn(name))
        {
            return Task.FromResult(BridgeResult.FailJson("BuiltInProvider", string.Empty, "pages.host.errors.BuiltInProvider"));
        }

        try
        {
            // 走 AppSettingsStore 合并写（它按段按键合并，不会碰别的段）
            string patchJson = new JsonObject
            {
                [AiProviderRegistry.ProvidersSection] = new JsonObject
                {
                    [name] = new JsonObject
                    {
                        ["BaseUrl"] = patch.BaseUrl.Trim(),
                        ["Model"] = patch.Model?.Trim() ?? string.Empty,
                    },
                },
            }.ToJsonString();

            IReadOnlyList<string> applied = AppSettingsStore.Merge(patchJson);

            // 🔴 没落盘就不能回成功：白名单漏项时 Merge 会静默跳过，
            //    否则会"回 ok=true 但列表里查不到"（假成功）。
            if (!applied.Contains(AiProviderRegistry.ProvidersSection, StringComparer.OrdinalIgnoreCase))
            {
                return Task.FromResult(BridgeResult.FailJson("SettingsWriteRejected", string.Empty, "pages.host.errors.SettingsWriteRejected"));
            }

            return Task.FromResult(BridgeResult.OkJson(new
            {
                saved = true,
                applied,
                name,
            }));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException or HostMessageException)
        {
            return Task.FromResult(BridgeResult.FailJsonFromException("SettingsWriteFailed", ex));
        }
    }

    /// <summary>
    /// 删除一条自定义 AI 供应商（连同它的 API Key 一起清掉）。
    /// </summary>
    /// <remarks>
    /// 内置项拒绝删除 —— 删了会让旧数据里的平台名解析不到。
    /// </remarks>
    /// <param name="name">供应商键。</param>
    /// <returns>成功时返回 <c>{ removed: true, applied, name }</c>；内置项返回 <c>BuiltInProvider</c>，不存在返回 <c>ProviderNotFound</c>。</returns>
    public Task<string> DeleteAiProvider(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidParams", string.Empty, "pages.settings.errors.providerNameRequired"));
        }

        string key = name.Trim();
        if (AiProviderRegistry.IsBuiltIn(key))
        {
            return Task.FromResult(BridgeResult.FailJson("BuiltInProvider", string.Empty, "pages.host.errors.BuiltInProvider"));
        }

        if (AiProviderRegistry.Find(key) is null)
        {
            return Task.FromResult(BridgeResult.FailJson("ProviderNotFound", string.Empty, "pages.host.errors.ProviderNotFound"));
        }

        try
        {
            // 段内该键写 null = 删除；同时清掉它的 Key（避免残留明文留在文件里）
            string patchJson = new JsonObject
            {
                [AiProviderRegistry.ProvidersSection] = new JsonObject { [key] = null },
                [ChatAiOptions.ApiKeysSection] = new JsonObject { [key] = null },
            }.ToJsonString();

            IReadOnlyList<string> applied = AppSettingsStore.Merge(patchJson);

            // 同上：删除也要确认真的写进去了
            if (!applied.Contains(AiProviderRegistry.ProvidersSection, StringComparer.OrdinalIgnoreCase))
            {
                return Task.FromResult(BridgeResult.FailJson("SettingsWriteRejected", string.Empty, "pages.host.errors.SettingsWriteRejected"));
            }

            return Task.FromResult(BridgeResult.OkJson(new { removed = true, applied, name = key }));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException or HostMessageException)
        {
            return Task.FromResult(BridgeResult.FailJsonFromException("SettingsWriteFailed", ex));
        }
    }

    /// <summary>
    /// 常用供应商预置模板（GLM / Kimi / MiniMax / 千问 / DeepSeek 等）——
    /// 设置页"添加供应商"时一键填充基地址，用户不必去翻各家文档。
    /// </summary>
    /// <returns>含 <c>{ templates }</c> 的结果 JSON，每项为 <c>{ labelKey, key, baseUrl, model, builtIn }</c>。</returns>
    /// <remarks>
    /// 只回"名称 / 基地址 / 建议模型"，**不含任何 Key**。
    /// 基地址是各家的 OpenAI 兼容端点（协议事实，非密钥）。
    /// </remarks>
    public Task<string> ListAiProviderTemplates()
    {
        return Task.FromResult(BridgeResult.OkJson(new
        {
            templates = new object[]
            {
                new { labelKey = "pages.settings.aiProvider.DeepSeek", key = "DeepSeek", baseUrl = "https://api.deepseek.com/v1/", model = "deepseek-chat", builtIn = true },
                new { labelKey = "pages.settings.aiProvider.ZhipuGLM", key = "ZhipuGLM", baseUrl = "https://open.bigmodel.cn/api/paas/v4/", model = "glm-4-plus", builtIn = false },
                new { labelKey = "pages.settings.aiProvider.MoonshotKimi", key = "MoonshotKimi", baseUrl = "https://api.moonshot.cn/v1/", model = "moonshot-v1-8k", builtIn = false },
                new { labelKey = "pages.settings.aiProvider.MiniMax", key = "MiniMax", baseUrl = "https://api.minimax.chat/v1/", model = "abab6.5s-chat", builtIn = false },
                new { labelKey = "pages.settings.aiProvider.AliyunAI", key = "AliyunAI", baseUrl = "https://dashscope.aliyuncs.com/compatible-mode/v1/", model = "qwen-plus", builtIn = true },
                new { labelKey = "pages.settings.aiProvider.VolcDoubao", key = "VolcDoubao", baseUrl = "https://ark.cn-beijing.volces.com/api/v3/", model = "doubao-pro-32k", builtIn = false },
                new { labelKey = "pages.settings.aiProvider.Siliconflow", key = "Siliconflow", baseUrl = "https://api.siliconflow.cn/v1/", model = "Qwen/Qwen2.5-72B-Instruct", builtIn = true },
                new { labelKey = "pages.settings.aiProvider.GiteeAI", key = "GiteeAI", baseUrl = "https://ai.gitee.com/api/v1/", model = "Qwen2.5-72B-Instruct", builtIn = true },
                new { labelKey = "pages.settings.aiProvider.TencentTokenPlan", key = "TencentTokenPlan", baseUrl = "https://api.lkeap.cloud.tencent.com/v1/", model = "auto", builtIn = false },
                new { labelKey = "pages.settings.aiProvider.OpenAI", key = "OpenAI", baseUrl = "https://api.openai.com/v1/", model = "gpt-4o-mini", builtIn = false },
                new { labelKey = "pages.settings.aiProvider.custom", key = "", baseUrl = "", model = "", builtIn = false },
            },
        }));
    }
}

/// <summary>
/// 新增/更新 AI 供应商的入参。
/// </summary>
/// <param name="Name">供应商键（用户起名；同时是 <c>AiApiKeys</c> 里的键）。</param>
/// <param name="BaseUrl">OpenAI 兼容基地址。</param>
/// <param name="Model">默认模型名。</param>
internal sealed record AiProviderPatch(string? Name, string? BaseUrl, string? Model);
