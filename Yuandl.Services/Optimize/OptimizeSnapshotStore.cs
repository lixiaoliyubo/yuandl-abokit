// 【模块】Yuandl.Services/Optimize/OptimizeSnapshotStore.cs
// 【前端入口】经宿主桥接 NativeBridge.Optimize、NativeBridge.Duplicate 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Yuandl.Services.RegistryWrap;

namespace Yuandl.Services.Optimize;

/// <summary>
/// 「系统优化」写入前的注册表快照与撤销。
/// </summary>
/// <remarks>
/// <para>
/// 🔴 <b>为什么需要它</b>（用户 2026-10-12 实际事故的直接教训）：
/// 用户勾选「隐藏快捷方式小箭头」后桌面与文件夹图标全部消失。当时**没有任何事前留底**，
/// 只能靠人工分析注册表才知道写的是什么、原值是什么。若当时有一份"写入前快照"，
/// 一键撤销即可恢复，不必排查系统文件。
/// </para>
/// <para>
/// 设计要点：
/// <list type="bullet">
/// <item>快照存 <b>JSON</b>（人类可读，便于用户自行检查/手工恢复，不引入二进制格式）；</item>
/// <item>落点 <c>%LOCALAPPDATA%\Yuandl.DevTools\optimize-snapshot.json</c>
///       —— 用户级目录，不污染项目、不需要管理员权限；</item>
/// <item>**只记"本次写入会改动的那一个值"**，不整键导出（避免把别人的数据写进我们的文件）；</item>
/// <item>记录"值原本不存在"这一状态（<see cref="SnapshotValue.Existed"/> = false），
///       撤销时按"删除该值"处理，而不是写回一个假的值；</item>
/// <item>同一 (hive, path, name) 只保留**最早**的一条 —— 撤销要回到"用户动手之前"，
///       而不是回到"上一次点击之前"。</item>
/// </list>
/// </para>
/// </remarks>
internal static class OptimizeSnapshotStore
{
    /// <summary>
    /// 快照里记录的一个注册表值。
    /// </summary>
    /// <param name="Hive">根键名（<c>HKEY_CURRENT_USER</c> / <c>HKEY_LOCAL_MACHINE</c>）。</param>
    /// <param name="Path">键路径。</param>
    /// <param name="Name">值名（空串表示默认值）。</param>
    /// <param name="Existed">写入前该值是否已存在。</param>
    /// <param name="Kind">值类型（<see cref="RegistryTypeKind"/>）。</param>
    /// <param name="Value">原值的序列化文本（<paramref name="Existed"/> 为 false 时为空）。</param>
    internal sealed record SnapshotValue(
        [property: JsonPropertyName("hive")] string Hive,
        [property: JsonPropertyName("path")] string Path,
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("existed")] bool Existed,
        [property: JsonPropertyName("kind")] RegistryTypeKind Kind,
        [property: JsonPropertyName("value")] string? Value);

    /// <summary>
    /// 快照文件里的值类型分档（与注册表值类型对应，只覆盖本页用到的几种）。
    /// </summary>
    internal enum RegistryTypeKind
    {
        /// <summary>
        /// 不存在 / 未知
        /// </summary>
        None = 0,

        /// <summary>
        /// DWORD（int）
        /// </summary>
        Dword = 1,

        /// <summary>
        /// 字符串
        /// </summary>
        String = 2,

        /// <summary>
        /// 二进制
        /// </summary>
        Binary = 3,
    }

    /// <summary>
    /// 快照文件整体结构。
    /// </summary>
    private sealed record SnapshotFile(
        [property: JsonPropertyName("createdAt")] DateTimeOffset CreatedAt,
        [property: JsonPropertyName("values")] List<SnapshotValue> Values);

    /// <summary>
    /// 快照 JSON 的序列化选项：缩进 + 不转义中文（用户可能直接打开文件看）。
    /// </summary>
    private static readonly JsonSerializerOptions s_json = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>
    /// 快照文件路径（用户级，不需要管理员权限）。
    /// </summary>
    private static string SnapshotPath
    {
        get
        {
            string dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Yuandl.DevTools");
            return Path.Combine(dir, "optimize-snapshot.json");
        }
    }

    /// <summary>
    /// 快照文件的读写锁（跨线程串行化读改写）。
    /// </summary>
    private static readonly object s_gate = new();

    /// <summary>
    /// 记录一个值"写入前的状态"。同一 (hive, path, name) 已存在记录时**不覆盖**（保留最早的那份）。
    /// </summary>
    /// <param name="root">根键。</param>
    /// <param name="path">键路径。</param>
    /// <param name="name">值名（空串为默认值）。</param>
    /// <returns>记录成功返回 <see langword="true"/>。</returns>
    /// <remarks>
    /// 🔴 <b>失败不能阻断主流程</b>：快照是"附加保障"，写不进快照文件不应该导致用户改设置失败。
    /// 但失败要在 <see cref="Debug"/> 留痕，便于排查。
    /// </remarks>
    public static bool Capture(IRegistryKey root, string path, string name)
    {
        try
        {
            SnapshotValue entry = ReadCurrent(root, path, name);

            lock (s_gate)
            {
                SnapshotFile file = LoadUnsafe();
                bool already = file.Values.Exists(v =>
                    string.Equals(v.Hive, entry.Hive, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(v.Path, entry.Path, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(v.Name, entry.Name, StringComparison.Ordinal));

                if (!already)
                {
                    file.Values.Add(entry);
                    SaveUnsafe(file);
                }
            }

            return true;
        }
        catch (Exception ex)
        {
            AppLog.Debug($"[Optimize] 记录快照失败（{path}\\{name}）：{ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// 是否已有可用快照。
    /// </summary>
    /// <returns>快照文件存在且至少含一条记录时返回 <see langword="true"/>；文件缺失或损坏返回 <see langword="false"/>。</returns>
    public static bool HasSnapshot()
    {
        try
        {
            lock (s_gate)
            {
                return LoadUnsafe().Values.Count > 0;
            }
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// 快照创建时间（无快照返回 <see langword="null"/>）。
    /// </summary>
    /// <returns>快照文件记录的本地时间；无记录或读取失败时为 <see langword="null"/>。</returns>
    public static DateTimeOffset? SnapshotCreatedAt()
    {
        try
        {
            lock (s_gate)
            {
                SnapshotFile file = LoadUnsafe();
                return file.Values.Count > 0 ? file.CreatedAt : null;
            }
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// 用快照还原注册表，然后清空快照。
    /// </summary>
    /// <returns>结构化结果（成功 / 失败条数、是否无记录、异常原文）；摘要文案由前端渲染。</returns>
    /// <remarks>
    /// 🔴 <b>逐条独立还原</b>：一条失败（例如该键已被系统策略接管、无写权限）不影响其余条目。
    /// 结果里同时给出成功与失败数，让用户知道"还原了几项、还有几项没还原"。
    /// </remarks>
    public static SnapshotRestoreResult Restore()
    {
        try
        {
            SnapshotFile file;
            lock (s_gate)
            {
                file = LoadUnsafe();
                if (file.Values.Count == 0)
                {
                    return new SnapshotRestoreResult(0, 0, NoRecord: true, ErrorDetail: null);
                }

                // 先还原（用文件里的数据），成功后再清空文件 —— 顺序反了会丢数据
                var restored = 0;
                var failed = 0;

                foreach (SnapshotValue entry in file.Values)
                {
                    if (RestoreOne(entry))
                    {
                        restored++;
                    }
                    else
                    {
                        failed++;
                    }
                }

                // 全部或部分还原后清空：再点一次"撤销"不会重复还原（注册表已是原始状态）
                SaveUnsafe(new SnapshotFile(DateTimeOffset.Now, []));

                return new SnapshotRestoreResult(restored, failed, NoRecord: false, ErrorDetail: null);
            }
        }
        catch (Exception ex)
        {
            AppLog.Debug($"[Optimize] 还原快照失败：{ex.Message}");
            return new SnapshotRestoreResult(0, 0, NoRecord: false, ErrorDetail: ex.Message);
        }
    }

    /// <summary>
    /// 快照还原结果（🔴 只给结构化数据，文案归前端）。
    /// </summary>
    /// <param name="Restored">成功还原的条目数。</param>
    /// <param name="Failed">还原失败的条目数。</param>
    /// <param name="NoRecord">快照里没有可还原记录。</param>
    /// <param name="ErrorDetail">还原过程异常原文（无异常时为 null，属数据不翻译）。</param>
    public readonly record struct SnapshotRestoreResult(
        int Restored,
        int Failed,
        bool NoRecord,
        string? ErrorDetail)
    {
        /// <summary>
        /// 是否全部还原成功。
        /// </summary>
        public bool Success => !NoRecord && Failed == 0 && ErrorDetail is null;
    }

    /// <summary>
    /// 丢弃快照（不还原）。
    /// </summary>
    public static void Clear()
    {
        try
        {
            lock (s_gate)
            {
                SaveUnsafe(new SnapshotFile(DateTimeOffset.Now, []));
            }
        }
        catch (Exception ex)
        {
            AppLog.Debug($"[Optimize] 清空快照失败：{ex.Message}");
        }
    }

    // 内部实现

    /// <summary>
    /// 读某个注册表值当前的状态（值不存在或读取失败时记为"原本不存在"）。
    /// </summary>
    /// <param name="root">根键（用于推出 hive 名）。</param>
    /// <param name="path">键路径。</param>
    /// <param name="name">值名（空串表示默认值）。</param>
    /// <returns>可直接落盘的单条快照记录。</returns>
    private static SnapshotValue ReadCurrent(IRegistryKey root, string path, string name)
    {
        string hive = ResolveHiveName(root);

        try
        {
            using IRegistryKey? key = root.OpenSubKey(path);
            if (key is null)
            {
                return new SnapshotValue(hive, path, name, false, RegistryTypeKind.None, null);
            }

            object? raw = string.IsNullOrEmpty(name) ? key.GetValue(string.Empty) : key.GetValue(name);
            return raw switch
            {
                null => new SnapshotValue(hive, path, name, false, RegistryTypeKind.None, null),
                int i => new SnapshotValue(hive, path, name, true, RegistryTypeKind.Dword, i.ToString()),
                byte[] bytes => new SnapshotValue(hive, path, name, true, RegistryTypeKind.Binary, Convert.ToBase64String(bytes)),
                string s => new SnapshotValue(hive, path, name, true, RegistryTypeKind.String, s),
                _ => new SnapshotValue(hive, path, name, true, RegistryTypeKind.String, raw.ToString()),
            };
        }
        catch
        {
            // 读不到就按"原本不存在"记 —— 还原时会删除该值，这与"读不到"等价
            return new SnapshotValue(hive, path, name, false, RegistryTypeKind.None, null);
        }
    }

    /// <summary>
    /// 还原单条记录：原本存在则写回原值，原本不存在则删除该值。
    /// </summary>
    /// <param name="entry">快照里的一条记录。</param>
    /// <returns>还原成功返回 <see langword="true"/>；无权限或值被策略接管时返回 <see langword="false"/>。</returns>
    private static bool RestoreOne(SnapshotValue entry)
    {
        try
        {
            IRegistryKey root = entry.Hive.Equals("HKEY_LOCAL_MACHINE", StringComparison.OrdinalIgnoreCase)
                ? WindowsRegistry.LocalMachine
                : WindowsRegistry.CurrentUser;

            if (!entry.Existed)
            {
                // 原本没有这个值 → 删除我们写进去的那个
                root.DeleteValue(entry.Path, entry.Name);
                return true;
            }

            return entry.Kind switch
            {
                RegistryTypeKind.Dword => root.SetValue(entry.Path, entry.Name, int.TryParse(entry.Value, out int i) ? i : 0),
                RegistryTypeKind.Binary => root.SetValue(entry.Path, entry.Name, Convert.FromBase64String(entry.Value ?? string.Empty)),
                RegistryTypeKind.String => root.SetValue(entry.Path, entry.Name, entry.Value ?? string.Empty),
                _ => true,
            };
        }
        catch (Exception ex)
        {
            AppLog.Debug($"[Optimize] 还原 {entry.Path}\\{entry.Name} 失败：{ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// 把根键对象名归一成快照里使用的 hive 名。
    /// </summary>
    /// <param name="root">根键对象。</param>
    /// <returns><c>HKEY_LOCAL_MACHINE</c> 或 <c>HKEY_CURRENT_USER</c>（无法判定时按后者）。</returns>
    private static string ResolveHiveName(IRegistryKey root)
    {
        string name = root.Name ?? string.Empty;
        if (name.Contains("HKEY_LOCAL_MACHINE", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("HKEY_LOCAL_MACHINE", StringComparison.OrdinalIgnoreCase))
        {
            return "HKEY_LOCAL_MACHINE";
        }

        return "HKEY_CURRENT_USER";
    }

    /// <summary>
    /// 读快照文件（调用方须持 <see cref="s_gate"/>）。
    /// </summary>
    /// <returns>快照内容；文件不存在或 JSON 损坏时返回空快照（时间戳为当前时刻）。</returns>
    private static SnapshotFile LoadUnsafe()
    {
        string path = SnapshotPath;
        if (!File.Exists(path))
        {
            return new SnapshotFile(DateTimeOffset.Now, []);
        }

        try
        {
            string json = File.ReadAllText(path);
            SnapshotFile? file = JsonSerializer.Deserialize<SnapshotFile>(json, s_json);
            return file ?? new SnapshotFile(DateTimeOffset.Now, []);
        }
        catch (Exception ex)
        {
            // 文件坏了就当没有（不能让坏文件阻断主流程），但要留痕
            AppLog.Debug($"[Optimize] 快照文件损坏，已忽略：{ex.Message}");
            return new SnapshotFile(DateTimeOffset.Now, []);
        }
    }

    /// <summary>
    /// 写快照文件（调用方须持 <see cref="s_gate"/>）：先写临时文件再原子替换。
    /// </summary>
    /// <param name="file">要落盘的完整快照内容。</param>
    private static void SaveUnsafe(SnapshotFile file)
    {
        string path = SnapshotPath;
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        // 先写临时文件再原子替换：中途崩溃不会留下半截 JSON
        string tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(file, s_json));
        File.Move(tmp, path, overwrite: true);
    }
}
