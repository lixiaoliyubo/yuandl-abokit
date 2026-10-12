using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using SqlSugar;
using Yuandl.DevTools.Services.Chat;
using Yuandl.DevTools.Services.Config;
using Yuandl.DevTools.Services.Data;
using Yuandl.Entity.Enums;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>native</c> 域宿主对象 —— 应用设置（`SettingsView` 的后端）。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么配置读写必须走宿主</b>：配置文件 <c>appsettings.json</c> 与 exe 同目录，
/// 页面（<c>https://app.yuandl/</c> 虚拟主机）没有文件系统权限；而且这份文件同时含
/// 数据库明文口令与 AI 密钥，**绝不能整份交给渲染进程**。
/// </para>
/// <para>
/// <b>能力边界</b>（v2 —— 设置页可编辑面扩大后的形态）：
/// <list type="bullet">
///   <item>读：非敏感段（App / Features / Ffmpeg / Adb）整树；敏感段（Database / AiApiKeys）
///         仍只回<b>脱敏快照</b>（是否已配置 + 掩码）—— 明文永不进渲染进程；</item>
///   <item>写：白名单根段（含 Database / AiApiKeys），对象段**按键合并**——
///         写一把 Key 不会抹掉其它 Key（明文本来就不在前端手里）；</item>
///   <item>测试：AI 平台连通性（走模型列表接口）、数据库连通性（SqlSugar 试连）；</item>
///   <item>关于：版本 / 运行时 / WebView2 / 官网信息。</item>
/// </list>
/// </para>
/// </remarks>
public sealed partial class NativeBridge
{
    /// <summary>敏感段名 —— 可写，但读永远只给脱敏快照。</summary>
    private static readonly string[] SensitiveRoots = ["Database", "AiApiKeys"];

