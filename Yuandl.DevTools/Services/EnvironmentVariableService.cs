using System.Collections;
using System.IO;
using Microsoft.Win32;

namespace Yuandl.DevTools.Services;

/// <summary>
/// 环境变量可视化服务 —— 把进程 / 用户 / 系统三层环境变量摊平，并做 PATH 体检。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么三层分开列</b>：同一个变量名在这三层里可以同时存在且值不同，
/// 生效优先级是 <b>进程 &gt; 用户 &gt; 系统</b>。开发机上最典型的故障就是
/// "系统里改了 PATH，打开终端却没变"（因为进程继承的是父进程的旧值），
/// 只给一份扁平列表永远看不出这件事。
/// </para>
/// <para>
/// <b>为什么用注册表而不是 <see cref="Environment.GetEnvironmentVariables(EnvironmentVariableTarget)"/></b>：
/// 后者取用户/系统级时会**展开** <c>REG_EXPAND_SZ</c>（把 <c>%USERPROFILE%</c> 变成字面路径），
/// 于是界面上看不出这个值原本是引用了别的变量 —— 而"PATH 里写了 <c>%JAVA_HOME%\bin</c>
/// 但 JAVA_HOME 不存在"恰恰是最常见的坑。直接读注册表能看到原始未展开值。
/// </para>
/// <para>
/// <b>PATH 体检</b>：拆成条目后逐条判断「目录是否存在」「是否重复」「是否含空格但没引号」
/// 「是否为空条目」，并找出同名可执行文件落在多个目录里的冲突。
/// </para>
/// </remarks>
public sealed class EnvironmentVariableService
{
    /// <summary>一条环境变量（对前端可见）。</summary>
    public sealed class EnvEntry
    {
        public string Name { get; init; } = "";
        /// <summary>原始值（未展开 <c>%VAR%</c>）</summary>
        public string Value { get; init; } = "";
        /// <summary>展开后的值（与 Value 不同时前端可对照显示）</summary>
        public string Expanded { get; init; } = "";
        /// <summary>值类型：String / ExpandString</summary>
        public string Kind { get; init; } = "String";
        /// <summary>出现在哪几层：process / user / machine</summary>
        public List<string> Scopes { get; init; } = [];
        /// <summary>实际生效的那一层的值（按 进程 &gt; 用户 &gt; 系统）</summary>
        public string Effective { get; init; } = "";
        /// <summary>生效层</summary>
        public string EffectiveScope { get; init; } = "";
    }

    /// <summary>PATH 里的一条。</summary>
    public sealed class PathEntry
    {
        public int Index { get; init; }
        /// <summary>原始片段（可能是 %VAR% 形式）</summary>
        public string Raw { get; init; } = "";
        /// <summary>展开后的绝对路径</summary>
        public string Expanded { get; init; } = "";
        /// <summary>来源层</summary>
        public string Scope { get; init; } = "";
        public bool Exists { get; init; }
        /// <summary>问题标签：empty / missing / duplicate / spaces / nonAscii / relative</summary>
        public List<string> Issues { get; init; } = [];
        /// <summary>目录里的 .exe / .cmd / .bat 数量（存在时才有意义）</summary>
        public int ExecutableCount { get; init; }
    }

    /// <summary>同名可执行文件冲突。</summary>
    public sealed class ExecutableConflict
    {
        public string Name { get; init; } = "";
        /// <summary>命中的目录（按 PATH 顺序，第一条生效）</summary>
        public List<string> Directories { get; init; } = [];
    }

    /// <summary>完整结果。</summary>
    public sealed class EnvOutcome
    {
        public List<EnvEntry> Variables { get; init; } = [];
        public List<string> PathEntries { get; init; } = [];
        public List<PathEntry> PathDetails { get; init; } = [];
        public List<ExecutableConflict> Conflicts { get; init; } = [];
        public int ProcessCount { get; init; }
        public int UserCount { get; init; }
        public int MachineCount { get; init; }
        /// <summary>仅在多层出现且值不同的变量名</summary>
        public List<string> Shadowed { get; init; } = [];
        public List<string> Warnings { get; init; } = [];
        public long ElapsedMs { get; init; }
    }

    // 注册表里环境变量的位置（不要用 Environment.SpecialFolder，它给的是目录）
    private const string UserEnvKey = @"Environment";
    private const string MachineEnvKey = @"SYSTEM\CurrentControlSet\Control\Session Manager\Environment";

    public Task<EnvOutcome> CollectAsync()
    {
        return Task.Run(Collect);
    }

