using System.IO;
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

            // 可写段：整树给前端（Ffmpeg / Adb 是路径，非敏感；前端要按 schema 画表单）
            JsonObject sections = [];
            foreach (string name in new[] { "App", "Features", "Ffmpeg", "Adb" })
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
    /// 测试 AI 平台连通性：拉一次模型列表（OpenAI 兼容 <c>GET {base}models</c>）。
    /// </summary>
    /// <param name="provider">平台名（DeepSeek / GiteeAI / AliyunAI / Siliconflow，大小写不敏感）。</param>
    /// <param name="apiKey">
    /// 要测试的 Key；**传空串则用已保存的 Key**（用户"还没保存就想先测"的场景按已存值测）。
    /// </param>
    /// <remarks>
    /// 复用 <see cref="ChatAiClient.ListModelsAsync"/>——与 AI 助手页同一条链路，
    /// 测通了就等于"那页能用"。15 秒硬超时，不让界面干等 100 秒。
    /// </remarks>
    public async Task<string> TestAiConnect(string provider, string apiKey)
    {
        if (!ChatAiOptions.TryParsePlatform(provider, out AIPlatformType platform))
        {
            return BridgeResult.FailJson("InvalidParams", $"未知平台：{provider}");
        }

        string key = string.IsNullOrWhiteSpace(apiKey)
            ? ChatAiOptions.ResolveApiKey(platform)
            : apiKey.Trim();

        if (key.Length == 0)
        {
            return BridgeResult.FailJson("NoApiKey", "该平台还没有配置 API Key");
        }

        ChatAiClient client = new(p => new ChatAiTarget(ChatAiOptions.ResolveBaseUrl(p), key));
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
}