    /// <summary>
    /// 读取设置页需要的全部配置。
    /// </summary>
    /// <remarks>
    /// 一次往返给齐：文件路径与是否存在、可写段整树、敏感段脱敏快照、数据库当前生效状态。
    /// 分多次调用会让"路径改了但快照没刷新"这类不一致出现在界面上。
    /// </remarks>
    public Task<string> GetAppSettings()
    {
        try
        {
            JsonObject tree = AppSettingsStore.ReadTree();
            string path = AppSettingsStore.ResolveWritableFilePath();

            // 可写段：整树给前端（Ffmpeg / Adb 是路径，Music 是接口地址，都非敏感；前端要按 schema 画表单）
            JsonObject sections = [];
            foreach (string name in new[] { "App", "Features", "Ffmpeg", "Adb", "Music" })
            {
                if (tree[name] is JsonNode node)
                {
                    sections[name] = node.DeepClone();
                }
            }

            // 敏感段：只回"配没配 + 掩码"，绝不回原值
            List<object> sensitive = [];
            foreach (string name in SensitiveRoots)
            {
                sensitive.Add(BuildMaskedSnapshot(tree, name));
            }

            return Task.FromResult(BridgeResult.OkJson(new
            {
                path,
                exists = AppSettingsStore.Exists(),
                sections,
                sensitive,
                database = BuildDatabaseSnapshot(),
            }));
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJson("SettingsReadFailed", ex.Message));
        }
    }

    /// <summary>
    /// 合并保存配置（只写白名单根段）。
    /// </summary>
    /// <param name="patchJson">
    /// JSON 对象：<c>{ "App": { ... }, "AiApiKeys": { "GiteeAI": "sk-…" } }</c>。
    /// 段值为 <c>null</c> 表示删除该段；对象段内部 <c>null</c> 值删除该键。
    /// 非白名单根段一律被忽略。敏感段（Database / AiApiKeys）**允许写**——
    /// 用户在设置页改库连接 / AI Key 是正当需求；明文只出现在这一次写请求里，
    /// 回读永远是掩码（见 <see cref="GetAppSettings"/>）。
    /// </param>
    public Task<string> SaveAppSettings(string patchJson)
    {
        if (string.IsNullOrWhiteSpace(patchJson))
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidParams", "配置内容不能为空"));
        }

        try
        {
            if (JsonNode.Parse(patchJson) is not JsonObject)
            {
                return Task.FromResult(BridgeResult.FailJson("InvalidParams", "配置补丁必须是 JSON 对象"));
            }
        }
        catch (JsonException ex)
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidParams", $"参数解析失败：{ex.Message}"));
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
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
        {
            return Task.FromResult(BridgeResult.FailJson("SettingsWriteFailed", ex.Message));
        }
    }

    /// <summary>
    /// 打开配置文件所在目录（资源管理器）。
    /// </summary>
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
                // 还没落盘过：给出目录让它自己建，同时把文件写出来免得用户面对空目录
                AppSettingsStore.Merge("{}");
            }

            return Task.FromResult(RevealInExplorerJson(path));
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJson("OpenFailed", ex.Message));
        }
    }

    /// <summary>把某个根段脱敏成"是否配置 + 掩码"。</summary>
    private static object BuildMaskedSnapshot(JsonObject tree, string name)
    {
        if (tree[name] is not JsonNode node)
        {
            return new { name, configured = false, entries = Array.Empty<object>() };
        }

        List<object> entries = [];

        if (node is JsonObject obj)
        {
            foreach ((string key, JsonNode? value) in obj)
            {
                entries.Add(new
                {
                    key,
                    // 只回掩码：长度与首尾各 2 个字符 —— 足以让用户确认"填的是哪一把"
                    masked = Mask(value?.ToString()),
                    configured = !string.IsNullOrWhiteSpace(value?.ToString()),
                });
            }
        }
        else
        {
            entries.Add(new { key = name, masked = Mask(node.ToString()), configured = true });
        }

        return new { name, configured = true, entries };
    }

    /// <summary>把敏感值掩码成 <c>ab****yz</c>（太短则全星）。</summary>
    private static string Mask(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        if (raw.Length <= 6)
        {
            return new string('*', raw.Length);
        }

        return $"{raw[..2]}{new string('*', Math.Min(8, raw.Length - 4))}{raw[^2..]}";
    }

    /// <summary>数据库当前生效状态（脱敏）—— 与只读入口同源，不额外解析。</summary>
    private static object BuildDatabaseSnapshot()
    {
        AppDatabase db = AppDatabase.Shared;
        return new
        {
            configured = db.IsConfigured,
            provider = db.Provider.ToString(),
            description = db.Description,
            source = db.Source,
            problem = db.Problem,
        };
    }

    /* ---------------------------------------------------------------------- */
    /* AI 连通性测试                                                            */
    /* ---------------------------------------------------------------------- */

    /// <summary>
    /// 测试 AI 供应商连通性：拉一次模型列表（OpenAI 兼容 <c>GET {base}models</c>）。
    /// </summary>
    /// <param name="provider">
    /// 供应商键：内置 4 家（DeepSeek / GiteeAI / AliyunAI / Siliconflow）或设置页添加的自定义项。
    /// </param>
    /// <param name="apiKey">
    /// 要测试的 Key；**传空串则用已保存的 Key**（用户"还没保存就想先测"的场景按已存值测）。
    /// </param>
    /// <remarks>
    /// 复用 <see cref="ChatAiClient.ListModelsAsync"/>——与 AI 助手页同一条链路。
    /// 15 秒硬超时，不让界面干等 100 秒。
    /// </remarks>
    public async Task<string> TestAiConnect(string provider, string apiKey)
    {
        if (string.IsNullOrWhiteSpace(provider))
        {
            return BridgeResult.FailJson("InvalidParams", "供应商名称不能为空");
        }

        string key = provider.Trim();

        // 自定义供应商：先确认它在注册表里（否则基地址为空，测了也是白测）
        if (!ChatAiOptions.TryParsePlatform(key, out AIPlatformType platform))
        {
            AiProviderEntry? custom = AiProviderRegistry.Find(key);
            if (custom is null)
            {
                return BridgeResult.FailJson("InvalidParams", $"未知供应商：{provider}");
            }

            if (string.IsNullOrWhiteSpace(custom.BaseUrl))
            {
                return BridgeResult.FailJson("InvalidParams", $"供应商「{key}」还没有配置基地址");
            }

            return await TestCustomProviderAsync(custom, key, apiKey).ConfigureAwait(false);
        }

        string resolvedKey = string.IsNullOrWhiteSpace(apiKey)
            ? ChatAiOptions.ResolveApiKey(platform)
            : apiKey.Trim();

        if (resolvedKey.Length == 0)
        {
            return BridgeResult.FailJson("NoApiKey", "该平台还没有配置 API Key");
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
                    message = string.IsNullOrWhiteSpace(client.ErrorMsg) ? "请求失败" : client.ErrorMsg,
                });
            }

            // ModelResponse.Data 是数组（OpenAI 兼容）；只取名字，绝不回传任何敏感信息
            string[] names = [.. models.Data.Select(m => m.Id).Where(id => !string.IsNullOrEmpty(id)).Take(12)];
            return BridgeResult.OkJson(new { ok = true, latencyMs = latency, models = names, message = $"连通正常（{models.Data.Count} 个模型）" });
        }
        catch (OperationCanceledException)
        {
            return BridgeResult.OkJson(new { ok = false, latencyMs = Environment.TickCount64 - start, message = "连接超时（15 秒）" });
        }
        catch (Exception ex)
        {
            return BridgeResult.OkJson(new { ok = false, latencyMs = Environment.TickCount64 - start, message = ex.Message });
        }
    }

    /// <summary>
    /// 测一个自定义供应商（基地址来自配置）。
    /// </summary>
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
            return BridgeResult.FailJson("NoApiKey", $"供应商「{name}」还没有配置 API Key");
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
                return BridgeResult.OkJson(new { ok = false, latencyMs = latency, message = $"{(int)response.StatusCode} {body}".Trim() });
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
                message = ids.Count > 0 ? $"连通正常（{ids.Count} 个模型）" : "连通正常（未返回模型列表）",
            });
        }
        catch (TaskCanceledException)
        {
            return BridgeResult.OkJson(new { ok = false, latencyMs = Environment.TickCount64 - start, message = "连接超时（15 秒）" });
        }
        catch (Exception ex)
        {
            return BridgeResult.OkJson(new { ok = false, latencyMs = Environment.TickCount64 - start, message = ex.Message });
        }
    }

    /* ---------------------------------------------------------------------- */
    /* 数据库连通性测试                                                          */
    /* ---------------------------------------------------------------------- */

    /// <summary>
    /// 测试数据库连接串：用临时 SqlSugar 客户端跑一次 <c>select 1</c>。
    /// </summary>
    /// <remarks>
    /// 用**临时**客户端而不是 <see cref="AppDatabase.Shared"/>：测的是"表单里还没保存的值"。
    /// 测试结束即释放连接。Sqlite 文件不存在会被自动创建（SqlSugar 行为），测试后不清理 ——
    /// 用户指向哪里就测哪里，与保存后的行为一致。
    /// </remarks>
    public Task<string> TestDatabaseConnection(string provider, string connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidParams", "连接串不能为空"));
        }

        if (!Enum.TryParse(provider, ignoreCase: true, out DbType dbType))
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidParams", $"不支持的数据库类型：{provider}"));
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
                    message = "连接成功",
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

    /* ---------------------------------------------------------------------- */
    /* 关于                                                                     */
    /* ---------------------------------------------------------------------- */

    /// <summary>设置页「关于」卡片的信息（一次往返给齐，避免多个只读小桥接）。</summary>
    public Task<string> GetAboutInfo()
    {
        try
        {
            string webview2 = "未知";
            try
            {
                // 运行时版本（非 SDK 版本）：显示的是用户机器上实际加载的 WebView2 Runtime
                webview2 = Microsoft.Web.WebView2.Core.CoreWebView2Environment.GetAvailableBrowserVersionString();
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
                site = "https://yuandl.cn",
                license = "MIT",
            }));
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJson("AboutFailed", ex.Message));
        }
    }

    /// <summary>
    /// 校验工具路径（FFmpeg / ADB 的 exe 路径是否真实存在）。
    /// </summary>
    /// <param name="kind">工具类型：<c>ffmpeg</c> 或 <c>adb</c>（大小写不敏感）。</param>
    /// <param name="path">用户填写的路径。</param>
    public Task<string> CheckToolPath(string kind, string path)
    {
        string expected = kind?.Trim().ToLowerInvariant() switch
        {
            "ffmpeg" => "ffmpeg.exe",
            "adb" => "adb.exe",
            _ => string.Empty,
        };

        if (expected.Length == 0)
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidParams", $"未知工具类型：{kind}"));
        }

        if (string.IsNullOrWhiteSpace(path))
        {
            return Task.FromResult(BridgeResult.OkJson(new { exists = false, message = "未填写路径" }));
        }

        string trimmed = path.Trim();
        bool isExe = trimmed.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
        bool exists = File.Exists(trimmed);
        bool looksRight = Path.GetFileName(trimmed).Equals(expected, StringComparison.OrdinalIgnoreCase);

        string message = exists switch
        {
            true when looksRight => "路径有效",
            true => $"文件存在，但不是 {expected}（功能调用时可能失败）",
            false when isExe => "文件不存在，请确认路径",
            _ => $"文件不存在（应为 {expected} 的完整路径）",
        };

        return Task.FromResult(BridgeResult.OkJson(new { exists, looksRight, message }));
    }

    /* ---------------------------------------------------------------------- */
    /* AI 供应商清单（内置 + 自定义）                                            */
    /* ---------------------------------------------------------------------- */

    /// <summary>列出全部 AI 供应商（内置 4 家 + 用户在设置页添加的自定义项）。</summary>
    /// <remarks>只回"键 / 显示名 / 基地址 / 模型名 / 是否已配置 Key"，**绝不回 Key 明文**。</remarks>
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
            return Task.FromResult(BridgeResult.FailJson("SettingsReadFailed", ex.Message));
        }
    }

    /// <summary>
    /// 新增/更新一条自定义 AI 供应商。
    /// </summary>
    /// <param name="json">
    /// <c>{ name, baseUrl, model }</c>。内置项（DeepSeek / GiteeAI / AliyunAI / Siliconflow）
    /// 不允许覆盖 —— 它们的基地址是代码常量。
    /// </param>
    public Task<string> SaveAiProvider(string json)
    {
        AiProviderPatch? patch = BridgeJson.Deserialize<AiProviderPatch>(json);
        if (patch is null || string.IsNullOrWhiteSpace(patch.Name))
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidParams", "供应商名称不能为空"));
        }

        string name = patch.Name.Trim();
        if (string.IsNullOrWhiteSpace(patch.BaseUrl))
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidParams", "基地址不能为空"));
        }

        if (AiProviderRegistry.IsBuiltIn(name))
        {
            return Task.FromResult(BridgeResult.FailJson(
                "BuiltInProvider",
                $"「{name}」是内置供应商，基地址不可修改；如需自定义请另起名称"));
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
            //    旧实现因此出现过"回 ok=true 但列表里查不到"的假成功。
            if (!applied.Contains(AiProviderRegistry.ProvidersSection, StringComparer.OrdinalIgnoreCase))
            {
                return Task.FromResult(BridgeResult.FailJson(
                    "SettingsWriteRejected",
                    $"配置段「{AiProviderRegistry.ProvidersSection}」不在可写白名单内，供应商未保存"));
            }

            return Task.FromResult(BridgeResult.OkJson(new
            {
                saved = true,
                applied,
                name,
            }));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
        {
            return Task.FromResult(BridgeResult.FailJson("SettingsWriteFailed", ex.Message));
        }
    }

    /// <summary>
    /// 删除一条自定义 AI 供应商（连同它的 API Key 一起清掉）。
    /// </summary>
    /// <remarks>
    /// 内置项拒绝删除 —— 删了会让旧数据里的平台名解析不到。
    /// </remarks>
    /// <param name="name">供应商键。</param>
    public Task<string> DeleteAiProvider(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidParams", "供应商名称不能为空"));
        }

        string key = name.Trim();
        if (AiProviderRegistry.IsBuiltIn(key))
        {
            return Task.FromResult(BridgeResult.FailJson("BuiltInProvider", $"「{key}」是内置供应商，不能删除"));
        }

        if (AiProviderRegistry.Find(key) is null)
        {
            return Task.FromResult(BridgeResult.FailJson("ProviderNotFound", $"没有找到供应商「{key}」"));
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
                return Task.FromResult(BridgeResult.FailJson(
                    "SettingsWriteRejected",
                    $"配置段「{AiProviderRegistry.ProvidersSection}」不在可写白名单内，供应商未删除"));
            }

            return Task.FromResult(BridgeResult.OkJson(new { removed = true, applied, name = key }));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
        {
            return Task.FromResult(BridgeResult.FailJson("SettingsWriteFailed", ex.Message));
        }
    }

    /// <summary>
    /// 常用供应商预置模板（GLM / Kimi / MiniMax / 千问 / DeepSeek 等）——
    /// 设置页"添加供应商"时一键填充基地址，用户不必去翻各家文档。
    /// </summary>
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
                new { name = "深度求索 DeepSeek", key = "DeepSeek", baseUrl = "https://api.deepseek.com/v1/", model = "deepseek-chat", builtIn = true },
                new { name = "智谱 GLM", key = "ZhipuGLM", baseUrl = "https://open.bigmodel.cn/api/paas/v4/", model = "glm-4-plus", builtIn = false },
                new { name = "月之暗面 Kimi", key = "MoonshotKimi", baseUrl = "https://api.moonshot.cn/v1/", model = "moonshot-v1-8k", builtIn = false },
                new { name = "MiniMax", key = "MiniMax", baseUrl = "https://api.minimax.chat/v1/", model = "abab6.5s-chat", builtIn = false },
                new { name = "阿里云百炼（千问）", key = "AliyunAI", baseUrl = "https://dashscope.aliyuncs.com/compatible-mode/v1/", model = "qwen-plus", builtIn = true },
                new { name = "字节豆包 Seed", key = "VolcDoubao", baseUrl = "https://ark.cn-beijing.volces.com/api/v3/", model = "doubao-pro-32k", builtIn = false },
                new { name = "硅基流动 Siliconflow", key = "Siliconflow", baseUrl = "https://api.siliconflow.cn/v1/", model = "Qwen/Qwen2.5-72B-Instruct", builtIn = true },
                new { name = "Gitee AI", key = "GiteeAI", baseUrl = "https://ai.gitee.com/api/v1/", model = "Qwen2.5-72B-Instruct", builtIn = true },
                new { name = "腾讯云 Token Plan", key = "TencentTokenPlan", baseUrl = "https://api.lkeap.cloud.tencent.com/v1/", model = "auto", builtIn = false },
                new { name = "OpenAI", key = "OpenAI", baseUrl = "https://api.openai.com/v1/", model = "gpt-4o-mini", builtIn = false },
                new { name = "自定义（OpenAI 兼容）", key = "", baseUrl = "", model = "", builtIn = false },
            },
        }));
    }
}

/// <summary>新增/更新 AI 供应商的入参。</summary>
/// <param name="Name">供应商键（用户起名；同时是 <c>AiApiKeys</c> 里的键）。</param>
/// <param name="BaseUrl">OpenAI 兼容基地址。</param>
/// <param name="Model">默认模型名。</param>
internal sealed record AiProviderPatch(string? Name, string? BaseUrl, string? Model);
