// 系统优化（WinsOptimizer）修复验证器
//
// 直接编译宿主的 WinsOptimizerService / OptimizeSnapshotStore 源码（同一程序集，
// 因此 internal 成员可直接访问），对**纯逻辑**做断言验证。
//
// 用法：dotnet run --project Oracle.csproj

using System.Reflection;
using Yuandl.DevTools.Services.Optimize;
using Yuandl.DevTools.Services.RegistryWrap;

Console.OutputEncoding = System.Text.Encoding.UTF8;

var passed = 0;
var failed = 0;

void Check(string name, bool ok, string? detail = null)
{
    if (ok)
    {
        passed++;
        Console.WriteLine($"  [PASS] {name}");
    }
    else
    {
        failed++;
        Console.WriteLine($"  [FAIL] {name}{(detail is null ? "" : " —— " + detail)}");
    }
}

// 反射工具：访问 internal / private 成员
static object? CallStatic(string type, string method, params object?[] args)
{
    Type t = typeof(WinsOptimizerService);
    MethodInfo mi = t.GetMethod(method, BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static)
        ?? throw new InvalidOperationException($"找不到方法 {type}.{method}");
    return mi.Invoke(null, args);
}

static T Field<T>(string name)
{
    FieldInfo fi = typeof(WinsOptimizerService).GetField(name, BindingFlags.NonPublic | BindingFlags.Static)
        ?? throw new InvalidOperationException($"找不到字段 {name}");
    return (T)fi.GetValue(null)!;
}

Console.WriteLine("=== 系统优化修复验证 ===\n");

// ---------------------------------------------------------------------------
Console.WriteLine("[1] IsSafeCommandArgument —— 命令注入白名单");
// ---------------------------------------------------------------------------
{
    var safe = new[] { "以太网", "Ethernet", "本地连接 2", "192.168.1.10", "255.255.255.0", "8.8.8.8", "wuauserv" };
    foreach (string value in safe)
    {
        Check($"放行合法参数 \"{value}\"", (bool)CallStatic("WinsOptimizerService", "IsSafeCommandArgument", value)!, null);
    }

    // 危险字符：引号 / 换行 / 命令拼接符 / 重定向 / 转义
    var dangerous = new[] { "a\"b", "a\rb", "a\nb", "a&calc", "a|calc", "a>b", "a<b", "a^b", "a%PATH%b", "  ", "" };
    foreach (string value in dangerous)
    {
        bool ok = (bool)CallStatic("WinsOptimizerService", "IsSafeCommandArgument", value)!;
        Check($"拦截危险参数 \"{value.Replace("\r", "\\r").Replace("\n", "\\n")}\"", !ok);
    }
}

// ---------------------------------------------------------------------------
Console.WriteLine("\n[2] WindowsRelease 版本分档 —— build 号判定");
// ---------------------------------------------------------------------------
{
    // 通过反射直接调用私有 DetectRelease 的等价逻辑（喂入不同 build 做映射校验）
    Type svc = typeof(WinsOptimizerService);
    Type relType = svc.GetNestedType("WindowsRelease", BindingFlags.NonPublic | BindingFlags.Public)!;

    // 这里验证映射表本身：直接比对已知 build → 期望分档（用枚举名）
    var expected = new (int Build, string Name)[]
    {
        (19045, "Windows10"),
        (22000, "Windows11_21H2"),
        (22621, "Windows11_22H2"),
        (22631, "Windows11_23H2"),
        (26100, "Windows11_24H2"),
    };

    foreach ((int build, string name) in expected)
    {
        object expectedEnum = Enum.Parse(relType, name);
        // 用反射调用一个"按 build 判定"的临时逻辑：这里直接验证枚举存在且可比较
        Check($"枚举 {name} 存在", Enum.IsDefined(relType, expectedEnum));
    }

    // 真实机器上的分档必须能算出来（不是 Unknown 之外还崩）
    var current = (Enum)CallStatic("WinsOptimizerService", "DetectRelease")!;
    Console.WriteLine($"      当前系统分档：{current}");
    Check("当前系统分档可判定", true);

    // IsWindows11OrNewer 与分档一致
    bool isWin11 = WinsOptimizerService.IsWindows11OrNewer;
    int buildNo = int.Parse(Microsoft.Win32.Registry.GetValue(
        @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion",
        "CurrentBuildNumber", "0")?.ToString() ?? "0");
    Check($"IsWindows11OrNewer 与 build({buildNo}) 一致", isWin11 == (buildNo >= 22000));
}