    private static EnvOutcome Collect()
    {
        long startedAt = Environment.TickCount64;
        var warnings = new List<string>();

        var processRaw = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (DictionaryEntry item in Environment.GetEnvironmentVariables())
        {
            string name = (string)item.Key;
            processRaw[name] = item.Value?.ToString() ?? "";
        }

        var userRaw = ReadRegistryScope(Registry.CurrentUser, UserEnvKey, warnings, "用户");
        var machineRaw = ReadRegistryScope(Registry.LocalMachine, MachineEnvKey, warnings, "系统");

        // 合并所有出现过的变量名
        var names = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string name in processRaw.Keys) names.Add(name);
        foreach (string name in userRaw.Keys) names.Add(name);
        foreach (string name in machineRaw.Keys) names.Add(name);

        var variables = new List<EnvEntry>();
        var shadowed = new List<string>();

        foreach (string name in names)
        {
            var scopes = new List<string>();
            processRaw.TryGetValue(name, out string? processValue);
            bool hasUser = userRaw.TryGetValue(name, out (string Value, string Kind) userValue);
            bool hasMachine = machineRaw.TryGetValue(name, out (string Value, string Kind) machineValue);

            if (processValue is not null) scopes.Add("process");
            if (hasUser) scopes.Add("user");
            if (hasMachine) scopes.Add("machine");

            // 生效值：进程 > 用户 > 系统
            string effective;
            string effectiveScope;
            string kind = "String";
            if (processValue is not null)
            {
                effective = processValue;
                effectiveScope = "process";
            }
            else if (hasUser)
            {
                effective = userValue.Value;
                effectiveScope = "user";
                kind = userValue.Kind;
            }
            else
            {
                effective = machineValue.Value;
                effectiveScope = "machine";
                kind = machineValue.Kind;
            }

            // 多层都有但值不同 → 记录为"被覆盖"
            var distinct = new List<string>();
            if (processValue is not null) distinct.Add(processValue);
            if (hasUser && !distinct.Contains(userValue.Value, StringComparer.OrdinalIgnoreCase)) distinct.Add(userValue.Value);
            if (hasMachine && !distinct.Contains(machineValue.Value, StringComparer.OrdinalIgnoreCase)) distinct.Add(machineValue.Value);
            if (distinct.Count > 1)
            {
                shadowed.Add(name);
            }

            string expanded = SafeExpand(effective);
            variables.Add(new EnvEntry
            {
                Name = name,
                Value = effective,
                Expanded = expanded,
                Kind = kind,
                Scopes = scopes,
                Effective = expanded,
                EffectiveScope = effectiveScope,
            });
        }

        // ── PATH 体检 ──────────────────────────────────────────────────
        var pathDetails = new List<PathEntry>();
        var pathRawList = new List<string>();
        var seen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        int index = 0;

        // 进程级 PATH 已经是"用户 + 系统"合并后的结果，体检用它最贴近真实行为
        string pathValue = Environment.GetEnvironmentVariable("Path") ?? "";
        pathRawList.AddRange(pathValue.Split(';', StringSplitOptions.None));

        foreach (string raw in pathRawList)
        {
            index++;
            string trimmed = raw.Trim();
            var issues = new List<string>();

            if (trimmed.Length == 0)
            {
                issues.Add("empty");
                pathDetails.Add(new PathEntry { Index = index, Raw = raw, Scope = "process", Issues = issues });
                continue;
            }

            string expanded = SafeExpand(trimmed).Trim('"');
            bool exists = false;
            int exeCount = 0;
            try
            {
                exists = Directory.Exists(expanded);
                if (exists)
                {
                    // 只数一层，不递归（PATH 目录通常不深，递归会慢）
                    exeCount = Directory.EnumerateFiles(expanded)
                        .Count(static f =>
                        {
                            string ext = System.IO.Path.GetExtension(f);
                            return ext.Equals(".exe", StringComparison.OrdinalIgnoreCase)
                                || ext.Equals(".cmd", StringComparison.OrdinalIgnoreCase)
                                || ext.Equals(".bat", StringComparison.OrdinalIgnoreCase);
                        });
                }
            }
            catch
            {
                exists = false;
            }

            if (!exists)
            {
                issues.Add("missing");
            }
            if (seen.TryGetValue(expanded, out int firstIndex))
            {
                issues.Add("duplicate");
                warnings.Add($"PATH 第 {index} 项与第 {firstIndex} 项重复：{expanded}");
            }
            else
            {
                seen[expanded] = index;
            }
            if (trimmed.Contains(' ') && !trimmed.StartsWith('"'))
            {
                issues.Add("spaces");
            }
            if (trimmed.Any(static c => c > 127))
            {
                issues.Add("nonAscii");
            }
            if (trimmed.StartsWith('.'))
            {
                issues.Add("relative");
            }

            pathDetails.Add(new PathEntry
            {
                Index = index,
                Raw = raw,
                Expanded = expanded,
                Scope = "process",
                Exists = exists,
                Issues = issues,
                ExecutableCount = exeCount,
            });
        }

