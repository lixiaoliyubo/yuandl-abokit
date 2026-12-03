// 【模块】src/Yuandl.Services/Config/AppSettingsStore.cs
// 【前端入口】经宿主桥接 NativeBridge.Settings 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Yuandl.Services.Config;

/// <summary>
/// 应用配置的**读写**入口 —— <c>appsettings.json</c> 的落盘与回读。
/// </summary>
/// <remarks>
/// <para>
/// <b>与 <see cref="AppSettingsFile"/> 的分工</b>：那个是"只读、按键路径取值"的轻量读取器
/// （数据库连接串、AI 密钥在启动早期就要用，不能依赖可变状态）；本类是"设置页"用的
/// **可写**入口 —— 整树读、按路径写、原子落盘。两者读同一批候选文件（默认配置 + 开发覆盖层）。
/// </para>
/// <para>
/// <b>读写分离的两份文件</b>：<c>appsettings.json</c> 随仓库分发、只存默认值；
/// 开发态的写入一律落到被 .gitignore 忽略的 <c>appsettings.Development.json</c>。
/// 这样设置页保存的数据库口令与 AI Key 不会进入待提交改动 ——
/// 默认值是"模板"，本机值是"私有数据"，两者物理隔离。
/// 发布态（<c>Production</c>）没有覆盖层，仍是单文件就地读写，与改造前一致。
/// </para>
/// <para>
/// <b>敏感段与原值一视同仁</b>：<c>Database:ConnectionString</c> 与 <c>AiApiKeys</c>
/// 里是明文口令与 API Key。设置页读也返回原值 —— 本机桌面程序里挡住值只是让
/// 表单变成半盲的，不增加安全性。合并语义是**按键合并**（见 <see cref="Merge"/>），
/// 写一把新 Key 不会把其它 Key 抹掉。
/// </para>
/// <para>
/// <b>落盘策略</b>：先写同目录临时文件再 <see cref="File.Move(string, string, bool)"/> 替换。
/// 直接截断写会在掉电/崩溃时留下半个 JSON —— 那会让应用下次启动直接读不出配置。
/// </para>
/// </remarks>
internal static class AppSettingsStore
{
    /// <summary>
    /// 配置文件加锁：多窗口同时保存时串行化，避免互相覆盖。
    /// </summary>
    private static readonly object Gate = new();

    /// <summary>
    /// 落盘用的序列化选项：缩进 + **不转义非 ASCII**。
    /// </summary>
    /// <remarks>
    /// 默认编码器会把中文写成 <c>\u5E94\u7528</c> —— 而这份文件是给人看、给人手改的
    /// （它的 <c>"//"</c> 注释键就是给用户读的说明），一存就全变天书。
    /// <para>
    /// 用 <see cref="JavaScriptEncoder.UnsafeRelaxedJsonEscaping"/> 是安全的：本 JSON 只落盘、
    /// 从不内联进 HTML，故没有"不转义 <c>&lt;</c>/<c>&amp;</c> 导致 XSS"的那一面。
    /// </para>
    /// </remarks>
    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>
    /// 允许前端写入的**根段**白名单（不在表里的段一律不动）。
    /// </summary>
    /// <remarks>
    /// 这不是"防前端作恶"（前端本就是可信代码），而是**防手滑**：设置页只应碰自己负责的段。
    /// <para>
    /// 🔴 <c>Database</c> / <c>AiApiKeys</c> 与其它段**同等对待**：可读（整树原值）也可写。
    /// v2 曾经让它们"可写不可读原文"（只回掩码），代价是设置页成了半盲表单 ——
    /// 打开页面看不到文件里真正存的是什么。本应用是本机桌面程序，配置文件本来就是
    /// 当前用户可读可写的普通文件，挡住值不增加安全性。详见 <c>NativeBridge.Settings</c>。
    /// 写入走"按键合并"（见 <see cref="Merge"/>），不会把未提交的其它键抹掉。
    /// </para>
    /// </remarks>
    private static readonly HashSet<string> WritableRoots = new(StringComparer.OrdinalIgnoreCase)
    {
        "App",
        "Features",
        "Ffmpeg",
        "Adb",
        // scrcpy 投屏工具的完整路径（设置页「工具路径」第三项），ADB 页投屏时读取
        "Scrcpy",
        // yt-dlp 完整路径（设置页「工具路径」第四项），视频直链解析时读取
        "YtDlp",
        // 云音乐 API 基地址（设置页「云音乐」卡片写 CloudApiBaseUrl）。非敏感，整段可读可写。
        "Music",
        "Database",
        "AiApiKeys",
        // 自定义 AI 供应商（键 → { BaseUrl, Model }）。漏掉它会让 SaveAiProvider
        // 静默不落盘却仍回 ok=true —— 已验证脚本必须断言 applied 含本段。
        "AiProviders",
        // 翻译引擎配置（各引擎密钥/自定义 API 地址）。翻译页 SaveTranslatorConfig 走按键合并写入。
        "Translator",
        // 屏幕明暗调节参数（Gamma Ramp 档位）。屏幕调节页保存"开机恢复"档用。
        "ScreenAdjust",
    };