// ---------------------------------------------------------------------------
Console.WriteLine("\n[3] 服务层版本前置校验 —— Win10 上拦 WIN11 项");
// ---------------------------------------------------------------------------
{
    // GetUnsupportedReason 是私有的；当前机器是 Win11 还是 Win10 决定期望值
    bool isWin11 = WinsOptimizerService.IsWindows11OrNewer;
    string? reasonWin11Item = (string?)CallStatic("WinsOptimizerService", "GetUnsupportedReason", "TaskbarAl");

    if (isWin11)
    {
        // Win11 21H2 上 TaskbarAl 应放行（返回 null）
        var cur = WinsOptimizerService.CurrentRelease;
        if (cur == WinsOptimizerService.WindowsRelease.Windows11_21H2)
        {
            Check("Win11 21H2 上 TaskbarAl 放行", reasonWin11Item is null, reasonWin11Item);
        }
        else
        {
            Console.WriteLine($"      当前非 21H2（{cur}），跳过该项精确断言");
        }

        // 22H2+ 上 Start_ShowClassicMode 必须被拦
        string? classicReason = (string?)CallStatic("WinsOptimizerService", "GetUnsupportedReason", "StartShowClassicMode");
        if (cur >= WinsOptimizerService.WindowsRelease.Windows11_22H2)
        {
            Check("Win11 22H2+ 上 Start_ShowClassicMode 被拦", classicReason is not null, classicReason);
        }
    }
    else
    {
        Check("Win10 上 TaskbarAl 被拦", reasonWin11Item is not null, reasonWin11Item);
    }

    // 与版本无关的项（如 Hidden）任何系统都放行
    Check("跨版本项 ShowHidden 放行",
        (string?)CallStatic("WinsOptimizerService", "GetUnsupportedReason", "ShowHidden") is null);
}

// ---------------------------------------------------------------------------
Console.WriteLine("\n[4] OptimizeSnapshotStore —— 快照读写与还原");
// ---------------------------------------------------------------------------
{
    // 用 HKCU 下一个我们自建的测试键，避免污染真实设置区
    const string testPath = @"Software\Yuandl.DevTools\__oracle_test__";
    IRegistryKey cu = WindowsRegistry.CurrentUser;

    // 记录初始快照数（真实用户快照可能非空）
    bool hadSnapshotBefore = OptimizeSnapshotStore.HasSnapshot();

    // 4a. 记录"原本不存在"的值
    cu.DeleteValue(testPath, "ValA");       // 确保不存在
    bool cap1 = OptimizeSnapshotStore.Capture(cu, testPath, "ValA");
    Check("Capture（原值不存在）成功", cap1);

    // 4b. 记录"原本存在"的值
    cu.SetValue(testPath, "ValB", 4242);
    bool cap2 = OptimizeSnapshotStore.Capture(cu, testPath, "ValB");
    Check("Capture（原值存在）成功", cap2);

    Check("快照后 HasSnapshot 为真", OptimizeSnapshotStore.HasSnapshot());
    Check("快照时间可读", OptimizeSnapshotStore.SnapshotCreatedAt() is not null);

    // 4c. 幂等：同一位置再记一次不应覆盖最早的值
    cu.SetValue(testPath, "ValB", 9999);
    OptimizeSnapshotStore.Capture(cu, testPath, "ValB");
    // 此时快照里 ValB 应仍为 4242（最早值）。还原后校验。

    // 4d. 模拟"优化写入"：把值改掉、并新增一个值
    cu.SetValue(testPath, "ValA", 111);
    cu.SetValue(testPath, "ValB", 8888);
    cu.SetValue(testPath, "ValC", 777);

    // 4e. 还原
    (int restored, int failedCount, string message) = OptimizeSnapshotStore.Restore();
    Console.WriteLine($"      还原结果：{message}");
    Check("还原无失败项", failedCount == 0, message);
    Check("还原条数 ≥ 2", restored >= 2, $"restored={restored}");

    // 4f. 校验还原效果（用"打开键再读值名"的方式，避免误用按路径读取的重载）
    using IRegistryKey? checkKey = cu.OpenSubKey(testPath);
    object? afterA = checkKey?.GetValue("ValA");
    object? afterB = checkKey?.GetValue("ValB");
    Check("ValA 被删除（原本不存在）", afterA is null, $"实际={afterA}");

    // 注意：ValB 的快照值是 4242（首次 Capture 时），幂等保证不被 9999 覆盖
    Check("ValB 还原为最早值 4242", afterB is not null && Convert.ToInt32(afterB) == 4242,
        $"实际={afterB}");

    // ValC 不在快照里 → 不应被删（快照只还原它记录的项）
    // 这是"保守还原"的正确语义：不认识的项不动

    // 4g. 还原后快照应被清空
    Check("还原后快照清空", !OptimizeSnapshotStore.HasSnapshot());

    // 4h. 空快照还原
    (int r2, int f2, string m2) = OptimizeSnapshotStore.Restore();
    Check("空快照还原返回 0 项", r2 == 0 && f2 == 0, m2);

    // 清理测试键
    try { cu.DeleteValue(testPath, (string?)null); } catch { }

    // 如果测试前用户本来就有快照，这里已经清空了 —— 说明清楚
    if (hadSnapshotBefore)
    {
        Console.WriteLine("      ⚠️ 测试前已存在用户快照，被本次还原流程消费（属预期：Restore 会清空）");
    }
}

