using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Yuandl.DevTools.Services.Config;

/// <summary>
/// 应用配置的**读写**入口 —— <c>appsettings.json</c> 的落盘与回读。
/// </summary>
/// <remarks>
/// <para>
/// <b>与 <see cref="AppSettingsFile"/> 的分工</b>：那个是"只读、按键路径取值"的轻量读取器
/// （数据库连接串、AI 密钥在启动早期就要用，不能依赖可变状态）；本类是"设置页"用的
/// **可写**入口 —— 整树读、按路径写、原子落盘。两者读的是同一个文件、同一批候选目录。
/// </para>
/// <para>
/// 🔴 <b>敏感段"可写不可读原值"</b>：<c>Database:ConnectionString</c> 与 <c>AiApiKeys</c>
/// 里是明文口令与 API Key。设置页可以**改**它们（用户正当需求），但桥接层**读**时仍只回
/// 脱敏快照 —— 明文永不进渲染进程。合并语义是**按键合并**（见 <see cref="Merge"/>），
/// 写一把新 Key 不会把其它 Key 抹掉。
/// </para>
/// <para>
/// <b>落盘策略</b>：先写同目录临时文件再 <see cref="File.Move(string, string, bool)"/> 替换。
/// 直接截断写会在掉电/崩溃时留下半个 JSON —— 那会让应用下次启动直接读不出配置。
/// </para>
/// </remarks>
internal static class AppSettingsStore
{
    /// <summary>配置文件加锁：多窗口同时保存时串行化，避免互相覆盖。</summary>
    private static readonly object Gate = new();

    /// <summary>
    /// 允许前端写入的**根段**白名单（不在表里的段一律不动）。
    /// </summary>
    /// <remarks>
    /// 这不是"防前端作恶"（前端本就是可信代码），而是**防手滑**：设置页只应碰自己负责的段。
    /// <para>
    /// 🔴 敏感段（<c>Database</c> / <c>AiApiKeys</c>）在 v2 起允许**写**（用户在设置页改
    /// 数据库连接 / AI Key 是正当需求），但**读**仍然是脱敏的（见桥接层）——
    /// 写入走"按键合并"（见 <see cref="Merge"/>），不会把未提交的其它键抹掉。
    /// </para>
    /// </remarks>
    private static readonly HashSet<string> WritableRoots = new(StringComparer.OrdinalIgnoreCase)
    {
        "App",
        "Features",
        "Ffmpeg",
        "Adb",
        // 云音乐 API 基地址（设置页「云音乐」卡片写 CloudApiBaseUrl）。非敏感，整段可读可写。
        "Music",
        "Database",
        "AiApiKeys",
        // 自定义 AI 供应商（键 → { BaseUrl, Model }）。漏掉它会让 SaveAiProvider
        // 静默不落盘却仍回 ok=true —— 已验证脚本必须断言 applied 含本段。
        "AiProviders",
    };

    /// <summary>读取整棵配置树（文件不存在时回空对象）。</summary>
    public static JsonObject ReadTree()
    {
        string? file = ResolveExistingFile();
        if (file is null)
        {
            return new JsonObject();
        }

        try
        {
            string text = File.ReadAllText(file);
            return JsonNode.Parse(text) as JsonObject ?? new JsonObject();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            // 与只读入口一致：解析失败静默降级为空树，不阻断设置页打开
            return new JsonObject();
        }
    }

    /// <summary>当前生效的配置文件路径（优先已存在的；都不存在时给 exe 目录下的路径）。</summary>
    public static string ResolveWritableFilePath()
    {
        return ResolveExistingFile() ?? Path.Combine(AppContext.BaseDirectory, AppSettingsFile.FileName);
    }

    /// <summary>
    /// 合并写入一组「根段 → 值」。
    /// </summary>
    /// <param name="patchJson">
    /// JSON 对象，键是根段名、值是新的节点（可为对象/数组/字符串/数字）。
    /// 非白名单键会被忽略。
    /// </param>
    /// <returns>实际写入的段名；失败时抛异常由桥接层转成业务失败。</returns>
    public static IReadOnlyList<string> Merge(string patchJson)
    {
        JsonObject patch = JsonNode.Parse(patchJson) as JsonObject
            ?? throw new InvalidDataException("配置补丁必须是 JSON 对象");

        lock (Gate)
        {
            string file = ResolveWritableFilePath();
            JsonObject root = ReadTree();
            List<string> applied = [];

            foreach ((string key, JsonNode? value) in patch)
            {
                if (!WritableRoots.Contains(key))
                {
                    continue;
                }

                // 显式写 null = 删除该段（前端"恢复默认"靠这个）
                if (value is null)
                {
                    root.Remove(key);
                    applied.Add(key);
                    continue;
                }

                // 🔴 对象段按键合并而不是整段替换：设置页写 AiApiKeys:GiteeAI 时只持有
                // 这一把 Key（其余的明文它根本拿不到），整段替换会把其它 Key 抹掉。
                // 标量/数组仍整体替换（"恢复默认"语义依赖整值覆盖）。
                if (value is JsonObject patchObj && root[key] is JsonObject existingObj)
                {
                    foreach ((string innerKey, JsonNode? innerValue) in patchObj)
                    {
                        if (innerValue is null)
                        {
                            existingObj.Remove(innerKey);
                        }
                        else
                        {
                            existingObj[innerKey] = innerValue.DeepClone();
                        }
                    }

                    applied.Add(key);
                    continue;
                }

                root[key] = value.DeepClone();
                applied.Add(key);
            }

            if (applied.Count == 0)
            {
                return applied;
            }

            WriteAtomically(file, root);
            return applied;
        }
    }

    /// <summary>取某个根段（不存在时回空对象）—— 供设置页读初始值。</summary>
    public static JsonNode? ReadSection(string name) => ReadTree()[name]?.DeepClone();

    /// <summary>
    /// 文件是否存在（设置页要据此提示"还没有配置文件，保存后会新建"）。
    /// </summary>
    public static bool Exists() => ResolveExistingFile() is not null;

    /// <summary>原子落盘：先写临时文件，再替换目标。</summary>
    private static void WriteAtomically(string file, JsonObject root)
    {
        string? dir = Path.GetDirectoryName(file);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        string temp = file + ".tmp";
        string json = root.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(temp, json);

        // overwrite: true —— 目标存在时直接替换（Windows 上 File.Move 默认要求目标不存在）
        File.Move(temp, file, overwrite: true);
    }

    /// <summary>在候选目录里找第一个真实存在的配置文件。</summary>
    private static string? ResolveExistingFile()
    {
        foreach (string dir in AppSettingsFile.CandidateDirectories())
        {
            string file = Path.Combine(dir, AppSettingsFile.FileName);
            if (File.Exists(file))
            {
                return file;
            }
        }

        return null;
    }
}
