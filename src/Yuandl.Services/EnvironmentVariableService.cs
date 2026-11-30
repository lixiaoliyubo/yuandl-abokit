// 【模块】src/Yuandl.Services/EnvironmentVariableService.cs
// 【前端入口】经宿主桥接 NativeBridge.EnvVariable 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
using System.Collections;
using System.IO;
using Microsoft.Win32;

namespace Yuandl.Services;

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
    /// <summary>
    /// 一条环境变量（对前端可见）。
    /// </summary>
    public sealed class EnvEntry
    {
        /// <summary>
        /// 变量名（不区分大小写比较）。
        /// </summary>
        public string Name { get; init; } = "";
        /// <summary>
        /// 原始值（未展开 <c>%VAR%</c>）
        /// </summary>
        public string Value { get; init; } = "";
        /// <summary>
        /// 展开后的值（与 Value 不同时前端可对照显示）
        /// </summary>
        public string Expanded { get; init; } = "";
        /// <summary>
        /// 值类型：String / ExpandString
        /// </summary>
        public string Kind { get; init; } = "String";
        /// <summary>
        /// 出现在哪几层：process / user / machine
        /// </summary>
        public List<string> Scopes { get; init; } = [];
        /// <summary>
        /// 实际生效的那一层的值（按 进程 &gt; 用户 &gt; 系统）
        /// </summary>
        public string Effective { get; init; } = "";
        /// <summary>
        /// 生效层
        /// </summary>
        public string EffectiveScope { get; init; } = "";
    }

    /// <summary>
    /// PATH 里的一条。
    /// </summary>
    public sealed class PathEntry
    {
        /// <summary>
        /// PATH 中的序号（从 1 开始，对应界面行号）。
        /// </summary>
        public int Index { get; init; }
        /// <summary>
        /// 原始片段（可能是 %VAR% 形式）
        /// </summary>
        public string Raw { get; init; } = "";
        /// <summary>
        /// 展开后的绝对路径
        /// </summary>
        public string Expanded { get; init; } = "";
        /// <summary>
        /// 来源层
        /// </summary>
        public string Scope { get; init; } = "";
        /// <summary>
        /// 展开后的目录是否存在。
        /// </summary>
        public bool Exists { get; init; }
        /// <summary>
        /// 问题标签：empty / missing / duplicate / spaces / nonAscii / relative
        /// </summary>
        public List<string> Issues { get; init; } = [];
        /// <summary>
        /// 目录里的 .exe / .cmd / .bat 数量（存在时才有意义）
        /// </summary>
        public int ExecutableCount { get; init; }
    }

    /// <summary>
    /// 同名可执行文件冲突。
    /// </summary>
    public sealed class ExecutableConflict
    {
        /// <summary>
        /// 可执行文件名（含扩展名，如 <c>python.exe</c>）。
        /// </summary>
        public string Name { get; init; } = "";
        /// <summary>
        /// 命中的目录（按 PATH 顺序，第一条生效）
        /// </summary>
        public List<string> Directories { get; init; } = [];
    }

    /// <summary>
    /// 扫描 / 清理过程中的提示项（只给词条键 + 参数，文案由前端渲染）。
    /// </summary>
    /// <param name="MessageKey">提示词条键（如 <c>pages.envVars.warnings.pathDuplicated</c>）。</param>
    /// <param name="MessageParams">词条占位参数（键为占位名）；无需占位时为 <c>null</c>。</param>
    /// <returns>可序列化给前端渲染的提示项。</returns>
    public sealed record EnvNote(string MessageKey, Dictionary<string, string>? MessageParams = null);

    /// <summary>
    /// 完整结果。
    /// </summary>
    public sealed class EnvOutcome
    {
        /// <summary>
        /// 三层合并后的变量清单（按名字排序）。
        /// </summary>
        public List<EnvEntry> Variables { get; init; } = [];

        /// <summary>
        /// 进程 PATH 拆出的原始片段（未去空白、未展开）。
        /// </summary>
        public List<string> PathEntries { get; init; } = [];

        /// <summary>
        /// PATH 逐条体检结果，与 <see cref="PathEntries"/> 一一对应。
        /// </summary>
        public List<PathEntry> PathDetails { get; init; } = [];

        /// <summary>
        /// 同名可执行文件落在多个 PATH 目录的冲突，按目录数降序，最多 200 条。
        /// </summary>
        public List<ExecutableConflict> Conflicts { get; init; } = [];

        /// <summary>
        /// 进程层变量个数。
        /// </summary>
        public int ProcessCount { get; init; }

        /// <summary>
        /// 用户层变量个数。
        /// </summary>
        public int UserCount { get; init; }

        /// <summary>
        /// 系统层变量个数。
        /// </summary>
        public int MachineCount { get; init; }

        /// <summary>
        /// 仅在多层出现且值不同的变量名
        /// </summary>
        public List<string> Shadowed { get; init; } = [];

        /// <summary>
        /// 扫描过程中产生的提示项（缺层、读失败、PATH 重复等）。
        /// </summary>
        public List<EnvNote> Warnings { get; init; } = [];

        /// <summary>
        /// 整次扫描耗时（毫秒）。
        /// </summary>
        public long ElapsedMs { get; init; }
    }

    // 注册表里环境变量的位置（不要用 Environment.SpecialFolder，它给的是目录）
    /// <summary>
    /// 用户层环境变量所在的 <c>HKCU</c> 子键。
    /// </summary>
    private const string UserEnvKey = @"Environment";

    /// <summary>
    /// 系统层环境变量所在的 <c>HKLM</c> 子键。
    /// </summary>
    private const string MachineEnvKey = @"SYSTEM\CurrentControlSet\Control\Session Manager\Environment";

    /// <summary>
    /// 在线程池上执行完整采集（注册表 + 目录枚举，避免阻塞 UI 线程）。
    /// </summary>
    /// <returns>三层变量、PATH 体检与冲突清单。</returns>
    public Task<EnvOutcome> CollectAsync()
    {
        return Task.Run(Collect);
    }

    /// <summary>
    /// 同步采集三层环境变量并做 PATH 体检。
    /// </summary>
    /// <returns>合并后的采集结果；单层读失败只记 warning，不中断整体。</returns>
    private static EnvOutcome Collect()
    {
        long startedAt = Environment.TickCount64;
        var warnings = new List<EnvNote>();

        var processRaw = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (DictionaryEntry item in Environment.GetEnvironmentVariables())
        {
            string name = (string)item.Key;
            processRaw[name] = item.Value?.ToString() ?? "";
        }

        var userRaw = ReadRegistryScope(Registry.CurrentUser, UserEnvKey, warnings, isUser: true);
        var machineRaw = ReadRegistryScope(Registry.LocalMachine, MachineEnvKey, warnings, isUser: false);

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
                warnings.Add(new EnvNote(
                    "pages.envVars.warnings.pathDuplicated",
                    new Dictionary<string, string>
                    {
                        ["index"] = index.ToString(),
                        ["firstIndex"] = firstIndex.ToString(),
                        ["path"] = expanded,
                    }));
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
    /// <param name="root">注册表根键（<c>HKCU</c> 或 <c>HKLM</c>）。</param>
    /// <param name="subKey">相对根键的子键路径。</param>
    /// <param name="warnings">收集缺键 / 读失败提示，调用方负责展示。</param>
    /// <param name="isUser"><c>true</c> 表示用户层，仅影响提示词条键的选择。</param>
    /// <returns>变量名 → (原始值, <c>String</c> 或 <c>ExpandString</c>) 的字典，不区分大小写。</returns>
    private static Dictionary<string, (string Value, string Kind)> ReadRegistryScope(
        RegistryKey root,
        string subKey,
        List<EnvNote> warnings,
        bool isUser)
    {
        // 词条键按层固定写死（不用字符串拼接，便于静态校验）
        string missingKey = isUser
            ? "pages.envVars.warnings.userScopeMissing"
            : "pages.envVars.warnings.machineScopeMissing";
        string readFailedKey = isUser
            ? "pages.envVars.warnings.userScopeReadFailed"
            : "pages.envVars.warnings.machineScopeReadFailed";
        var result = new Dictionary<string, (string Value, string Kind)>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using RegistryKey? key = root.OpenSubKey(subKey, writable: false);
            if (key is null)
            {
                warnings.Add(new EnvNote(missingKey));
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
            warnings.Add(new EnvNote(
                readFailedKey,
                new Dictionary<string, string> { ["reason"] = ex.Message }));
        }
        return result;
    }

    /// <summary>
    /// 展开 <c>%VAR%</c>；展开失败时返回原值。
    /// </summary>
    /// <param name="value">可能含 <c>%VAR%</c> 的原始字符串。</param>
    /// <returns>展开后的字符串；不含 <c>%</c> 或展开抛异常时原样返回。</returns>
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

    // ────────────────────────────────────────────────────────────────────
    // 写入（用户/系统层）。进程层是本会话继承来的快照，改它没有意义，一律拒绝。
    // Environment.SetEnvironmentVariable(User/Machine) 会自己广播 WM_SETTINGCHANGE，
    // 新开的进程立即拿到新值（已在运行的进程不受影响，这是 Windows 的机制）。
    // ────────────────────────────────────────────────────────────────────

    /// <summary>
    /// 写入结果（条数供 UI 提示）。
    /// </summary>
    public sealed class WriteResult
    {
        /// <summary>
        /// 写入的层：<c>user</c> 或 <c>machine</c>。
        /// </summary>
        public string Scope { get; init; } = "";

        /// <summary>
        /// 变量名。
        /// </summary>
        public string Name { get; init; } = "";

        /// <summary>
        /// 实际动作：<c>set</c> / <c>delete</c> / <c>clean</c>。
        /// </summary>
        public string Action { get; init; } = "";
        /// <summary>
        /// 清理动作的附加说明（删除了哪些条目）。
        /// </summary>
        public List<EnvNote> Notes { get; init; } = [];
    }

    /// <summary>
    /// 把层名映射成 <see cref="EnvironmentVariableTarget"/>；进程层只读，直接抛错。
    /// </summary>
    /// <param name="scope">层名：<c>user</c> 或 <c>machine</c>（不区分大小写）。</param>
    /// <returns>对应的写入目标。</returns>
    private static EnvironmentVariableTarget TargetOf(string scope)
    {
        if (scope.Equals("machine", StringComparison.OrdinalIgnoreCase))
        {
            return EnvironmentVariableTarget.Machine;
        }
        if (scope.Equals("user", StringComparison.OrdinalIgnoreCase))
        {
            return EnvironmentVariableTarget.User;
        }
        throw new HostMessageException("pages.envVars.errors.processScopeReadOnly");
    }

    /// <summary>
    /// 写入一个用户/系统层变量（value 为空串 = 删除）。
    /// </summary>
    /// <param name="scope">层名：<c>user</c> 或 <c>machine</c>。</param>
    /// <param name="name">变量名（不能为空白）。</param>
    /// <param name="value">新值；空串表示删除该变量。</param>
    /// <returns>写入结果（含实际动作 <c>set</c> / <c>delete</c>）。</returns>
    public Task<WriteResult> SetValueAsync(string scope, string name, string value)
    {
        return Task.Run(() =>
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                throw new HostMessageException("pages.envVars.errors.nameRequired");
            }
            EnvironmentVariableTarget target = TargetOf(scope);
            try
            {
                Environment.SetEnvironmentVariable(name, value, target);
            }
            catch (Exception ex) when (target == EnvironmentVariableTarget.Machine)
            {
                throw new HostMessageException(
                    "pages.envVars.errors.writeSystemFailed",
                    new Dictionary<string, string> { ["detail"] = ex.Message },
                    ex.Message,
                    ex);
            }
            return new WriteResult
            {
                Scope = target == EnvironmentVariableTarget.Machine ? "machine" : "user",
                Name = name,
                Action = value.Length == 0 ? "delete" : "set",
            };
        });
    }

    /// <summary>
    /// 删除一个用户/系统层变量。
    /// </summary>
    /// <param name="scope">层名：<c>user</c> 或 <c>machine</c>。</param>
    /// <param name="name">要删除的变量名。</param>
    /// <returns>删除结果（动作固定为 <c>delete</c>）；变量本不存在也算成功。</returns>
    public Task<WriteResult> DeleteValueAsync(string scope, string name)
    {
        return SetValueAsync(scope, name, "");
    }

    /// <summary>
    /// 读取用户层 PATH 的原始值（未展开 %VAR%，直接来自注册表），不存在返回空串。
    /// </summary>
    /// <returns>注册表中的原始 PATH 文本；无该值时为空串。</returns>
    public Task<string> GetUserRawPathAsync()
    {
        return Task.Run(() =>
            Registry.GetValue(@"HKEY_CURRENT_USER\Environment", "Path", string.Empty)?.ToString() ?? "");
    }

    /// <summary>
    /// 整体写回用户层 PATH（注册表直写，固定 <c>REG_EXPAND_SZ</c>，保留 %VAR% 引用）。
    /// 比 <see cref="SetValueAsync"/> 更适合 PATH：.NET 的 SetEnvironmentVariable
    /// 对含 % 的值写回 REG_SZ 还是 EXPAND_SZ 依赖运行时版本，这里显式保证类型不变。
    /// </summary>
    /// <param name="raw">完整的 PATH 文本（分号分隔，可含未展开的 <c>%VAR%</c>）。</param>
    /// <returns>写入结果（层固定 <c>user</c>、名固定 <c>Path</c>）。</returns>
    public Task<WriteResult> SetUserPathRawAsync(string raw)
    {
        return Task.Run(() =>
        {
            try
            {
                Registry.SetValue(@"HKEY_CURRENT_USER\Environment", "Path", raw, RegistryValueKind.ExpandString);
            }
            catch (Exception ex)
            {
                throw new HostMessageException(
                    "pages.envVars.errors.writeUserPathFailed",
                    new Dictionary<string, string> { ["detail"] = ex.Message },
                    ex.Message,
                    ex);
            }
            return new WriteResult { Scope = "user", Name = "Path", Action = "set", Notes = [] };
        });
    }

    /// <summary>
    /// 一键清理用户层 PATH：删除「目录不存在 / 空条目 / 重复」三类问题条目。
    /// 只动用户层（系统层动错影响整机，留给系统设置面板）；含空格、非 ASCII 等
    /// 「提示级」问题不删 —— 它们不一定真的坏。
    /// </summary>
    /// <returns>清理结果：<c>Notes</c> 列出删掉的条目，无变化时不写注册表。</returns>
    public Task<WriteResult> CleanUserPathAsync()
    {
        return Task.Run(() =>
        {
            string raw = Registry.GetValue(
                @"HKEY_CURRENT_USER\Environment", "Path", string.Empty)?.ToString() ?? "";
            var parts = raw.Split(';', StringSplitOptions.None);

            var kept = new List<string>();
            var notes = new List<EnvNote>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (string part in parts)
            {
                string trimmed = part.Trim();
                if (trimmed.Length == 0)
                {
                    if (part.Length > 0 || parts.Length > 1)
                    {
                        notes.Add(new EnvNote("pages.envVars.notes.emptyEntryRemoved"));
                    }
                    continue;
                }

                string expanded = SafeExpand(trimmed).Trim('"');
                if (!Directory.Exists(expanded))
                {
                    notes.Add(new EnvNote(
                        "pages.envVars.notes.missingDirRemoved",
                        new Dictionary<string, string> { ["path"] = expanded }));
                    continue;
                }
                if (!seen.Add(expanded))
                {
                    notes.Add(new EnvNote(
                        "pages.envVars.notes.duplicateRemoved",
                        new Dictionary<string, string> { ["path"] = expanded }));
                    continue;
                }

                kept.Add(part);
            }

            string merged = string.Join(';', kept);
            if (merged != raw)
            {
                try
                {
                    Registry.SetValue(
                        @"HKEY_CURRENT_USER\Environment", "Path", merged, RegistryValueKind.ExpandString);
                }
                catch (Exception ex)
                {
                    throw new HostMessageException(
                    "pages.envVars.errors.writeUserPathFailed",
                    new Dictionary<string, string> { ["detail"] = ex.Message },
                    ex.Message,
                    ex);
                }
            }

            return new WriteResult { Scope = "user", Name = "Path", Action = "clean", Notes = notes };
        });
    }
}