    /// <summary>
    /// 读取整棵配置树 —— <b>默认配置打底，环境覆盖层逐键盖上</b>。
    /// </summary>
    /// <returns>合并后的配置根对象；所有层都缺失或非法时为空对象（不抛异常）。</returns>
    /// <remarks>
    /// 合并顺序是 <see cref="AppSettingsFile.LayerFilePaths"/> 的**逆序**（低优先级先合并），
    /// 对象段递归合并而非整段替换 —— 覆盖层只写了一个 AI Key 时，
    /// 默认配置里该段的其他键不能消失。
    /// </remarks>
    public static JsonObject ReadTree()
    {
        // 首次运行：把 exe 目录的默认配置迁到用户目录，保证"读到的"和"后续写入的"是同一份
        MigrateSeedIfNeeded();

        JsonObject merged = new();
        foreach (string file in AppSettingsFile.LayerFilePaths().Reverse())
        {
            if (ReadSingleFile(file) is { } layer)
            {
                MergeInto(merged, layer);
            }
        }

        return merged;
    }

    /// <summary>
    /// 读单个配置文件为对象（不做任何层叠）。
    /// </summary>
    /// <param name="file">配置文件绝对路径。</param>
    /// <returns>解析出的根对象；文件缺失、非法或读取失败返回 <see langword="null"/>。</returns>
    private static JsonObject? ReadSingleFile(string file)
    {
        try
        {
            string text = File.ReadAllText(file);
            return JsonNode.Parse(text) as JsonObject;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            // 与只读入口一致：解析失败不阻断，交由上层决定是"跳过这层"还是"回空树"
            return null;
        }
    }

    /// <summary>
    /// 把 <paramref name="source"/> 递归合并进 <paramref name="target"/>（后者胜出）。
    /// </summary>
    /// <param name="target">被打底的对象（会被就地修改）。</param>
    /// <param name="source">高优先级配置。</param>
    private static void MergeInto(JsonObject target, JsonObject source)
    {
        foreach ((string key, JsonNode? value) in source)
        {
            // 🔴 对象段递归合并：覆盖层只写了 AiApiKeys:DeepSeek 时，
            // 整段替换会把默认配置里该段其他键连同设置页刚存的其它 Key 一起冲掉。
            if (value is JsonObject sourceObj && target[key] is JsonObject targetObj)
            {
                MergeInto(targetObj, sourceObj);
                continue;
            }

            // 显式 null = 该段被声明为空（读取方据此视为"未配置"）
            if (value is null)
            {
                target.Remove(key);
                continue;
            }

            target[key] = value.DeepClone();
        }
    }