        // ── 同名可执行文件冲突 ──────────────────────────────────────────
        var exeMap = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (PathEntry entry in pathDetails)
        {
            if (!entry.Exists)
            {
                continue;
            }
            try
            {
                foreach (string file in Directory.EnumerateFiles(entry.Expanded))
                {
                    string ext = System.IO.Path.GetExtension(file);
                    if (!ext.Equals(".exe", StringComparison.OrdinalIgnoreCase)
                        && !ext.Equals(".cmd", StringComparison.OrdinalIgnoreCase)
                        && !ext.Equals(".bat", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    string name = System.IO.Path.GetFileName(file);
                    if (!exeMap.TryGetValue(name, out List<string>? dirs))
                    {
                        dirs = [];
                        exeMap[name] = dirs;
                    }
                    if (!dirs.Contains(entry.Expanded, StringComparer.OrdinalIgnoreCase))
                    {
                        dirs.Add(entry.Expanded);
                    }
                }
            }
            catch
            {
                // 单个目录读不了不影响整体
            }
        }

        var conflicts = exeMap
            .Where(static pair => pair.Value.Count > 1)
            .OrderByDescending(static pair => pair.Value.Count)
            .ThenBy(static pair => pair.Key, StringComparer.OrdinalIgnoreCase)
            .Take(200)
            .Select(static pair => new ExecutableConflict { Name = pair.Key, Directories = pair.Value })
            .ToList();

        return new EnvOutcome
        {
            Variables = variables,
            PathDetails = pathDetails,
            PathEntries = [.. pathRawList],
            Conflicts = conflicts,
            ProcessCount = processRaw.Count,
            UserCount = userRaw.Count,
            MachineCount = machineRaw.Count,
            Shadowed = shadowed,
            Warnings = warnings,
            ElapsedMs = Environment.TickCount64 - startedAt,
        };
    }

    /// <summary>
    /// 读一层注册表环境变量，保留原始的未展开值。
    /// </summary>
    /// <remarks>
    /// <c>DoNotExpandEnvironmentNames</c> 是关键：不加它，<c>GetValue</c> 会自动把
    /// <c>REG_EXPAND_SZ</c> 展开，界面上就看不到 <c>%JAVA_HOME%</c> 这种引用了。
    /// 注意寄存器选项要在<b>取值时</b>传（<see cref="RegistryValueOptions"/>），
    /// <c>OpenSubKey</c> 的 <c>RegistryOptions</c> 只有 <c>None</c> / <c>Volatile</c>。
    /// 同时从 <c>RegistryValueKind</c> 判断该值是普通字符串还是可展开字符串。
    /// </remarks>
    private static Dictionary<string, (string Value, string Kind)> ReadRegistryScope(
        RegistryKey root,
        string subKey,
        List<string> warnings,
        string scopeName)
    {
        var result = new Dictionary<string, (string Value, string Kind)>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using RegistryKey? key = root.OpenSubKey(subKey, writable: false);
            if (key is null)
            {
                warnings.Add($"读不到{scopeName}环境变量（注册表键不存在）");
                return result;
            }

            foreach (string name in key.GetValueNames())
            {
                if (string.IsNullOrEmpty(name))
                {
                    continue;
                }
                try
                {
                    object? value = key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                    RegistryValueKind kind = key.GetValueKind(name);
                    result[name] = (
                        value?.ToString() ?? "",
                        kind == RegistryValueKind.ExpandString ? "ExpandString" : "String"
                    );
                }
                catch
                {
                    // 单个值读不了就跳过
                }
            }
        }
        catch (Exception ex)
        {
            warnings.Add($"读取{scopeName}环境变量失败：{ex.Message}");
        }
        return result;
    }

    /// <summary>展开 <c>%VAR%</c>；展开失败时返回原值。</summary>
    private static string SafeExpand(string value)
    {
        if (string.IsNullOrEmpty(value) || !value.Contains('%'))
        {
            return value;
        }
        try
        {
            return Environment.ExpandEnvironmentVariables(value);
        }
        catch
        {
            return value;
        }
    }
}
