using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using Yuandl.DevTools.Services.Config;
using Yuandl.DevTools.Services.Data;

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
/// <b>能力边界</b>（刻意收窄）：
/// <list type="bullet">
///   <item>读：只回<b>非敏感</b>段的整树 + 敏感段的<b>脱敏快照</b>（是否已配置 + 掩码）；</item>
///   <item>写：只合并白名单根段（<c>App</c> / <c>Features</c>），密钥段的键名一律拒收。</item>
/// </list>
/// 这样设置页可以随便长功能，而"把密钥发给前端"这件事在桥接层就堵死了。
/// </para>
/// </remarks>
public sealed partial class NativeBridge
{
    /// <summary>敏感段名 —— 前端只能看到脱敏快照，不能读原值、不能写。</summary>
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

            // 可写段：整树给前端（这些段没有秘密，前端要按 schema 画表单）
            JsonObject sections = [];
            foreach (string name in new[] { "App", "Features" })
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
    /// JSON 对象：<c>{ "App": { ... }, "Features": { ... } }</c>。
    /// 段值为 <c>null</c> 表示删除该段。非白名单键、以及任何敏感段键，一律被忽略。
    /// </param>
    public Task<string> SaveAppSettings(string patchJson)
    {
        if (string.IsNullOrWhiteSpace(patchJson))
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidParams", "配置内容不能为空"));
        }

        // 先看有没有人试图写敏感段 —— 有就整体拒绝（而不是悄悄跳过），
        // 让"前端代码写错了"在开发期就暴露，而不是上线后表现为"改了没生效"
        try
        {
            if (JsonNode.Parse(patchJson) is JsonObject probe)
            {
                foreach (string name in SensitiveRoots)
                {
                    if (probe.ContainsKey(name))
                    {
                        return Task.FromResult(BridgeResult.FailJson(
                            "SensitiveSection",
                            $"不允许通过界面修改「{name}」段（含明文口令/密钥），请直接编辑 appsettings.json"));
                    }
                }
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
}