    /// <summary>
    /// 程序**实际写入**的配置文件 —— 开发态是环境覆盖层，其余情况是 <c>appsettings.json</c>。
    /// </summary>
    /// <returns>可写配置文件的绝对路径。</returns>
    /// <remarks>
    /// <para>
    /// 开发态落覆盖层（<c>appsettings.Development.json</c>），因为 `appsettings.json` 已随仓库分发、
    /// 只存默认值 —— 设置页一旦把数据库口令与 AI Key 写回它，这些值就会出现在待提交的改动里。
    /// 把写入隔离到被 .gitignore 忽略的覆盖层，默认值是"只读模板"，本机值是"私有数据"，两者不混。
    /// </para>
    /// <para>
    /// 发布态（<c>Production</c>）没有覆盖层，行为与改造前完全一致：单文件、就地读写。
    /// <c>Clean</c>/<c>重新生成</c> 不会改写它；exe 目录的副本由 MSBuild 按
    /// <c>CopyToOutputDirectory="PreserveNewest"</c> 拷入。
    /// </para>
    /// </remarks>
    public static string ResolveWritableFilePath() => ResolveWriteFilePath();

    /// <summary>
    /// 计算实际写入目标（见 <see cref="ResolveWritableFilePath"/>）。
    /// </summary>
    /// <returns>开发态返回覆盖层路径，否则返回 <see cref="AppSettingsFile.LiveFilePath"/>。</returns>
    private static string ResolveWriteFilePath()
    {
        if (!AppSettingsFile.IsDevelopmentLayerEnabled)
        {
            return AppSettingsFile.LiveFilePath;
        }

        return Path.Combine(AppSettingsFile.LiveDirectory, AppSettingsFile.EnvironmentFileName);
    }