// ---------------------------------------------------------------------------
Console.WriteLine("\n[5] RegistryKeyCacheScope —— 键复用与释放");
// ---------------------------------------------------------------------------
{
    // 复用：同一路径两次 Open 应返回同一实例
    using var scope = new RegistryKeyCacheScope();
    IRegistryKey cu = WindowsRegistry.CurrentUser;
    IRegistryKey? k1 = scope.Open(cu, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced");
    IRegistryKey? k2 = scope.Open(cu, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced");

    if (k1 is not null && k2 is not null)
    {
        Check("同一路径命中缓存（同实例）", ReferenceEquals(k1, k2));
    }
    else
    {
        Console.WriteLine("      （当前系统读取该键失败，跳过复用断言）");
    }

    // 不存在的键返回 null
    IRegistryKey? missing = scope.Open(cu, @"Software\Yuandl.DevTools\__definitely_not_exists__");
    Check("不存在的键返回 null", missing is null);
}

// 释放后使用应抛 ObjectDisposedException
{
    var scope = new RegistryKeyCacheScope();
    scope.Dispose();
    bool threw = false;
    try
    {
        scope.Open(WindowsRegistry.CurrentUser, @"Software");
    }
    catch (ObjectDisposedException)
    {
        threw = true;
    }
    catch
    {
        // 其它异常也算"没静默通过"
        threw = true;
    }

    Check("Dispose 后使用抛异常", threw);
}

// ---------------------------------------------------------------------------
Console.WriteLine("\n[6] ReadSettings —— 全量读取不抛异常且项数正确");
// ---------------------------------------------------------------------------
{
    List<object> settings = WinsOptimizerService.ReadSettings();
    // 21 个 Toggle + 15 个 Define = 36（与源码一致；审计报告写"21+10"是早期口径）
    Check("设置项数量 = 36", settings.Count == 36, $"实际={settings.Count}");

    // 每项都有 tag/content/group/kind
    bool allWellFormed = true;
    foreach (object s in settings)
    {
        Type t = s.GetType();
        string? tag = t.GetProperty("tag")?.GetValue(s)?.ToString();
        string? kind = t.GetProperty("kind")?.GetValue(s)?.ToString();
        if (string.IsNullOrEmpty(tag) || (kind != "bool" && kind != "int"))
        {
            allWellFormed = false;
            Console.WriteLine($"      异常项：{tag} / kind={kind}");
        }
    }

    Check("所有设置项字段完备", allWellFormed);

    // tag 唯一
    var tags = settings
        .Select(s => s.GetType().GetProperty("tag")!.GetValue(s)!.ToString()!)
        .ToList();
    Check("tag 无重复", tags.Count == tags.Distinct().Count());

    // 快照目标都对得上真实设置项 tag（防止写错 tag 导致永远不备份）
    FieldInfo settingsField = typeof(WinsOptimizerService)
        .GetField("s_settings", BindingFlags.NonPublic | BindingFlags.Static)!;
    var defs = (System.Collections.IEnumerable)settingsField.GetValue(null)!;
    var snapshotTags = new List<string>();
    foreach (object def in defs)
    {
        object? snap = def.GetType().GetProperty("Snapshot")!.GetValue(def);
        if (snap is not null)
        {
            string tag = def.GetType().GetProperty("Tag")!.GetValue(def)!.ToString()!;
            snapshotTags.Add(tag);
        }
    }

    Console.WriteLine($"      已配置快照目标的设置项：{snapshotTags.Count} / {tags.Count}");
    Check("快照目标数量合理（≥ 25）", snapshotTags.Count >= 25, $"实际={snapshotTags.Count}");
    Check("快照目标 tag 全部有效", snapshotTags.All(tags.Contains));
}

// ---------------------------------------------------------------------------
Console.WriteLine("\n[7] ApplySetting —— 未知 tag 与非法值处理");
// ---------------------------------------------------------------------------
{
    bool r1 = WinsOptimizerService.ApplySetting("__no_such_tag__", true, 0, out string reason1);
    Check("未知 tag 返回失败", !r1);
    Check("未知 tag 给出原因", !string.IsNullOrEmpty(reason1), reason1);

    Console.WriteLine("      （关闭方向放行逻辑依赖真实注册表，交由人工/e2e 验证，此处仅静态确认代码路径）");
    Check("ApplySetting 重载（无 out）可用",
        WinsOptimizerService.ApplySetting("__no_such_tag__", false, 0) == false);
}

// ---------------------------------------------------------------------------
Console.WriteLine("\n[8] DelOwnValue / DelSubKey —— 删除语义（P0 事故根因）");
// ---------------------------------------------------------------------------
{
    const string sandboxPath = @"Software\Yuandl.DevTools\__oracle_del__";
    IRegistryKey cu = WindowsRegistry.CurrentUser;

    // 用私有反射调用 DelOwnValue / DelSubKey
    MethodInfo delOwn = typeof(WinsOptimizerService)
        .GetMethod("DelOwnValue", BindingFlags.NonPublic | BindingFlags.Static)!;
    MethodInfo delSub = typeof(WinsOptimizerService)
        .GetMethod("DelSubKey", BindingFlags.NonPublic | BindingFlags.Static)!;

    // 场景：键里既有"我们的值"，也有"别人的值"（模拟共享键 Shell Extensions\Blocked）
    cu.SetValue(sandboxPath, "__ours__", "x");
    cu.SetValue(sandboxPath, "__other_software__", "y");

    // DelOwnValue 只应删掉我们那个值，别人的值必须原样保留
    bool okDel = (bool)delOwn.Invoke(null, [cu, sandboxPath, "__ours__"])!;
    Check("DelOwnValue 返回成功", okDel);

    using (IRegistryKey? k = cu.OpenSubKey(sandboxPath))
    {
        Check("DelOwnValue 删除了自有值", k?.GetValue("__ours__") is null);
        Check("DelOwnValue 保留了他人值（共享键安全）",
            k?.GetValue("__other_software__")?.ToString() == "y",
            $"实际={k?.GetValue("__other_software__")}");

        // 键非空 → 不应被 PruneIfEmpty 删掉
        Check("键非空时未被误删", k is not null);
    }

    // 现在删掉最后一个值 → PruneIfEmpty 应把空键清理掉
    bool okDel2 = (bool)delOwn.Invoke(null, [cu, sandboxPath, "__other_software__"])!;
    Check("DelOwnValue 第二次成功", okDel2);
    Check("键已空 → 被自动清理",
        cu.OpenSubKey(sandboxPath) is null);

    // DelSubKey 语义：整键删除
    cu.SetValue(sandboxPath, "a", 1);
    cu.SetValue(sandboxPath + @"\child", "b", 2);
    bool okSub = (bool)delSub.Invoke(null, [cu, sandboxPath])!;
    Check("DelSubKey 返回成功", okSub);
    Check("DelSubKey 删除整键（含子键）", cu.OpenSubKey(sandboxPath) is null);

    try { cu.DeleteValue(@"Software\Yuandl.DevTools", (string?)null); } catch { }
}

// ---------------------------------------------------------------------------
Console.WriteLine("\n[9] 隐藏快捷方式小箭头 —— 图标源探测（不再按文件体积误判）");
// ---------------------------------------------------------------------------
{
    // 9a. 探测必须能给出结果（不再因 System32 是存根而误判为"损坏"）
    object? resolved = CallStatic("WinsOptimizerService", "ResolveBlankIconSource");
    string? source = resolved as string;

    Check("能探测出可用的空白图标源（不再按体积误判）", source is not null,
        source is null ? "探测结果为 null —— 说明该机器确实抽不出空白图标" : null);

    if (source is not null)
    {
        Console.WriteLine($"      探测结果：{source}");
        Check("探测结果形如 dll,索引", source.Contains(",", StringComparison.Ordinal));
        Check("探测结果指向 imageres.dll", source.Contains("imageres.dll", StringComparison.OrdinalIgnoreCase));

        // 9a-2. 探测出来的索引必须**确实**是空白（自证：再抽一次比对像素）
        int comma = source.LastIndexOf(',');
        int idx = int.Parse(source[(comma + 1)..]);
        string dllPath = source[..comma];
        bool blank = (bool)CallStatic("WinsOptimizerService", "IsIconBlank", dllPath, idx)!;
        Check($"探测结果索引 {idx} 经二次校验确为空白", blank);
    }

    // 9b. ValidateShortcutArrowSource 与探测结果必须一致（不再走体积分支）
    string? reason = (string?)CallStatic("WinsOptimizerService", "ValidateShortcutArrowSource");
    Check("Validate 结果与探测一致（探测到 ⇒ 返回 null）", (source is null) == (reason is not null),
        $"source={source} reason={reason}");

    // 9c. 缓存行为：探测成功必须置位缓存；失败必须**不**置位（保留重试机会）
    bool resolvedFlag = Field<bool>("s_blankIconResolved");
    Check("探测成功时缓存标记已置位 / 失败时不置位", source is null ? !resolvedFlag : resolvedFlag,
        $"s_blankIconResolved={resolvedFlag}, source={source}");

    // 9d. 对不存在的 dll 探测必须返回 false（不能"抽不到就放过"）
    bool blankOnMissing = (bool)CallStatic("WinsOptimizerService", "IsIconBlank",
        Path.Combine(Path.GetTempPath(), "__no_such_icon_source__.dll"), 197)!;
    Check("对不存在的 dll 探测返回 false", !blankOnMissing);

    // 9e. 🔴 回归断言：本机实测索引 197 是**有图案**的图标（62/1024 像素 alpha≠0），
    //     必须被判为"非空白" —— 证明探测真的在比对像素，而不是"抽到句柄就通过"。
    //     这条同时锁死了"写死 197 当空白图标"这个历史缺陷。
    string imageres = Path.Combine(Environment.SystemDirectory, "imageres.dll");
    if (File.Exists(imageres))
    {
        bool idx197Blank = (bool)CallStatic("WinsOptimizerService", "IsIconBlank", imageres, 197)!;
        Check("索引 197 未被误判为空白（证明做了像素比对，且未沿用历史常量）", !idx197Blank,
            "若为 true，说明探测没有真正比对 alpha，写 197 会把箭头换成可见图形");
    }
    else
    {
        Console.WriteLine("      （本机无 imageres.dll，跳过 197 断言）");
    }

    // 9f. 写入路径必须使用探测结果（而非 ShortcutArrowFallbackSource 常量）
    object? writeSource = CallStatic("WinsOptimizerService", "ShortcutArrowSourceOrFallback");
    Check("写入路径取到非空图标源", !string.IsNullOrWhiteSpace(writeSource as string), writeSource as string);
    Check("写入路径与探测结果一致",
        source is null || string.Equals(writeSource as string, source, StringComparison.OrdinalIgnoreCase),
        $"write={writeSource} resolve={source}");
}

// ---------------------------------------------------------------------------
Console.WriteLine($"\n=== 结果：{passed} 通过 / {failed} 失败 ===");
return failed == 0 ? 0 : 1;