    /// <summary>
    /// 判断给定路径是否就是默认配置文件（<c>appsettings.json</c>）。
    /// </summary>
    /// <param name="file">待判断的绝对路径。</param>
    /// <returns>指向默认配置文件返回 <see langword="true"/>。</returns>
    private static bool IsBaseFile(string file)
    {
        try
        {
            return string.Equals(
                Path.GetFullPath(file),
                Path.GetFullPath(AppSettingsFile.LiveFilePath),
                StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or PathTooLongException)
        {
            return false;
        }
    }

    /// <summary>
    /// 可写配置还不存在时，把"随包分发的默认配置"（exe 目录那份）复制过去当种子。
    /// </summary>
    /// <returns>真正发生了复制返回 <see langword="true"/>；已有配置或找不到种子返回 <see langword="false"/>。</returns>
    /// <remarks>
    /// 只做一次性补齐：可写配置已存在就**绝不覆盖**（这正是"重启丢配置"的反面）。
    /// 找不到种子也正常 —— 说明本来就是从零开始，设置页保存时会新建。
    /// </remarks>
    public static bool MigrateSeedIfNeeded()
    {
        lock (Gate)
        {
            try
            {
                if (File.Exists(AppSettingsFile.LiveFilePath))
                {
                    return false;
                }

                string? seed = AppSettingsFile.FindSeedFile();
                if (seed is null)
                {
                    return false;
                }

                Directory.CreateDirectory(AppSettingsFile.LiveDirectory);
                // overwrite: false —— 极端并发下已存在就放弃，绝不覆盖用户数据
                File.Copy(seed, AppSettingsFile.LiveFilePath, overwrite: false);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // 迁移失败不该阻断启动：退回"读种子、写可写落点"的正常路径即可
                return false;
            }
        }
    }

    /// <summary>
    /// 合并写入一组「根段 → 值」，写入目标见 <see cref="ResolveWritableFilePath"/>。
    /// </summary>
    /// <remarks>
    /// 开发态写覆盖层时**只保存本次修改涉及的段**，不把整棵合并树搬进去 ——
    /// 覆盖层是差异文件，全量快照会让 <c>appsettings.json</c> 后续的默认值改动失效。
    /// 段值为 <c>null</c> 表示从覆盖层移除该段，读取时自然回落到默认配置，即"恢复默认"。
    /// </remarks>
    /// <param name="patchJson">JSON 对象，键是根段名、值是新的节点（可为对象/数组/字符串/数字）。非白名单键会被忽略。</param>
    /// <returns>实际写入的段名；失败时抛异常由桥接层转成业务失败。</returns>
    public static IReadOnlyList<string> Merge(string patchJson)
    {
        JsonObject patch = JsonNode.Parse(patchJson) as JsonObject
            ?? throw new HostMessageException("pages.settings.errors.patchNotObject");

        lock (Gate)
        {
            string file = ResolveWritableFilePath();

            // 🔴 写覆盖层时只读它自己：若读合并树，会把整份默认配置搬进覆盖层，
            // 之后 `appsettings.json` 里改默认值就不再生效（覆盖层里的旧副本一直盖着它）。
            // 覆盖层只保存"需要覆盖的差异"，这也是它体积稳定、可人工审阅的原因。
            JsonObject root = IsBaseFile(file)
                ? ReadTree()
                : ReadSingleFile(file) ?? new JsonObject();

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

    /// <summary>
    /// 取某个根段（不存在时回空对象）—— 供设置页读初始值。
    /// </summary>
    /// <param name="name">根段名，如 <c>App</c> / <c>AiApiKeys</c>。</param>
    /// <returns>该段的深拷贝节点（调用方改它不会影响文件内容）；段不存在时返回 <c>null</c>。</returns>
    public static JsonNode? ReadSection(string name) => ReadTree()[name]?.DeepClone();

    /// <summary>
    /// 读一个布尔型开关（App 段的 <c>minimizeToTrayOnClose</c> / <c>enableDiagnostics</c> 等）。
    /// </summary>
    /// <param name="section">根段名。</param>
    /// <param name="key">段内属性名。</param>
    /// <param name="fallback">键缺失、值非法或读取失败时的兜底值。</param>
    /// <returns>配置中的布尔值；读不到时回 <paramref name="fallback"/>。</returns>
    /// <remarks>
    /// 🔴 <b>每次都现读</b>：宿主读取方（关闭转托盘、诊断开关）都要求"设置页改完立刻生效"，
    /// 不做进程内缓存；开关是低频动作，一次小 JSON 解析可忽略。
    /// </remarks>
    public static bool ReadBoolSwitch(string section, string key, bool fallback)
    {
        try
        {
            return ReadSection(section)?[key]?.GetValue<bool>() ?? fallback;
        }
        catch
        {
            // 值不是布尔（手改配置写错类型）或文件读不出时按兜底值处理
            return fallback;
        }
    }

    /// <summary>
    /// 确保实际写入目标存在（不存在时按目标类型生成）。
    /// </summary>
    /// <remarks>
    /// 供「打开配置文件」用：那个入口若发现文件不存在就空手打开一个目录，
    /// 用户会以为配置根本没生成。这里保证点开就能看到文件。
    /// <para>
    /// 覆盖层只生成一行说明 —— 它是差异文件，搬运整份默认配置会让后续默认值失效。
    /// </para>
    /// </remarks>
    public static void EnsureFile()
    {
        lock (Gate)
        {
            string file = ResolveWritableFilePath();
            if (File.Exists(file))
            {
                return;
            }

            if (!IsBaseFile(file))
            {
                JsonObject stub = new()
                {
                    ["//"] = "本机开发配置：只写需要覆盖 appsettings.json 的项。本文件已被 .gitignore 忽略，请勿提交。",
                };
                WriteAtomically(file, stub);
                return;
            }

            // ReadTree() 内部已先做种子迁移；此处落盘的是"迁移后 or 空"的树
            WriteAtomically(file, ReadTree());
        }
    }

    /// <summary>
    /// 实际写入目标是否存在（设置页要据此提示"还没有配置文件，保存后会新建"）。
    /// </summary>
    /// <returns>可写目标文件存在返回 <c>true</c>。</returns>
    public static bool Exists() => File.Exists(ResolveWritableFilePath());

    /// <summary>
    /// 原子落盘：先写临时文件，再替换目标。
    /// </summary>
    /// <param name="file">目标配置文件绝对路径（目录不存在会自动创建）。</param>
    /// <param name="root">要写入的完整配置树。</param>
    private static void WriteAtomically(string file, JsonObject root)
    {
        string? dir = Path.GetDirectoryName(file);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        string temp = file + ".tmp";
        string json = root.ToJsonString(WriteOptions);
        File.WriteAllText(temp, json);

        // overwrite: true —— 目标存在时直接替换（Windows 上 File.Move 默认要求目标不存在）
        File.Move(temp, file, overwrite: true);
    }
}
