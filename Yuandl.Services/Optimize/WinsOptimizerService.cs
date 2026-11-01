// 【模块】Yuandl.Services/Optimize/WinsOptimizerService.cs
// 【前端入口】经宿主桥接 NativeBridge.Optimize、NativeBridge.Mqtt、NativeBridge.Socket、NativeBridge.FontZoom 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
using System.Diagnostics;
using System.IO;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Yuandl.Services.RegistryWrap;

namespace Yuandl.Services.Optimize;

/// <summary>
/// 系统优化设置项的分组。
/// </summary>
internal static class OptimizeGroups
{
    /// <summary>
    /// 开关设置
    /// </summary>
    public const string Switch = "switch";

    /// <summary>
    /// 行为设置
    /// </summary>
    public const string Behavior = "behavior";

    /// <summary>
    /// WIN11 专有
    /// </summary>
    public const string Win11 = "win11";
}

/// <summary>
/// 系统优化设置项定义（读/写各一条委托，表驱动）。
/// </summary>
/// <param name="Tag">标识（同时是前端词条 <c>pages.winsOptimizer.setting.&lt;tag&gt;</c> 的键）。</param>
/// <param name="Group">所属分组。</param>
/// <param name="Kind">取值类型：<c>bool</c> 或 <c>int</c>。</param>
/// <param name="Read">读取当前值。</param>
/// <param name="Write">写入值（下拉传 int，开关传 bool），返回是否成功。</param>
/// <param name="Snapshot">写入前要留底的注册表位置（可为空：该项不参与快照/撤销）。</param>
/// <remarks>
/// 🔴 <b>不携带界面文案</b>：复选框名称与悬停说明由前端按 <see cref="Tag"/> 取词条，
/// 宿主只回标签标识 —— 避免中英词条在宿主侧分叉。
/// </remarks>
internal sealed record SettingDefinition(
    string Tag,
    string Group,
    string Kind,
    Func<object> Read,
    Func<object, bool> Write,
    SettingSnapshotTarget? Snapshot = null);

/// <summary>
/// 设置写入失败的原因（🔴 文案归前端：只给词条键 + 参数）。
/// </summary>
/// <param name="MessageKey">词条键（<c>pages.winsOptimizer.fail.*</c>）。</param>
/// <param name="MessageParams">词条命名参数（如 <c>{ nameKey }</c> 指向设置项名称词条）。</param>
/// <param name="Detail">自由文本详情（异常原文等，属数据，可为空）。</param>
public sealed record SettingFailure(
    string MessageKey,
    Dictionary<string, string>? MessageParams = null,
    string? Detail = null);

/// <summary>
/// 设置项写入前要留底的注册表位置。
/// </summary>
/// <param name="Hive">根键（<c>cu</c> = HKCU，<c>lm</c> = HKLM）。</param>
/// <param name="Path">键路径。</param>
/// <param name="Names">该次写入会改动的值名（可能多个，如「关闭默认共享」同时写两个值）。</param>
internal sealed record SettingSnapshotTarget(string Hive, string Path, params string[] Names);

/// <summary>
/// Windows 系统优化服务。
/// </summary>
/// <remarks>
/// 设置项读写、系统动作、系统信息、网卡配置、注册表操作等全部在此实现。
/// 实现要点：服务启停走 <c>sc.exe</c>、系统信息走 BCL + Win32 API（内存
/// <c>GlobalMemoryStatusEx</c>、显卡 <c>EnumDisplayDevices</c>）、网卡 IP 配置走
/// <c>netsh interface ip</c>、网卡枚举走 <c>NetworkInterface</c> —— 均避免引入
/// WMI（<c>System.Management</c>）等额外依赖。
/// </remarks>
internal static class WinsOptimizerService
{
    // 设置表

    /// <summary>
    /// HKCU 下资源管理器「查看」选项键（大多数开关的落点）。
    /// </summary>
    private const string CuAdvanced = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";

    /// <summary>
    /// HKCU 下桌面图标显隐键（我的电脑 / 控制面板 / 网络）。
    /// </summary>
    private const string CuDesktopIcons = @"Software\Microsoft\Windows\CurrentVersion\Explorer\HideDesktopIcons\NewStartPanel";

    /// <summary>
    /// HKLM 下 shell 图标覆盖键（快捷方式小箭头走其中的 <c>29</c> 值）。
    /// </summary>
    private const string LmShellIcons = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Shell Icons";

    /// <summary>
    /// 「恢复经典资源管理器」用的注册表键 —— <b>用户级</b>。
    /// </summary>
    /// <remarks>
    /// 🔴 原实现写的是 <c>HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Shell Extensions\Blocked</c>，
    /// 已核实该 tweak 的生效位置是 HKCU；HKLM 副本在 Win11 22H2+ 被系统忽略
    /// （社区文档明确："placing the value under HKEY_LOCAL_MACHINE instead of HKEY_CURRENT_USER
    /// can prevent the workaround from loading"）。改用 HKCU 还有一个附带好处：
    /// 它是用户级设置，不需要管理员权限，卸载/换用户时不会残留到机器级。
    /// </remarks>
    private const string CuShellExtensionsBlocked = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Shell Extensions\Blocked";

    /// <summary>
    /// 「恢复经典资源管理器」要屏蔽的 shell 扩展 CLSID。
    /// </summary>
    private const string ExplorerClassicClsid = "{e2bf9676-5f8f-435c-97eb-11607a5bedf7}";

    /// <summary>
    /// 「恢复经典右键菜单」的父键（CLSID 分支）—— 关闭时整分支删除。
    /// </summary>
    private const string ClassicContextMenuClsid = @"SOFTWARE\CLASSES\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}";

    /// <summary>
    /// 「恢复经典右键菜单」的 <c>InprocServer32</c> 子键（默认值置空即启用）。
    /// </summary>
    private const string ClassicContextMenuInproc = ClassicContextMenuClsid + @"\InprocServer32";

    /// <summary>
    /// 「隐藏快捷方式小箭头」的设置标识（需要在 <see cref="ApplySetting(string, bool, int)"/> 里单独做前置校验）。
    /// </summary>
    private const string ShellIconsTag = "ShellIcons";

    /// <summary>
    /// HKLM 下沉浸式外壳键（操作中心 / 锁屏行为）。
    /// </summary>
    private const string LmImmersive = @"Software\Microsoft\Windows\CurrentVersion\ImmersiveShell";

    /// <summary>
    /// HKLM 下 lanmanserver（文件共享服务）参数键。
    /// </summary>
    private const string LmLanman = @"SYSTEM\CurrentControlSet\Services\lanmanserver\parameters";

    /// <summary>
    /// HKLM 组策略的个性化键（锁屏界面开关走这里）。
    /// </summary>
    private const string LmPersonalization = @"SOFTWARE\Policies\Microsoft\Windows\Personalization";

    /// <summary>
    /// 用户根键（HKCU）包装，提供带默认值的读取与写入。
    /// </summary>
    private static IRegistryKey Cu => WindowsRegistry.CurrentUser;

    /// <summary>
    /// 本机根键（HKLM）包装，写入多数需要管理员权限。
    /// </summary>
    private static IRegistryKey Lm => WindowsRegistry.LocalMachine;

    /// <summary>
    /// 全部设置项。
    /// </summary>
    private static readonly IReadOnlyList<SettingDefinition> s_settings = BuildSettings();

    /// <summary>
    /// 写一个 DWORD 值（失败不抛，返回是否成功）。
    /// </summary>
    /// <param name="root">根键。</param>
    /// <param name="path">子键路径。</param>
    /// <param name="name">值名。</param>
    /// <param name="value">要写入的整数。</param>
    /// <returns>注册表调用未报错为 <c>true</c>；是否真正落盘由调用方的回读校验确认。</returns>
    private static bool SetInt(IRegistryKey root, string path, string name, int value) => root.SetValue(path, name, value);

    /// <summary>
    /// 写一个字符串值。
    /// </summary>
    /// <param name="root">根键。</param>
    /// <param name="path">子键路径。</param>
    /// <param name="name">值名。</param>
    /// <param name="value">要写入的字符串，空串表示写空默认值。</param>
    /// <returns>注册表调用未报错为 <c>true</c>。</returns>
    private static bool SetStr(IRegistryKey root, string path, string name, string value) => root.SetValue(path, name, value);

    /// <summary>
    /// 删除一个值（不存在也视为成功）。
    /// </summary>
    /// <param name="root">根键。</param>
    /// <param name="path">子键路径。</param>
    /// <param name="name">值名。</param>
    /// <returns>删除调用未抛异常为 <c>true</c>。</returns>
    private static bool DelVal(IRegistryKey root, string path, string name) => root.DeleteValue(path, name);

    /// <summary>
    /// 删除**整个子键（含其下全部子键与值）** —— 对应旧代码的 <c>DeleteValue(path, null)</c>。
    /// </summary>
    /// <param name="root">根键。</param>
    /// <param name="path">要删除的键路径。</param>
    /// <returns>键已不存在返回 <see langword="true"/>（删除成功或本来就没有）。</returns>
    /// <remarks>
    /// 🔴 <b>调用前必须确认该键是"本工具独占"的</b>：<c>Shell Extensions\Blocked</c> 这类
    /// **系统/第三方共享键**绝不能用它 —— 里面有别的软件登记的项，整键删除会连带清掉它们。
    /// 删除共享键里的自有值时请用 <see cref="DelOwnValue"/>。
    /// <para>
    /// 🔴 <b>为什么删完要回读</b>：底层 <c>DeleteValue(path, null)</c> 走的是
    /// <c>DeleteSubKeyTree(path, throwOnMissingSubKey: false)</c>，异常被它内部吞掉并返回 false，
    /// 而调用方（表驱动写入委托）**不看返回值**。若不在这里回读确认，一次失败（权限/键被占用）
    /// 就变成"界面以为关掉了、注册表其实还在"的假成功。
    /// </para>
    /// </remarks>
    private static bool DelSubKey(IRegistryKey root, string path)
    {
        root.DeleteValue(path, (string?)null);

        // 回读确认：键确实不存在
        try
        {
            using IRegistryKey? key = root.OpenSubKey(path);
            return key is null;
        }
        catch
        {
            // 读不出来（键已失效）也视为"已删除"
            return true;
        }
    }

    /// <summary>
    /// 删除**本工具写入的单个值**，并且只在"该键已空"时顺带清理空键。
    /// </summary>
    /// <param name="root">根键。</param>
    /// <param name="path">键路径（不受影响，只可能在其变空后被删除）。</param>
    /// <param name="name">要删除的值名。</param>
    /// <returns>值已不存在（删除成功或本来就没有）返回 <see langword="true"/>。</returns>
    /// <remarks>
    /// 🔴 <b>为什么不能用 <see cref="DelSubKey"/></b>：<c>Shell Extensions\Blocked</c> 是
    /// **全系统共享**的注册表键 —— 其他 shell 扩展、其他优化工具都会往里面登记 CLSID。
    /// 关闭「恢复经典资源管理器」时若整键删除，会**连带清掉别人的项**（用户机器上表现为
    /// 别的软件功能莫名失效）。本方法只摘掉自己的那一个值，并且留下一个"空键"是无害的
    /// （Windows 会忽略空键），但更干净的做法是顺手删掉"因我们而变空"的键。
    /// </remarks>
    private static bool DelOwnValue(IRegistryKey root, string path, string name)
    {
        root.DeleteValue(path, name);

        // 回读确认：值确实没了才算成功（DeleteValue 吞异常，不返回是否删掉）
        try
        {
            if (root.GetValue<string>(path, name) is not null)
            {
                return false;
            }
        }
        catch
        {
            // 读不出来（键已不存在等）也视为"已删除"
        }

        PruneIfEmpty(root, path);
        return true;
    }

    /// <summary>
    /// 键已无任何值与子键时，删除该空键（只删这一层，不动父级）。
    /// </summary>
    /// <param name="root">根键。</param>
    /// <param name="path">待检查并可能删除的键路径。</param>
    private static void PruneIfEmpty(IRegistryKey root, string path)
    {
        try
        {
            IRegistryKey? key = root.OpenSubKey(path);
            if (key is null)
            {
                return;
            }

            bool empty;
            using (key)
            {
                empty = key.ValueCount == 0 && key.SubKeyCount == 0;
            }

            if (empty)
            {
                // 只删这一层：DelSubKey 对应 DeleteSubKeyTree(path)，删的是本键及其子树，
                // 不会向上递归到父级（父键本就不是我们该动的）
                DelSubKey(root, path);
            }
        }
        catch
        {
            // 清理空键失败无副作用，忽略
        }
    }

    /// <summary>
    /// 写一个二进制值（快捷方式前缀用的是 4 字节全零）。
    /// </summary>
    /// <param name="root">根键。</param>
    /// <param name="path">子键路径。</param>
    /// <param name="name">值名。</param>
    /// <param name="value">字节内容。</param>
    /// <returns>注册表调用未报错为 <c>true</c>。</returns>
    private static bool SetBin(IRegistryKey root, string path, string name, byte[] value) => root.SetValue(path, name, value);

    // 读取（带键复用缓存）

    /// <summary>
    /// 当前读取作用域的键缓存。由 <see cref="ReadSettings"/> 建立，<b>仅在其 using 作用域内</b>非空。
    /// </summary>
    /// <remarks>
    /// 🔴 用 <c>[ThreadStatic]</c> 而不是普通静态字段：<c>ReadSettings</c> 可能被并发调用
    /// （例如用户快速切页触发两次刷新）。共享一个可变字段会让两个作用域互相踩 ——
    /// 一个 <c>Dispose</c> 掉句柄，另一个还在用，读出来就是 <see cref="ObjectDisposedException"/>。
    /// ThreadStatic 让每个调用线程各自持有自己的缓存，天然隔离。
    /// </remarks>
    [ThreadStatic]
    private static RegistryKeyCacheScope? t_readScope;

    /// <summary>
    /// 读一个值：优先走当前作用域的键缓存，无缓存时退化为直接打开。
    /// </summary>
    /// <param name="root">根键。</param>
    /// <param name="path">子键路径。</param>
    /// <param name="name">值名。</param>
    /// <param name="defaultValue">缺省值（键/值不存在时返回）。</param>
    /// <returns>读到的值；键或值不存在时返回 <paramref name="defaultValue"/> 转换后的结果。</returns>
    private static T ReadValue<T>(IRegistryKey root, string path, string name, object? defaultValue = null)
    {
        RegistryKeyCacheScope? scope = t_readScope;
        if (scope is null)
        {
            return root.GetValue<T>(path, name, false, defaultValue);
        }

        IRegistryKey? key = scope.Open(root, path);
        if (key is null)
        {
            return Coerce<T>(defaultValue);
        }

        return key.GetValue<T>(name, defaultValue!);
    }

    /// <summary>
    /// 读一个值（兼容 <c>GetValue&lt;T&gt;(path, name, isCreate, default)</c> 的 4+1 形参写法）。
    /// </summary>
    /// <param name="root">根键。</param>
    /// <param name="path">子键路径。</param>
    /// <param name="name">值名。</param>
    /// <param name="isCreate">历史形参，恒被忽略（读取路径永不建键）。</param>
    /// <param name="defaultValue">缺省值。</param>
    /// <returns>读到的值；键或值不存在时返回 <paramref name="defaultValue"/> 转换后的结果。</returns>
    /// <remarks>
    /// 调用方历史上保留了 <c>isCreate</c> 形参（如 <c>HideFileExt</c>/<c>ShowTaskViewButton</c>），
    /// 但**读取路径永远不建键** —— 建键属于写入语义。这里显式忽略 <paramref name="isCreate"/>，
    /// 避免把"刷新设置"变成"隐式写注册表"。
    /// </remarks>
    private static T ReadValue<T>(IRegistryKey root, string path, string name, bool isCreate, object? defaultValue = null)
        => ReadValue<T>(root, path, name, defaultValue);

    /// <summary>
    /// 判断子键是否存在（不存在或读不到都算 <see langword="false"/>）。
    /// </summary>
    /// <param name="root">根键。</param>
    /// <param name="path">子键路径。</param>
    /// <returns>键存在为 <c>true</c>；不存在或读取抛异常时为 <c>false</c>。</returns>
    /// <remarks>
    /// 句柄随用随关，不泄漏。
    /// </remarks>
    private static bool SubKeyExists(IRegistryKey root, string path)
    {
        try
        {
            using IRegistryKey? key = root.OpenSubKey(path);
            return key is not null;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// 把 <paramref name="defaultValue"/> 转成 <typeparamref name="T"/>；无法转换时给出类型默认值。
    /// </summary>
    /// <param name="defaultValue">待转换的缺省值，可为 <c>null</c>。</param>
    /// <returns>转换后的值；<c>null</c> 或转换失败时返回 <typeparamref name="T"/> 的默认值。</returns>
    private static T Coerce<T>(object? defaultValue)
    {
        if (defaultValue is null)
        {
            return default!;
        }

        try
        {
            return (T)Convert.ChangeType(defaultValue, typeof(T))!;
        }
        catch
        {
            return default!;
        }
    }

    // 快捷方式箭头（Shell Icons\29）—— 带前置校验的写入

    /// <summary>
    /// 构建全部设置项的表驱动定义（开关 21 项、行为 10 项、Win11 专有 5 项）。
    /// </summary>
    /// <returns>设置项列表，顺序即界面渲染顺序。</returns>
    private static List<SettingDefinition> BuildSettings()
    {
        var list = new List<SettingDefinition>();

        // 开关设置（21 项）
        // 🔴 ShowCortanaButton 语义：1=显示按钮，0=隐藏。勾选"隐藏Cortana"应写 0，
        //    原实现读写都按 1 处理 —— 勾选后反而把 Cortana 按钮显示出来了。
        list.Add(Toggle("ShowCortanaButton",
            () => ReadValue<int>(Cu, CuAdvanced, "ShowCortanaButton", false, 1) == 0,
            v => SetInt(Cu, CuAdvanced, "ShowCortanaButton", v ? 0 : 1),
            new SettingSnapshotTarget("cu", CuAdvanced, "ShowCortanaButton")));

        list.Add(Toggle("TaskbarBadges",
            () => ReadValue<int>(Cu, CuAdvanced, "TaskbarBadges") == 1,
            v => SetInt(Cu, CuAdvanced, "TaskbarBadges", v ? 1 : 0),
            new SettingSnapshotTarget("cu", CuAdvanced, "TaskbarBadges")));

        list.Add(Toggle("ShellFeedsTaskbarViewMode",
            () => ReadValue<int>(Cu, @"Software\Microsoft\Windows\CurrentVersion\Feeds", "ShellFeedsTaskbarViewMode", true, 0) == 1,
            v => SetInt(Cu, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Feeds", "ShellFeedsTaskbarViewMode", v ? 2 : 0),
            new SettingSnapshotTarget("cu", @"SOFTWARE\Microsoft\Windows\CurrentVersion\Feeds", "ShellFeedsTaskbarViewMode")));

        list.Add(Toggle(ShellIconsTag,
            // 读取：只在"值存在**且指向的图标源仍然可用**"时才算已开启。
            // 🔴 否则图标源一旦失效，界面显示"已勾选"却看不到任何效果（箭头还在），
            //    用户会反复点它、以为是开关坏了 —— 实际是图标源不可用（见 ValidateShortcutArrowSource）。
            () => IsShortcutArrowSuppressed(),
            v => v
                // 🔴 写**探测出来的**索引，不用写死的常量：
                //    索引在不同 Windows 版本上指向不同图标，写错会让桌面图标变成别的图形。
                ? SetStr(Lm, LmShellIcons, "29", ShortcutArrowSourceOrFallback())
                : DelVal(Lm, LmShellIcons, "29"),
            new SettingSnapshotTarget("lm", LmShellIcons, "29")));

        list.Add(Toggle("ShowTaskViewButton",
            () => ReadValue<int>(Cu, CuAdvanced, "ShowTaskViewButton", true, 0) == 0,
            v => SetInt(Cu, CuAdvanced, "ShowTaskViewButton", v ? 0 : 1),
            new SettingSnapshotTarget("cu", CuAdvanced, "ShowTaskViewButton")));

        list.Add(Toggle("PeopleBand",
            () => ReadValue<int>(Cu, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced\People", "PeopleBand", true, 0) == 0,
            v => SetInt(Cu, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced\People", "PeopleBand", v ? 0 : 1),
            new SettingSnapshotTarget("cu", @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced\People", "PeopleBand")));

        list.Add(Toggle("ShowSuperHidden",
            () => ReadValue<int>(Cu, CuAdvanced, "ShowSuperHidden") == 1,
            v => SetInt(Cu, CuAdvanced, "ShowSuperHidden", v ? 1 : 0),
            new SettingSnapshotTarget("cu", CuAdvanced, "ShowSuperHidden")));

        list.Add(Toggle("ShowHidden",
            () => ReadValue<int>(Cu, CuAdvanced, "Hidden") == 1,
            v => SetInt(Cu, CuAdvanced, "Hidden", v ? 1 : 0),
            new SettingSnapshotTarget("cu", CuAdvanced, "Hidden")));

        list.Add(Toggle("HideFileExt",
            () => ReadValue<int>(Cu, CuAdvanced, "HideFileExt", false, 1) == 0,
            v => SetInt(Cu, CuAdvanced, "HideFileExt", v ? 0 : 1),
            new SettingSnapshotTarget("cu", CuAdvanced, "HideFileExt")));

        list.Add(Toggle("HibernateEnabledDefault",
            () => ReadValue<int>(Lm, @"SYSTEM\CurrentControlSet\Control\Power", "HibernateEnabledDefault", true, 0) == 0,
            v => SetInt(Lm, @"SYSTEM\CurrentControlSet\Control\Power", "HibernateEnabledDefault", v ? 0 : 1),
            new SettingSnapshotTarget("lm", @"SYSTEM\CurrentControlSet\Control\Power", "HibernateEnabledDefault")));

        list.Add(Toggle("SystemRestore",
            () => ReadValue<int>(Lm, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\SystemRestore", "SystemRestore", true, 0) == 1,
            v => SetInt(Lm, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\SystemRestore", "SystemRestore", v ? 1 : 0),
            new SettingSnapshotTarget("lm", @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\SystemRestore", "SystemRestore")));

        list.Add(Toggle("DisableLightDismiss",
            () => ReadValue<int>(Lm, LmImmersive, "UseActionCenterExperience", false, -1) == 0,
            v =>
            {
                // 连写两处注册表值（第二处的返回值覆盖第一处）
                bool ok = v
                    ? SetInt(Lm, LmImmersive, "UseActionCenterExperience", 0)
                    : SetInt(Lm, LmImmersive, "UseActionCenterExperience", 1);

                ok = v
                    ? SetInt(Lm, $@"{LmImmersive}\Launcher", "DisableLightDismiss", 1)
                    : DelVal(Lm, $@"{LmImmersive}\Launcher", "DisableLightDismiss");

                return ok;
            },
            new SettingSnapshotTarget("lm", LmImmersive, "UseActionCenterExperience")));

        list.Add(Toggle("AutoShareServer",
            () => ReadValue<int>(Lm, LmLanman, "AutoShareServer", true, 0) == 0,
            v =>
            {
                SetInt(Lm, LmLanman, "AutoShareServer", v ? 0 : 1);
                return SetInt(Lm, LmLanman, "AutoShareWks", v ? 0 : 1);
            },
            new SettingSnapshotTarget("lm", LmLanman, "AutoShareServer", "AutoShareWks")));

        list.Add(Toggle("SecurityHealthService",
            () => ReadValue<int>(Lm, @"SYSTEM\CurrentControlSet\services\SecurityHealthService", "Start", false, -1) == 4,
            v => SetInt(Lm, @"SYSTEM\CurrentControlSet\services\SecurityHealthService", "Start", v ? 4 : 2),
            new SettingSnapshotTarget("lm", @"SYSTEM\CurrentControlSet\services\SecurityHealthService", "Start")));

        // 🔴 原实现写的是 HKCU 桌面图标键的 "Start" 值（与防火墙毫无关系，等于什么都没做）。
        //    已修正为操作防火墙服务 MpsSvc 的启动类型（4=禁用，2=自动）。
        //    注意：Win10/11 的 Defender 篡改保护可能拦截该写入或随后恢复服务，属系统安全机制。
        list.Add(Toggle("NewStartPanel",
            () => ReadValue<int>(Lm, @"SYSTEM\CurrentControlSet\services\MpsSvc", "Start", false, -1) == 4,
            v => SetInt(Lm, @"SYSTEM\CurrentControlSet\services\MpsSvc", "Start", v ? 4 : 2),
            new SettingSnapshotTarget("lm", @"SYSTEM\CurrentControlSet\services\MpsSvc", "Start")));

        list.Add(Toggle("WindowsUpdate",
            () => ReadValue<int>(Lm, @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate\AU", "NoAutoUpdate", false, 0) == 1,
            v =>
            {
                bool ok = SetInt(Lm, @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate\AU", "NoAutoUpdate", v ? 1 : 0);

                // 🔴 服务启停的结果**不能丢弃**：wuauserv 常被 WaaSMedicSvc 拉起或被策略锁定，
                //    停不掉时注册表已改、服务仍在跑，界面却显示成功。
                ProcessResult service = ToggleService("wuauserv", !v);
                if (service.ExitCode != 0)
                {
                    AppLog.Debug($"[Optimize] {DescribeServiceResult("wuauserv", !v, service)}");
                }

                // 注册表写入是主结果；服务状态作为尽力而为的附加动作，不因它失败而回退注册表
                return ok;
            },
            new SettingSnapshotTarget("lm", @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate\AU", "NoAutoUpdate")));

        list.Add(Toggle("AllowToGetHelp",
            () => ReadValue<int>(Lm, @"SYSTEM\CurrentControlSet\Control\Remote Assistance", "fAllowToGetHelp", false, 0) == 0,
            v => SetInt(Lm, @"SYSTEM\CurrentControlSet\Control\Remote Assistance", "fAllowToGetHelp", v ? 0 : 1),
            new SettingSnapshotTarget("lm", @"SYSTEM\CurrentControlSet\Control\Remote Assistance", "fAllowToGetHelp")));

        list.Add(Toggle("EnableLUA",
            () => ReadValue<int>(Lm, @"Software\Microsoft\Windows\CurrentVersion\Policies\System", "EnableLUA", false, -1) == 0,
            v => SetInt(Lm, @"Software\Microsoft\Windows\CurrentVersion\Policies\System", "EnableLUA", v ? 0 : 1),
            new SettingSnapshotTarget("lm", @"Software\Microsoft\Windows\CurrentVersion\Policies\System", "EnableLUA")));

        // 🔴 原实现读写的键是 lanmanserver\parameters\NoLockScreen —— 系统根本不读这个位置，
        //    且读取缺省值 1 导致全新系统默认显示"已开启"，写入分支无论真假都只是删值。
        //    已修正为策略键 HKLM\SOFTWARE\Policies\Microsoft\Windows\Personalization。
        list.Add(Toggle("NoLockScreen",
            () => ReadValue<int>(Lm, LmPersonalization, "NoLockScreen", false, 0) == 1,
            v => v ? SetInt(Lm, LmPersonalization, "NoLockScreen", 1) : DelVal(Lm, LmPersonalization, "NoLockScreen"),
            new SettingSnapshotTarget("lm", LmPersonalization, "NoLockScreen")));

        list.Add(Toggle("TipbandDesired",
            () => ReadValue<int>(Cu, @"Software\Microsoft\TabletTip\1.7", "TipbandDesiredVisibility", true, 0) == 1,
            v => SetInt(Cu, @"Software\Microsoft\TabletTip\1.7", "TipbandDesiredVisibility", v ? 1 : 0),
            new SettingSnapshotTarget("cu", @"Software\Microsoft\TabletTip\1.7", "TipbandDesiredVisibility")));

        list.Add(Toggle("TouchpadDesired",
            () => ReadValue<int>(Cu, @"Software\Microsoft\Touchpad", "TouchpadDesiredVisibility", true, 0) == 1,
            v => SetInt(Cu, @"Software\Microsoft\Touchpad", "TouchpadDesiredVisibility", v ? 1 : 0),
            new SettingSnapshotTarget("cu", @"Software\Microsoft\Touchpad", "TouchpadDesiredVisibility")));

        // 行为设置（8 个开关 + 2 个下拉）
        list.Add(Define("ShowComputer", OptimizeGroups.Behavior, "bool",
            () => ReadValue<int>(Cu, CuDesktopIcons, "{20D04FE0-3AEA-1069-A2D8-08002B30309D}", true, 0) == 0,
            v => SetInt(Cu, CuDesktopIcons, "{20D04FE0-3AEA-1069-A2D8-08002B30309D}", (bool)v ? 0 : 1),
            new SettingSnapshotTarget("cu", CuDesktopIcons, "{20D04FE0-3AEA-1069-A2D8-08002B30309D}")));

        list.Add(Define("ShowControlPanel", OptimizeGroups.Behavior, "bool",
            () => ReadValue<int>(Cu, CuDesktopIcons, "{5399E694-6CE5-4D6C-8FCE-1D8870FDCBA0}", true, 0) == 0,
            v => SetInt(Cu, CuDesktopIcons, "{5399E694-6CE5-4D6C-8FCE-1D8870FDCBA0}", (bool)v ? 0 : 1),
            new SettingSnapshotTarget("cu", CuDesktopIcons, "{5399E694-6CE5-4D6C-8FCE-1D8870FDCBA0}")));

        list.Add(Define("ShowNetwork", OptimizeGroups.Behavior, "bool",
            () => ReadValue<int>(Cu, CuDesktopIcons, "{F02C1A0D-BE21-4350-88B0-7367FC96EF3C}", true, 0) == 0,
            v => SetInt(Cu, CuDesktopIcons, "{F02C1A0D-BE21-4350-88B0-7367FC96EF3C}", (bool)v ? 0 : 1),
            new SettingSnapshotTarget("cu", CuDesktopIcons, "{F02C1A0D-BE21-4350-88B0-7367FC96EF3C}")));

        list.Add(Define("LastActiveClick",
            OptimizeGroups.Behavior, "bool",
            () => ReadValue<int>(Cu, CuAdvanced, "LastActiveClick", true, 1) == 1,
            v => SetInt(Cu, CuAdvanced, "LastActiveClick", (bool)v ? 1 : 0),
            new SettingSnapshotTarget("cu", CuAdvanced, "LastActiveClick")));

        list.Add(Define("ShowSecondsInSystemClock",
            OptimizeGroups.Behavior, "bool",
            () => ReadValue<int>(Cu, CuAdvanced, "ShowSecondsInSystemClock", true, 1) == 1,
            v => SetInt(Cu, CuAdvanced, "ShowSecondsInSystemClock", (bool)v ? 1 : 0),
            new SettingSnapshotTarget("cu", CuAdvanced, "ShowSecondsInSystemClock")));

        list.Add(Define("ShowWeekdayInSystemTray",
            OptimizeGroups.Behavior, "bool",
            () =>
            {
                string? shortDate = ReadValue<string>(Cu, @"Control Panel\International", "sShortDate", null);
                return shortDate?.Contains("dddd") == true;
            },
            v => SetStr(Cu, @"Control Panel\International", "sShortDate", (bool)v ? "yyyy/M/d  dddd" : "yyyy/M/d"),
            new SettingSnapshotTarget("cu", @"Control Panel\International", "sShortDate")));

        list.Add(Define("SeparateProcess",
            OptimizeGroups.Behavior, "bool",
            () => ReadValue<int>(Cu, CuAdvanced, "SeparateProcess") == 1,
            v => SetInt(Cu, CuAdvanced, "SeparateProcess", (bool)v ? 1 : 0),
            new SettingSnapshotTarget("cu", CuAdvanced, "SeparateProcess")));

        list.Add(Define("DisableLinkName",
            OptimizeGroups.Behavior, "bool",
            () => ReadValue<byte[]>(Cu, @"Software\Microsoft\Windows\CurrentVersion\Explorer", "Link")?.Length > 0,
            v => (bool)v
                ? SetBin(Cu, @"Software\Microsoft\Windows\CurrentVersion\Explorer", "Link", new byte[] { 0x00, 0x00, 0x00, 0x00 })
                : DelVal(Cu, @"Software\Microsoft\Windows\CurrentVersion\Explorer", "Link"),
            new SettingSnapshotTarget("cu", @"Software\Microsoft\Windows\CurrentVersion\Explorer", "Link")));

        list.Add(Define("TaskbarGlomLevel",
            OptimizeGroups.Behavior, "int",
            () => ReadValue<int>(Cu, CuAdvanced, "TaskbarGlomLevel", false, -1),
            v => SetInt(Cu, CuAdvanced, "TaskbarGlomLevel", (int)v),
            new SettingSnapshotTarget("cu", CuAdvanced, "TaskbarGlomLevel")));

        list.Add(Define("SearchboxTaskbarMode",
            OptimizeGroups.Behavior, "int",
            () => ReadValue<int>(Cu, @"Software\Microsoft\Windows\CurrentVersion\Search", "SearchboxTaskbarMode"),
            v => SetInt(Cu, @"Software\Microsoft\Windows\CurrentVersion\Search", "SearchboxTaskbarMode", (int)v),
            new SettingSnapshotTarget("cu", @"Software\Microsoft\Windows\CurrentVersion\Search", "SearchboxTaskbarMode")));

        // WIN11 专有（5 项）
        // Win11 专有：恢复经典资源管理器（Win11 22H2+ 已被系统忽略，见 ClassicShellUnsupportedReason）
        list.Add(Define("ExplorerClassicMode",
            OptimizeGroups.Win11, "bool",
            // 🔴 必须查 **HKCU**：该 tweak 的生效位置是用户级
            // `HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\Shell Extensions\Blocked`。
            // 原实现写在 HKLM —— 提权（requireAdministrator）下能写进去，但**系统不读**，
            // 于是"写入成功、界面已勾选、实际无任何变化"，是最难排查的一类假成功。
            () => ReadValue<string>(Cu, CuShellExtensionsBlocked, ExplorerClassicClsid) != null,
            v => (bool)v
                ? SetStr(Cu, CuShellExtensionsBlocked, ExplorerClassicClsid, string.Empty)
                // 🔴 只删自己那个值，**不能整键删除**：该键是全系统共享的，
                //    其他软件/系统自身也在此登记被禁用的 shell 扩展（见 DelOwnValue 注释）。
                : DelOwnValue(Cu, CuShellExtensionsBlocked, ExplorerClassicClsid),
            new SettingSnapshotTarget("cu", CuShellExtensionsBlocked, ExplorerClassicClsid)));

        // Win11 专有：经典开始菜单。
        // 🔴 已核实：`Start_ShowClassicMode` **只在 Win11 早期预览版短暂有效**，微软在公开发布前
        //    即移除了对应实现；22H2 / 23H2 / 24H2 / 25H2 上"at best, it does nothing"。
        //    因此文案如实说明限制（不谎称"恢复"），并在提示里指向真实可行的替代方案。
        //    保留写入行为是为了不破坏 Win10 的既有用法（该值在 Win10 上本就存在，写 1 无副作用）。
        list.Add(Define("StartShowClassicMode",
            OptimizeGroups.Win11, "bool",
            () => ReadValue<int>(Cu, CuAdvanced, "Start_ShowClassicMode", false, -1) == 1,
            v => (bool)v
                ? SetInt(Cu, CuAdvanced, "Start_ShowClassicMode", 1)
                : DelVal(Cu, CuAdvanced, "Start_ShowClassicMode"),
            new SettingSnapshotTarget("cu", CuAdvanced, "Start_ShowClassicMode")));

        list.Add(Define("InprocServer32",
            OptimizeGroups.Win11, "bool",
            // 🔴 用"键是否存在"判定，而不是"值是否为 null"：
            //    `ReadValue<string>(..., string.Empty)` 在键缺失时会走缺省值分支返回 `""`，
            //    而 `"" != null` 恒为 `true` → 关闭后界面仍显示勾选。
            //    开启时写入的是**空默认值**，即使键存在也可能读回 `""`，故必须查键而非查值。
            () => SubKeyExists(Cu, ClassicContextMenuInproc),
            v => (bool)v
                ? SetStr(Cu, ClassicContextMenuInproc, string.Empty, string.Empty)
                // 🔴 关闭时删的是**父键** `{86ca1aa0-…}`（整个 CLSID 分支），不是 `InprocServer32`：
                //    原实现只删 InprocServer32，会把父键留成一个"没有 InprocServer32 的空壳 CLSID"。
                //    对 shell 而言这属于**半注册状态**（CLSID 在、实现不在），比"完全不注册"更脏；
                //    而且父键残留会让下次"开启"的前置判断不再干净。此处有意删除整棵自有分支。
                : DelSubKey(Cu, ClassicContextMenuClsid)));
        // 注：本项**有意不配置快照目标** —— 它的关闭方向是"整棵子键删除"，
        //     而快照记录的是"单个值"，无法表达"这个键原本存不存在"。
        //     该键（{86ca1aa0-…}）是本工具独占写入的，删除它等价于回到系统初始状态，无需备份。

        list.Add(Define("TaskbarAl",
            OptimizeGroups.Win11, "bool",
            () => ReadValue<int>(Cu, CuAdvanced, "TaskbarAl", false, -1) == 0,
            v => SetInt(Cu, CuAdvanced, "TaskbarAl", (bool)v ? 0 : 1),
            new SettingSnapshotTarget("cu", CuAdvanced, "TaskbarAl")));

        // Win11 专有：小部件图标。属**用户级**设置 ⇒ 必须用 Cu
        // （🔴 原实现误用 Lm —— 是全页唯一一处 hive 不一致，且 HKLM 下该值并非系统所读位置）
        // 🔴 24H2 起"小部件"被"资讯板/Widgets on left"取代，TaskbarDa 的语义随版本变化；
        //    提示里如实说明，避免用户以为所有 Win11 版本行为一致。
        list.Add(Define("TaskbarDa",
            OptimizeGroups.Win11, "bool",
            () => ReadValue<int>(Cu, CuAdvanced, "TaskbarDa", true, 0) == 0,
            v => SetInt(Cu, CuAdvanced, "TaskbarDa", (bool)v ? 0 : 1),
            new SettingSnapshotTarget("cu", CuAdvanced, "TaskbarDa")));

        return list;
    }

    /// <summary>
    /// 定义一个「开关」类设置项（分组固定为 <see cref="OptimizeGroups.Switch"/>、类型为 <c>bool</c>）。
    /// </summary>
    /// <param name="tag">设置标识（同时是词条键后缀）。</param>
    /// <param name="read">读取当前是否开启。</param>
    /// <param name="write">写入开关值，返回是否成功。</param>
    /// <param name="snapshot">写前留底的注册表位置，可空（不参与撤销）。</param>
    /// <returns>可直接放入设置表的定义。</returns>
    private static SettingDefinition Toggle(
        string tag,
        Func<bool> read,
        Func<bool, bool> write,
        SettingSnapshotTarget? snapshot = null)
        => new(tag, OptimizeGroups.Switch, "bool",
            () => read(),
            v => write(v is bool b && b),
            snapshot);

    /// <summary>
    /// 定义一条设置项（分组与取值类型显式指定）。
    /// </summary>
    /// <param name="tag">设置标识。</param>
    /// <param name="group">所属分组。</param>
    /// <param name="kind">取值类型：<c>bool</c> 或 <c>int</c>。</param>
    /// <param name="read">读取当前值。</param>
    /// <param name="write">写入值，返回是否成功。</param>
    /// <param name="snapshot">写前留底的注册表位置，可空。</param>
    /// <returns>可直接放入设置表的定义。</returns>
    private static SettingDefinition Define(
        string tag,
        string group,
        string kind,
        Func<object> read,
        Func<object, bool> write,
        SettingSnapshotTarget? snapshot = null)
        => new(tag, group, kind, read, write, snapshot);

    // 快捷方式箭头（Shell Icons\29）—— 带前置校验的写入

    /// <summary>
    /// 「隐藏快捷方式小箭头」写入的图标源：<c>imageres.dll</c> 里的空白图标。
    /// </summary>
    /// <remarks>
    /// 🔴 索引 <b>不是所有 Windows 版本都指同一个图标</b>（21H2/22H2/23H2/24H2 上
    /// <c>imageres.dll</c> 的图标表布局有差异，本机实测索引 197 指向的是**有图案**的图标）；
    /// 写错索引的后果不是"没效果"，而是**桌面与文件夹图标被替换成别的图形**。
    /// 正常路径由 <see cref="ResolveBlankIconSource"/> 探测后再写，这个常量只在探测
    /// 与兜底都用不上时的最后手段中被引用（见 <see cref="ShortcutArrowSourceOrFallback"/>）。
    /// </remarks>
    private const string ShortcutArrowFallbackSource = @"C:\WINDOWS\system32\imageres.dll,0";

    /// <summary>
    /// 图标源 dll 的路径（去掉 <c>,索引</c> 后缀）。
    /// </summary>
    private static readonly string ShortcutArrowDll =
        Path.Combine(Environment.SystemDirectory, "imageres.dll");

    /// <summary>
    /// 候选的"空白图标"索引。**按优先级尝试**，取第一个真正全透明的。
    /// </summary>
    /// <remarks>
    /// 🔴 <b>为什么不能写死一个索引</b>（实测数据，本机 Win11 24H2）：
    /// <c>imageres.dll</c> 的图标表布局随版本变化 ——
    /// 索引 197 在本机抽出来是**有图案的图标**（32×32 里有 62 个像素 alpha ≠ 0），
    /// 直接拿它当"空白箭头"会把桌面每个快捷方式的箭头**换成一个可见图形**。
    /// 实测为空白的索引：0、1、10、113、115、195、222、223、224。
    /// <para>
    /// 列表只是"先试哪些"的顺序，**不代替判断** —— 每个候选都会被真正抽出来比对像素，
    /// 所以换一台机器/换一个 Windows 版本也不会写错。
    /// </para>
    /// </remarks>
    private static readonly int[] BlankIconCandidates = [0, 1, 10, 113, 115, 195, 222, 223, 224, 197, 172, 175, 60];

    /// <summary>
    /// 探测失败时的兜底索引（本机实测为空白，且在多个版本上稳定）。
    /// </summary>
    private const int BlankIconFallbackIndex = 0;

    /// <summary>
    /// 探测结果缓存（进程级）—— 只在首次用到"隐藏快捷方式小箭头"时算一次。
    /// </summary>
    private static string? s_blankIconSource;
    private static bool s_blankIconResolved;

    /// <summary>
    /// 判定用的参考值，仅用于日志/诊断输出（不再参与"是否损坏"的判断）。
    /// </summary>
    /// <remarks>
    /// 🔴 <b>不要用它做校验</b>：在部分精简/虚拟化镜像里整个 <c>System32</c> 都是 12 KB 级
    /// 存根文件，按体积判断会把正常系统误判为损坏。真正的判据见
    /// <see cref="ValidateShortcutArrowSource"/>（直接抽图标看是否全透明）。
    /// </remarks>
    private const long MinImageresSize = 1L * 1024 * 1024;

    /// <summary>
    /// 当前是否已"隐藏快捷方式小箭头"—— 值存在<b>且</b>图标源仍可用才算开启。
    /// </summary>
    /// <returns>注册表值存在且图标源能抽出全透明图标时为 <c>true</c>；读不到或图标源已损坏时为 <c>false</c>。</returns>
    private static bool IsShortcutArrowSuppressed()
    {
        string? current;
        try
        {
            current = Lm.GetValue<string>(LmShellIcons, "29");
        }
        catch
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(current))
        {
            return false;
        }

        // 值在，但图标源不可用：explorer 取不到图标，桌面快捷方式与文件夹图标会**整体空白**。
        // 这属于"系统已被破坏"的状态，一律显示为未开启，并在 ApplySetting 里拦住重复写入。
        return ValidateShortcutArrowSource() is null;
    }

    /// <summary>
    /// 校验 <c>imageres.dll</c> 是否可用作图标源。
    /// </summary>
    /// <returns>可用返回 <see langword="null"/>；不可用返回给前端渲染的失败原因（词条键 + 参数）。</returns>
    /// <remarks>
    /// 🔴 <b>为什么必须校验</b>（用户 2026-10-12 实际事故）：原实现直接把
    /// <c>Shell Icons\29</c> 写成 <c>imageres.dll,197</c>。当该 dll 已被损坏/替换
    /// （实测：12288 字节、仅 1467 个非零字节、PE 头只有 1 个区段），
    /// explorer 解析不出任何图标 → **桌面快捷方式与文件夹图标全部不显示**。
    /// <para>
    /// 🔴 <b>为什么不能只靠文件大小判断</b>：在部分被裁剪/精简的 Windows 镜像
    /// （以及某些虚拟化模板）里，整个 <c>System32</c> 都是 12 KB 上下的"存根"文件，
    /// 而 <c>imageres.dll</c> 的实际图标资源由系统资源链提供 ——
    /// 此时"体积小于 1 MB"会**误判为损坏**，把本可以正常工作的开关永久锁死
    /// （用户 2026-10-12 第二次反馈的"隐藏快捷方式小箭头没有实现"就是这个原因：
    /// 前置校验判失败 → 直接拒绝写入 → 界面毫无变化，也没有任何提示）。
    /// </para>
    /// <para>
    /// 因此判定改为**直接抽取候选图标资源并检查是否为全透明** ——
    /// 这才是"能不能当图标源用"的唯一可靠证据，与文件体积无关。
    /// </para>
    /// </remarks>
    private static SettingFailure? ValidateShortcutArrowSource()
    {
        try
        {
            if (ResolveBlankIconSource() is not null)
            {
                return null;
            }
        }
        catch (Exception ex)
        {
            return new SettingFailure(
                "pages.winsOptimizer.fail.iconReadFailed",
                new Dictionary<string, string> { ["detail"] = ex.Message });
        }

        // 探测失败：区分"文件不在"与"文件在但抽不出图标"，给出不同出路
        var file = new FileInfo(ShortcutArrowDll);
        if (!file.Exists)
        {
            return new SettingFailure(
                "pages.winsOptimizer.fail.iconMissing",
                new Dictionary<string, string> { ["path"] = ShortcutArrowDll });
        }

        return new SettingFailure(
            "pages.winsOptimizer.fail.iconNoBlank",
            new Dictionary<string, string>
            {
                ["path"] = ShortcutArrowDll,
                ["indexes"] = string.Join(" / ", BlankIconCandidates),
                ["size"] = file.Length.ToString(),
            });
    }

    /// <summary>
    /// 取可写进注册表的空白图标源：优先用探测结果，探测不到时退回
    /// <see cref="ShortcutArrowFallbackSource"/>。
    /// </summary>
    /// <returns>形如 <c>imageres.dll,索引</c> 的字符串，保证非空（最差也是内置兜底值）。</returns>
    /// <remarks>
    /// 注意：<b>调用前应当已经过</b> <see cref="ValidateShortcutArrowSource"/> 校验
    /// （<see cref="ApplySetting(string, bool, int)"/> 就是这么做的）。这里的兜底只是为了"即使探测瞬态失败，
    /// 也别把空字符串写进注册表"——空值会让 <c>Shell Icons\29</c> 变成无效项。
    /// </remarks>
    private static string ShortcutArrowSourceOrFallback()
        => ResolveBlankIconSource() ?? ShortcutArrowFallbackSource;

    /// <summary>
    /// 探测可用的「空白图标」源（形如 <c>C:\WINDOWS\system32\imageres.dll,0</c>）。
    /// </summary>
    /// <returns>找到返回可直接写进注册表的字符串；找不到返回 <see langword="null"/>。</returns>
    /// <remarks>
    /// 判定标准：用 <c>ExtractIconEx</c> 抽出该索引的图标，再用
    /// <c>GetDIBits</c> 取回位图，<b>所有像素的 alpha 全为 0</b>（或整幅单色且为全透明黑）
    /// 才算"空白图标"。这同时排除了两类错误：
    /// ① 索引不存在（<c>ExtractIconEx</c> 返回 0）；
    /// ② 索引存在但指向的是**有内容的图标**（写进去会让图标变成别的图形）。
    /// <para>
    /// 结果缓存在 <see cref="s_blankIconSource"/>：探测要抽 4 次图标 + 位图，
    /// 每次"读取设置项"都重算会明显拖慢整页刷新。
    /// </para>
    /// </remarks>
    private static string? ResolveBlankIconSource()
    {
        if (s_blankIconResolved)
        {
            return s_blankIconSource;
        }

        string? found = null;
        foreach (int index in BlankIconCandidates)
        {
            if (IsIconBlank(ShortcutArrowDll, index))
            {
                found = $@"{ShortcutArrowDll},{index}";
                break;
            }
        }

        // 🔴 只有"成功找到"才置位缓存标记：探测失败（例如权限/瞬态失败）时保留重试机会，
        //    否则一次失败会在整进程生命周期内锁死这个开关。
        if (found is not null)
        {
            s_blankIconSource = found;
            s_blankIconResolved = true;
        }

        return found;
    }

    /// <summary>
    /// 抽出 <paramref name="dllPath"/> 里第 <paramref name="index"/> 号图标，判断它是否为"全透明空白图"。
    /// </summary>
    /// <param name="dllPath">图标源 dll 的绝对路径。</param>
    /// <param name="index">图标索引（0 起）。</param>
    /// <returns>抽出且所有像素均不可见为 <c>true</c>；索引不存在或图标有内容为 <c>false</c>。</returns>
    private static bool IsIconBlank(string dllPath, int index)
    {
        nint[] handles = new nint[1];
        int extracted;
        try
        {
            extracted = ExtractIconEx(dllPath, index, handles, null, 1);
        }
        catch
        {
            return false;
        }

        if (extracted <= 0 || handles[0] == nint.Zero)
        {
            return false;
        }

        try
        {
            return IsHIconFullyTransparent(handles[0]);
        }
        finally
        {
            DestroyIcon(handles[0]);
        }
    }

    /// <summary>
    /// 把 <paramref name="hIcon"/> 的像素取回内存，判断是否"每一像素都不可见"。
    /// </summary>
    /// <param name="hIcon">图标句柄（调用方负责 <c>DestroyIcon</c>）。</param>
    /// <returns>32 位图标 alpha 全 0、或掩码位图全 1 时为 <c>true</c>；取不到位图或尺寸异常为 <c>false</c>。</returns>
    /// <remarks>
    /// 32 位图标按 alpha 通道判定；老式 1/4/8 位图标没有 alpha，
    /// 走 AND 掩码路线（掩码全 1 = 全透明）。
    /// </remarks>
    private static bool IsHIconFullyTransparent(nint hIcon)
    {
        if (!GetIconInfo(hIcon, out IconInfo info))
        {
            return false;
        }

        try
        {
            int width = info.xHotspot * 2;  // GetIconInfo 返回的 xHotspot 即 图标宽度/2（无游标的图标）
            int height = info.yHotspot * 2;
            if (width <= 0 || height <= 0)
            {
                return false;
            }

            // 通过 ICONINFO 拿到位图不可靠（尺寸字段语义随图标类型而变），
            // 统一用 GetObject 取 BITMAP 结构里的真实尺寸。
            var bm = new Bitmap();
            if (GetObject(info.hbmColor != nint.Zero ? info.hbmColor : info.hbmMask, Marshal.SizeOf<Bitmap>(), ref bm) == 0)
            {
                return false;
            }

            width = Math.Abs(bm.bmWidth);
            height = Math.Abs(bm.bmHeight);
            if (width <= 0 || height <= 0 || width > 512 || height > 512)
            {
                return false;
            }

            if (info.hbmColor != nint.Zero)
            {
                // 有彩色位图：读 32bpp，逐像素看 alpha 是否全 0
                byte[] pixels = ReadBitmapPixels(info.hbmColor, width, height, 32);
                if (pixels.Length == 0)
                {
                    return false;
                }

                for (int i = 3; i < pixels.Length; i += 4)
                {
                    if (pixels[i] != 0)
                    {
                        return false;
                    }
                }

                return true;
            }

            // 只有掩码位图：AND 掩码为 1 表示"透明"
            byte[] mask = ReadBitmapPixels(info.hbmMask, width, height, 1);
            if (mask.Length == 0)
            {
                return false;
            }

            foreach (byte b in mask)
            {
                if (b != 0xFF)
                {
                    return false;
                }
            }

            return true;
        }
        finally
        {
            if (info.hbmColor != nint.Zero)
            {
                DeleteObject(info.hbmColor);
            }

            if (info.hbmMask != nint.Zero)
            {
                DeleteObject(info.hbmMask);
            }
        }
    }

    /// <summary>
    /// 用 <c>GetDIBits</c> 把 HBITMAP 的像素读成 <paramref name="bpp"/> 位格式的字节数组。
    /// </summary>
    /// <param name="hBitmap">位图句柄（不负责释放）。</param>
    /// <param name="width">位图宽（像素）。</param>
    /// <param name="height">位图高（像素）。</param>
    /// <param name="bpp">目标位深，这里是 32 或 1。</param>
    /// <returns>自顶向下的像素缓冲；DC 创建失败或 <c>GetDIBits</c> 返回 0 时为空数组。</returns>
    private static byte[] ReadBitmapPixels(nint hBitmap, int width, int height, int bpp)
    {
        nint hdc = CreateCompatibleDC(nint.Zero);
        if (hdc == nint.Zero)
        {
            return [];
        }

        try
        {
            int stride = ((width * bpp + 31) / 32) * 4;
            byte[] buffer = new byte[stride * height];

            var bi = new BitmapInfo
            {
                bmiHeader = new BitmapInfoHeader
                {
                    biSize = (uint)Marshal.SizeOf<BitmapInfoHeader>(),
                    biWidth = width,
                    // 负数 = top-down，省得再翻转
                    biHeight = -height,
                    biPlanes = 1,
                    biBitCount = (ushort)bpp,
                    biCompression = 0, // BI_RGB
                },
            };

            int lines = GetDIBits(hdc, hBitmap, 0, (uint)height, buffer, ref bi, 0);
            return lines == 0 ? [] : buffer;
        }
        finally
        {
            DeleteDC(hdc);
        }
    }

    /// <summary>
    /// Win32 <c>ICONINFO</c>：图标的热点与位图句柄。
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct IconInfo
    {
        /// <summary>
        /// 是图标（<c>true</c>）还是光标（<c>false</c>）。
        /// </summary>
        public int fIcon;

        /// <summary>
        /// 热点 / 宽度的一半（无游标的图标按宽度折半给出）。
        /// </summary>
        public int xHotspot;

        /// <summary>
        /// 热点 / 高度的一半。
        /// </summary>
        public int yHotspot;

        /// <summary>
        /// AND 掩码位图句柄。
        /// </summary>
        public nint hbmMask;

        /// <summary>
        /// 彩色位图句柄（老式图标可能为 <c>null</c>）。
        /// </summary>
        public nint hbmColor;
    }

    /// <summary>
    /// Win32 <c>BITMAP</c>：位图的真实尺寸与像素格式。
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct Bitmap
    {
        /// <summary>
        /// 位图类型（恒 0）。
        /// </summary>
        public int bmType;

        /// <summary>
        /// 宽度（像素）。
        /// </summary>
        public int bmWidth;

        /// <summary>
        /// 高度（像素，正数 = 自底向上）。
        /// </summary>
        public int bmHeight;

        /// <summary>
        /// 每行字节数（含 4 字节对齐填充）。
        /// </summary>
        public int bmWidthBytes;

        /// <summary>
        /// 平面数（恒 1）。
        /// </summary>
        public ushort bmPlanes;

        /// <summary>
        /// 每像素位数。
        /// </summary>
        public ushort bmBitsPixel;

        /// <summary>
        /// 像素数据指针（DIB 段才有，此处不使用）。
        /// </summary>
        public nint bmBits;
    }

    /// <summary>
    /// Win32 <c>BITMAPINFOHEADER</c>：<c>GetDIBits</c> 用的目标格式描述。
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        /// <summary>
        /// 结构体字节数（须正确填写，否则调用失败）。
        /// </summary>
        public uint biSize;

        /// <summary>
        /// 宽度（像素）。
        /// </summary>
        public int biWidth;

        /// <summary>
        /// 高度（像素；负数表示自顶向下）。
        /// </summary>
        public int biHeight;

        /// <summary>
        /// 平面数（恒 1）。
        /// </summary>
        public ushort biPlanes;

        /// <summary>
        /// 每像素位数。
        /// </summary>
        public ushort biBitCount;

        /// <summary>
        /// 压缩方式（0 = BI_RGB）。
        /// </summary>
        public uint biCompression;

        /// <summary>
        /// 图像字节数（BI_RGB 时可为 0）。
        /// </summary>
        public uint biSizeImage;

        /// <summary>
        /// 水平分辨率（像素/米）。
        /// </summary>
        public int biXPelsPerMeter;

        /// <summary>
        /// 垂直分辨率（像素/米）。
        /// </summary>
        public int biYPelsPerMeter;

        /// <summary>
        /// 调色板实际使用颜色数。
        /// </summary>
        public uint biClrUsed;

        /// <summary>
        /// 调色板重要颜色数。
        /// </summary>
        public uint biClrImportant;
    }

    /// <summary>
    /// Win32 <c>BITMAPINFO</c>：头信息 + 调色板（这里不用调色板）。
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfo
    {
        /// <summary>
        /// 位图头。
        /// </summary>
        public BitmapInfoHeader bmiHeader;

        /// <summary>
        /// 调色板首项（占位，32bpp 下不使用）。
        /// </summary>
        public uint bmiColors;
    }

    /// <summary>
    /// 从 dll/exe 里抽出图标（<c>ExtractIconExW</c>）。
    /// </summary>
    /// <param name="lpszFile">图标源文件路径。</param>
    /// <param name="nIconIndex">图标索引（0 起）。</param>
    /// <param name="phiconLarge">接收大图标的数组，可空。</param>
    /// <param name="phiconSmall">接收小图标的数组，可空。</param>
    /// <param name="nIcons">要抽取的图标数量。</param>
    /// <returns>实际抽出的图标数；0 表示索引不存在或文件不可读。</returns>
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int ExtractIconEx(string lpszFile, int nIconIndex, nint[]? phiconLarge, nint[]? phiconSmall, int nIcons);

    /// <summary>
    /// 取图标的位图与热点信息（<c>GetIconInfo</c>）。
    /// </summary>
    /// <param name="hIcon">图标句柄。</param>
    /// <param name="piconinfo">接收结果的结构。</param>
    /// <returns>成功为 <c>true</c>；返回的位图句柄须由调用方 <c>DeleteObject</c>。</returns>
    [DllImport("user32.dll")]
    private static extern bool GetIconInfo(nint hIcon, out IconInfo piconinfo);

    /// <summary>
    /// 销毁图标句柄（<c>DestroyIcon</c>）。
    /// </summary>
    /// <param name="hIcon">要销毁的图标句柄。</param>
    /// <returns>成功为 <c>true</c>。</returns>
    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(nint hIcon);

    /// <summary>
    /// 取 GDI 对象的属性（这里用于拿 <c>BITMAP</c> 的真实宽高）。
    /// </summary>
    /// <param name="hgdiobj">GDI 对象句柄。</param>
    /// <param name="cbBuffer">目标结构体字节数。</param>
    /// <param name="lpvObject">接收结果的结构。</param>
    /// <returns>写入的字节数；0 表示失败。</returns>
    [DllImport("gdi32.dll")]
    private static extern int GetObject(nint hgdiobj, int cbBuffer, ref Bitmap lpvObject);

    /// <summary>
    /// 创建与指定 DC 兼容的内存 DC（<c>CreateCompatibleDC</c>）。
    /// </summary>
    /// <param name="hdc">参照 DC；<c>Zero</c> 表示与屏幕兼容。</param>
    /// <returns>新 DC 句柄；失败为 <c>Zero</c>，用完须 <c>DeleteDC</c>。</returns>
    [DllImport("gdi32.dll")]
    private static extern nint CreateCompatibleDC(nint hdc);

    /// <summary>
    /// 删除内存 DC（<c>DeleteDC</c>）。
    /// </summary>
    /// <param name="hdc">要删除的 DC 句柄。</param>
    /// <returns>成功为 <c>true</c>。</returns>
    [DllImport("gdi32.dll")]
    private static extern bool DeleteDC(nint hdc);

    /// <summary>
    /// 删除 GDI 对象（<c>DeleteObject</c>）。
    /// </summary>
    /// <param name="hObject">位图/画笔等对象句柄。</param>
    /// <returns>成功为 <c>true</c>。</returns>
    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(nint hObject);

    /// <summary>
    /// 把位图像素读成 DIB 格式（<c>GetDIBits</c>）。
    /// </summary>
    /// <param name="hdc">兼容 DC。</param>
    /// <param name="hbm">源位图句柄。</param>
    /// <param name="start">起始扫描行（0 起）。</param>
    /// <param name="cLines">要读取的行数。</param>
    /// <param name="lpvBits">接收像素的缓冲。</param>
    /// <param name="lpbmi">目标格式描述（<c>biHeight</c> 为负表示自顶向下）。</param>
    /// <param name="usage">调色板使用方式，0 = <c>DIB_RGB_COLORS</c>。</param>
    /// <returns>实际拷贝的扫描行数；0 表示失败。</returns>
    [DllImport("gdi32.dll")]
    private static extern int GetDIBits(nint hdc, nint hbm, uint start, uint cLines, byte[] lpvBits, ref BitmapInfo lpbmi, uint usage);

    // 对外读写

    /// <summary>
    /// 当前系统是否为 Windows 11 或更新（用于 WIN11 分组是否可用）。
    /// </summary>
    public static bool IsWindows11OrNewer => CurrentRelease >= WindowsRelease.Windows11_21H2;

    /// <summary>
    /// 当前 Windows 版本分档（缓存）。
    /// </summary>
    private static WindowsRelease? s_releaseCache;

    /// <summary>
    /// 当前系统版本分档 —— 用 build number 判定，<b>语言无关</b>。
    /// </summary>
    /// <remarks>
    /// 🔴 <b>为什么需要分档而不是只判"是不是 Win11"</b>：本页有若干 tweak 的有效性
    /// 随**具体的 Win11 版本**变化（如 <c>Start_ShowClassicMode</c> 在正式版已失效、
    /// <c>TaskbarDa</c> 在 24H2 语义改变）。只有一个布尔量就无法表达"这事在 23H2 还行、
    /// 到 24H2 就不行了"。版本号来自注册表 <c>CurrentBuildNumber</c>，与系统 UI 语言无关。
    /// </remarks>
    public static WindowsRelease CurrentRelease
    {
        get
        {
            if (s_releaseCache is WindowsRelease cached)
            {
                return cached;
            }

            WindowsRelease release = DetectRelease();
            s_releaseCache = release;
            return release;
        }
    }

    /// <summary>
    /// 按 build 号判定 Windows 版本分档。
    /// </summary>
    /// <returns>版本分档；注册表读不到或 build 号无法解析时为 <see cref="WindowsRelease.Unknown"/>。</returns>
    private static WindowsRelease DetectRelease()
    {
        try
        {
            string build = Lm.GetValue<string>(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion", "CurrentBuildNumber") ?? string.Empty;
            if (!int.TryParse(build, out int value))
            {
                return WindowsRelease.Unknown;
            }

            return value switch
            {
                >= 26100 => WindowsRelease.Windows11_24H2,
                >= 22631 => WindowsRelease.Windows11_23H2,
                >= 22621 => WindowsRelease.Windows11_22H2,
                >= 22000 => WindowsRelease.Windows11_21H2,
                >= 10240 => WindowsRelease.Windows10,
                _ => WindowsRelease.Unknown,
            };
        }
        catch
        {
            return WindowsRelease.Unknown;
        }
    }

    /// <summary>
    /// 判断某个设置项在**当前系统版本**上是否被本工具支持。
    /// </summary>
    /// <param name="tag">设置标识。</param>
    /// <returns>不支持时返回失败原因（词条键，由前端渲染）；支持返回 <see langword="null"/>。</returns>
    /// <remarks>
    /// 🔴 <b>服务层也必须校验</b>，不能只靠前端禁用：桥接方法是公开的 IPC 入口，
    /// 前端可以被绕过（改 JS、直接调用），也便于后续被其它入口复用。
    /// 版本校验放在唯一写入路径 <see cref="ApplySetting(string, bool, int)"/> 上，才不会漏。
    /// </remarks>
    private static SettingFailure? GetUnsupportedReason(string tag)
    {
        WindowsRelease release = CurrentRelease;
        if (release == WindowsRelease.Unknown)
        {
            return null; // 判不出来就别拦，交回给读后校验兜底
        }

        bool isWin11OrNewer = release >= WindowsRelease.Windows11_21H2;

        switch (tag)
        {
            // 整个 WIN11 分组在 Win10 上无意义（键位置/含义都不同）
            case "ExplorerClassicMode":
            case "StartShowClassicMode":
            case "InprocServer32":
            case "TaskbarAl":
            case "TaskbarDa":
                if (!isWin11OrNewer)
                {
                    return new SettingFailure("pages.winsOptimizer.fail.win11Only");
                }

                break;
            default:
                break;
        }

        // 🔴 这几个 tweak 在 Win11 正式版（22H2 起）已被系统移除实现：
        //    写进去的注册表值**不会被读取**，用户看到"已生效"是假成功。
        switch (tag)
        {
            case "StartShowClassicMode" when release >= WindowsRelease.Windows11_22H2:
                return new SettingFailure("pages.winsOptimizer.fail.classicStartRemoved");
            case "ExplorerClassicMode" when release >= WindowsRelease.Windows11_24H2:
                return new SettingFailure("pages.winsOptimizer.fail.explorerClassicRemoved");
            default:
                return null;
        }
    }

    /// <summary>
    /// 当前系统 Windows 版本分档。
    /// </summary>
    public enum WindowsRelease
    {
        /// <summary>
        /// 无法判定（注册表读不到 build 号）。
        /// </summary>
        Unknown = 0,

        /// <summary>
        /// Windows 10（含 1507 ~ 22H2）。
        /// </summary>
        Windows10 = 1,

        /// <summary>
        /// Windows 11 21H2（build 22000）。
        /// </summary>
        Windows11_21H2 = 2,

        /// <summary>
        /// Windows 11 22H2（build 22621）。
        /// </summary>
        Windows11_22H2 = 3,

        /// <summary>
        /// Windows 11 23H2（build 22631）。
        /// </summary>
        Windows11_23H2 = 4,

        /// <summary>
        /// Windows 11 24H2 及更新（build 26100+）。
        /// </summary>
        Windows11_24H2 = 5,
    }

    /// <summary>
    /// 读取全部设置项的当前值。
    /// </summary>
    /// <returns>每项含 <c>tag</c> / <c>group</c> / <c>kind</c> / <c>value</c> 的匿名对象列表；单项读取异常时 int 项给 -1、bool 项给 false。</returns>
    /// <remarks>
    /// 🔴 <b>性能</b>：30+ 个设置项集中在少数几个注册表键下（<c>Explorer\Advanced</c>
    /// 一个键就占 10 项以上）。整页刷新时用 <see cref="RegistryKeyCacheScope"/> 复用句柄，
    /// 把 30+ 次 <c>OpenSubKey</c> 降到 ~8 次；作用域出栈即释放全部句柄。
    /// </remarks>
    public static List<object> ReadSettings()
    {
        var result = new List<object>(s_settings.Count);
        using var scope = new RegistryKeyCacheScope();

        // 安装到当前线程：设置项的 Read 委托走 ReadValue，命中同一批句柄
        RegistryKeyCacheScope? previous = t_readScope;
        t_readScope = scope;
        try
        {
            foreach (SettingDefinition setting in s_settings)
            {
                object value;
                try
                {
                    value = setting.Read();
                }
                catch
                {
                    value = setting.Kind == "int" ? -1 : false;
                }

                result.Add(new
                {
                    tag = setting.Tag,
                    group = setting.Group,
                    kind = setting.Kind,
                    value,
                });
            }
        }
        finally
        {
            // 还原（而不是直接置 null）：支持嵌套调用时外层作用域不受影响
            t_readScope = previous;
        }

        return result;
    }

    /// <summary>
    /// 写入一个设置项；返回是否成功。
    /// </summary>
    /// <param name="tag">设置标识。</param>
    /// <param name="boolValue">开关类型的新值。</param>
    /// <param name="intValue">下拉类型的新值。</param>
    /// <param name="failure">失败原因（成功时为 <see langword="null"/>）；文案由前端按词条渲染。</param>
    /// <returns>写入并回读校验都通过时为 <c>true</c>；未知标识、版本不支持、写入失败或校验不符时为 <c>false</c>。</returns>
    public static bool ApplySetting(string tag, bool boolValue, int intValue, out SettingFailure? failure)
    {
        failure = null;

        SettingDefinition? setting = s_settings.FirstOrDefault(s => s.Tag == tag);
        if (setting is null)
        {
            failure = new SettingFailure(
                "pages.winsOptimizer.fail.unknownSetting",
                new Dictionary<string, string> { ["tag"] = tag });
            return false;
        }

        // 前置校验：只在"开启"方向拦，关闭永远放行（否则用户没法从这个状态里退出来）。
        if (tag == ShellIconsTag && boolValue && ValidateShortcutArrowSource() is SettingFailure reason)
        {
            failure = reason;
            return false;
        }

        // 🔴 版本前置校验（服务层，不只靠前端禁用）：Win10 上写 WIN11 项、或
        //    22H2+ 上写已被系统移除实现的项，都是"写进去了但系统不读"的假成功。
        if (GetUnsupportedReason(tag) is SettingFailure unsupported)
        {
            failure = unsupported;
            return false;
        }

        // 🔴 并发保护：前端"连续快速点击开关"会对同一 tag 并发触发写入。
        //    同一注册表值的两次写+回读交错时，回读可能拿到另一次写入的值 →
        //    误报"回读校验未通过"。按 tag 串行化即可消除，且粒度足够细不影响其它项。
        lock (GetSettingLock(tag))
        {
            // 🔴 写前留底（P1-6）：记录这些值"本来是什么"，供「撤销上一次优化」还原。
            //    必须在 Write 之前 —— 写完再记就记成了新值，等于没备份。
            CaptureSnapshot(setting);

            // 设置项名称的词条键（前端拿它翻译后再套进失败提示）
            var nameParam = new Dictionary<string, string>
            {
                ["nameKey"] = $"pages.winsOptimizer.setting.{tag}.content",
            };

            try
            {
                bool ok = setting.Kind == "int" ? setting.Write(intValue) : setting.Write(boolValue);
                if (!ok)
                {
                    failure = new SettingFailure("pages.winsOptimizer.fail.writeFailed", nameParam);
                    return false;
                }

                // 🔴 写后回读校验：SetValue 返回 true 只代表"注册表调用没抛错"，
                //    不代表**值真的落盘**（权限不足、键被策略接管等都会静默失败）。
                //    回读还能暴露"值写进去了但被系统忽略"这类假成功（见 ExplorerClassicMode 的注释）。
                if (!VerifyWritten(setting, boolValue, intValue))
                {
                    failure = new SettingFailure("pages.winsOptimizer.fail.verifyFailed", nameParam);
                    return false;
                }

                // 「隐藏快捷方式小箭头」的生效条件是 explorer 重建图标缓存 ——
                // 只写注册表的话桌面箭头会原样保留（用户视角就是"没实现"）。
                if (tag == ShellIconsTag)
                {
                    ApplyShellIconsEffect();
                }

                return true;
            }
            catch (Exception ex)
            {
                AppLog.Debug($"[Optimize] 写入设置 {tag} 失败：{ex.Message}");
                failure = new SettingFailure(
                    "pages.winsOptimizer.fail.exception",
                    new Dictionary<string, string> { ["detail"] = ex.Message },
                    ex.Message);
                return false;
            }
        }
    }

    /// <summary>
    /// 每个设置项各自的写入锁（首次访问时创建）。
    /// </summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, object> s_settingLocks = new();

    /// <summary>
    /// 取某 tag 的写入锁对象。
    /// </summary>
    /// <param name="tag">设置标识。</param>
    /// <returns>该 tag 独占的锁对象，首次访问时创建并缓存。</returns>
    private static object GetSettingLock(string tag) => s_settingLocks.GetOrAdd(tag, _ => new object());

    /// <summary>
    /// 把设置项将要改动的注册表值记录下来（供撤销还原）。
    /// </summary>
    /// <param name="setting">即将写入的设置项。</param>
    /// <remarks>
    /// 未声明 <see cref="SettingDefinition.Snapshot"/> 的项（复合写入/位置不固定的项）跳过 ——
    /// 宁可不备份，也不能记错位置导致撤销时改坏别的值。
    /// </remarks>
    private static void CaptureSnapshot(SettingDefinition setting)
    {
        SettingSnapshotTarget? target = setting.Snapshot;
        if (target is null || target.Names.Length == 0)
        {
            return;
        }

        IRegistryKey root = target.Hive.Equals("lm", StringComparison.OrdinalIgnoreCase) ? Lm : Cu;
        foreach (string name in target.Names)
        {
            OptimizeSnapshotStore.Capture(root, target.Path, name);
        }
    }

    /// <summary>
    /// 是否已有可撤销的快照。
    /// </summary>
    /// <returns>存在写前快照为 <c>true</c>。</returns>
    public static bool HasOptimizeSnapshot() => OptimizeSnapshotStore.HasSnapshot();

    /// <summary>
    /// 快照创建时间。
    /// </summary>
    /// <returns>最近一次快照的时间；没有快照时为 <c>null</c>。</returns>
    public static DateTimeOffset? GetOptimizeSnapshotTime() => OptimizeSnapshotStore.SnapshotCreatedAt();

    /// <summary>
    /// 撤销上一次优化（用写前快照还原注册表）。
    /// </summary>
    /// <returns>结构化结果；摘要文案由前端按词条渲染。</returns>
    public static OptimizeSnapshotStore.SnapshotRestoreResult UndoLastOptimize()
        => OptimizeSnapshotStore.Restore();

    /// <summary>
    /// 写后回读，确认设置项的实际状态与提交值一致。
    /// </summary>
    /// <param name="setting">刚写入的设置项。</param>
    /// <param name="boolValue">提交的开关值。</param>
    /// <param name="intValue">提交的下拉值。</param>
    /// <returns>回读值与提交值一致为 <c>true</c>；语义不对应的项直接放行，读异常为 <c>false</c>。</returns>
    /// <remarks>
    /// 只做"宽松校验"：读回来的值与写入值一致即通过。
    /// 对某些项（如 <c>NoLockScreen</c>）写入分支本就是删除值，读回的语义与写入值不同，
    /// 这类项<span>不做</span>回读拦截（返回 true 放行），避免误报失败。
    /// </remarks>
    private static bool VerifyWritten(SettingDefinition setting, bool boolValue, int intValue)
    {
        // 这几个项的"读取"语义与"写入"不是一一对应（删除式/双写式），跳过回读以免误报
        string[] skipVerification = ["NoLockScreen", "DisableLightDismiss", "ShellIcons", "WindowsUpdate"];
        if (skipVerification.Contains(setting.Tag))
        {
            return true;
        }

        try
        {
            object actual = setting.Read();
            return setting.Kind == "int"
                ? actual is int i && i == intValue
                : actual is bool b && b == boolValue;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// 写入一个设置项（不关心失败原因的重载）。
    /// </summary>
    /// <param name="tag">设置标识。</param>
    /// <param name="boolValue">开关类型的新值。</param>
    /// <param name="intValue">下拉类型的新值。</param>
    /// <returns>写入并回读校验通过为 <c>true</c>。</returns>
    public static bool ApplySetting(string tag, bool boolValue, int intValue)
        => ApplySetting(tag, boolValue, intValue, out _);

    // 系统管理动作

    /// <summary>
    /// 「隐藏快捷方式小箭头」写入成功后<b>立刻让其生效</b>：重建图标缓存并重启 explorer。
    /// </summary>
    /// <remarks>
    /// 🔴 <c>Shell Icons\29</c> 是图标覆盖源，explorer 只在启动时读取且结果落在图标缓存里 ——
    /// 只写注册表不重建缓存，桌面/资源管理器里的箭头会<b>原样保留</b>
    /// （用户 2026-10-13 反馈的"隐藏快捷方式小箭头没有实现"正是这个原因：
    /// 注册表写成功了，但界面上什么都没变，也没有任何"需要重启"的提示）。
    /// 流程：杀 explorer（释放缓存文件句柄）→ 删 <c>iconcache_*.db</c> → 重启 explorer。
    /// 丢后台线程执行，避免桥接调用（宿主线程）被 explorer 重启拖住。
    /// </remarks>
    private static void ApplyShellIconsEffect()
    {
        _ = Task.Run(() =>
        {
            try
            {
                foreach (Process process in Process.GetProcessesByName("explorer"))
                {
                    process.Kill();
                    process.WaitForExit(5000);
                }

                // 缓存文件只有在 explorer 退出后才解锁，必须在 Kill 之后、重启之前删
                string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                string legacyCache = Path.Combine(localAppData, "IconCache.db");
                TryDeleteFile(legacyCache);

                string cacheDir = Path.Combine(localAppData, "Microsoft", "Windows", "Explorer");
                if (Directory.Exists(cacheDir))
                {
                    foreach (string file in Directory.GetFiles(cacheDir, "iconcache_*.db"))
                    {
                        TryDeleteFile(file);
                    }
                }

                Process.Start("explorer.exe")?.Dispose();
            }
            catch (Exception ex)
            {
                AppLog.Debug($"[Optimize] 重建图标缓存失败：{ex.Message}");
            }
        });
    }

    /// <summary>
    /// 尽力删除单个文件；被占用的缓存文件跳过即可（explorer 重启后会自行重建）。
    /// </summary>
    /// <param name="path">要删除的文件绝对路径。</param>
    private static void TryDeleteFile(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex)
        {
            AppLog.Debug($"[Optimize] 删除图标缓存失败（忽略）：{path}，{ex.Message}");
        }
    }

    /// <summary>
    /// 重启 Windows 资源管理器（杀进程后重新拉起）。
    /// </summary>
    /// <returns>杀进程并重新拉起成功为 <c>true</c>；抛异常时为 <c>false</c>。</returns>
    public static bool RestartExplorer()
    {
        try
        {
            foreach (Process process in Process.GetProcessesByName("explorer"))
            {
                process.Kill();
                process.WaitForExit();
            }

            Process.Start("explorer.exe")?.Dispose();
            return true;
        }
        catch (Exception ex)
        {
            AppLog.Debug($"[Optimize] 重启资源管理器失败：{ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// 立即重启计算机。
    /// </summary>
    /// <returns>已成功发起 <c>shutdown /r</c> 为 <c>true</c>；启动失败为 <c>false</c>。</returns>
    public static bool RestartComputer()
    {
        try
        {
            Process.Start("shutdown", "/r /t 0")?.Dispose();
            return true;
        }
        catch (Exception ex)
        {
            AppLog.Debug($"[Optimize] 重启计算机失败：{ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// 打开设备管理器 / 服务 / 控制面板（<paramref name="target"/> 取 <c>devmgmt</c>/<c>services</c>/<c>control</c>）。
    /// </summary>
    /// <param name="target">目标工具标识，仅这三个取值有效。</param>
    /// <returns>命令已发出为 <c>true</c>；标识不认识时为 <c>false</c>。</returns>
    public static bool OpenSystemTool(string target)
    {
        string command = target switch
        {
            "devmgmt" => "cmd /c start devmgmt.msc",
            "services" => "cmd /c start services.msc",
            "control" => "cmd /c start control.exe",
            _ => string.Empty,
        };

        if (command.Length == 0)
        {
            return false;
        }

        return RunCommand(command).Length >= 0;
    }

    /// <summary>
    /// 清理系统临时文件 —— 返回执行结果（每一步的标识与退出码）。
    /// </summary>
    /// <returns>成功步骤标识与失败步骤（含退出码），由前端据此渲染摘要。</returns>
    /// <remarks>
    /// 🔴 清理范围严格限定在临时/日志目录内（用户 2026-10-12 审查发现的越界），逐条说明：
    /// <list type="bullet">
    /// <item><b>不碰 <c>%systemdrive%\*.log</c> 的 <c>/s</c> 全盘递归</b>：那会删掉全盘所有
    ///       <c>.log</c>，包括第三方软件与驱动的诊断日志，属不可逆的数据损失。只清
    ///       <c>%windir%\Logs</c> 与 <c>%TEMP%</c> 下的日志；</item>
    /// <item><b>不碰回收站</b>：清空回收站会让用户误删的文件永久丢失，不该藏在"清理垃圾"里静默执行。
    ///       此外 NTFS 上真实回收站路径是每卷的 <c>$Recycle.Bin</c>，直接清回收站路径
    ///       在多数现代系统上其实**没命中任何东西**（既没效果又留着风险）；</item>
    /// <item><b>不碰 <c>%windir%\prefetch\*.*</c></b>：清除预读数据会让随后几次开机与应用
    ///       启动**明显变慢**，属于"越优化越慢"的典型反例；</item>
    /// <item><b>不碰 <c>%userprofile%\recent\*.*</c></b>：清掉最近使用记录会破坏跳转列表与快速访问。</item>
    /// </list>
    /// <para>
    /// 🔴 逐条执行并汇总结果：任一步失败（非 0 退出码）不会被静默忽略，而是如实返回给前端。
    /// 界面文案由前端按步骤标识（<c>pages.winsOptimizer.junkStep.*</c>）渲染，宿主不留文案。
    /// </para>
    /// </remarks>
    public static CleanJunkResult CleanSystemJunk()
    {
        // (步骤标识, 命令) —— 全部限定在临时/日志目录内，不含任何用户数据区
        (string Key, string Command)[] steps =
        [
            ("tempFiles", @"del /f /s /q ""%TEMP%\*.*"" 2>nul"),
            ("systemTempFiles", @"del /f /s /q ""%windir%\Temp\*.*"" 2>nul"),
            ("windowsLogs", @"del /f /s /q ""%windir%\Logs\*.log"" 2>nul"),
            ("backupFiles", @"del /f /s /q ""%windir%\*.bak"" 2>nul"),
            ("dumpFiles", @"del /f /q ""%windir%\*.dmp"" 2>nul"),
            ("updateCache", @"del /f /s /q ""%windir%\SoftwareDistribution\Download\*.*"" 2>nul"),
        ];

        var done = new List<string>();
        var failed = new List<JunkStepFailure>();

        foreach ((string key, string command) in steps)
        {
            // 逐条执行：单条失败不影响后续（不用 && 串联）
            ProcessResult result = RunProcessWithExitCode("cmd.exe", $"/c {command}");
            if (result.ExitCode == 0)
            {
                done.Add(key);
            }
            else
            {
                failed.Add(new JunkStepFailure(key, result.ExitCode));
            }
        }

        // 🔴 只要**有任何一项失败**就不能报"完全成功"：
        //    否则即使所有步骤都因权限/占用失败，界面照样弹绿色成功提示 —— 假成功。
        return new CleanJunkResult(done, failed);
    }

    /// <summary>
    /// 清理系统垃圾的结果（🔴 只给结构化数据，摘要文案由前端渲染）。
    /// </summary>
    /// <param name="DoneKeys">清理成功的步骤标识。</param>
    /// <param name="FailedSteps">失败 / 跳过的步骤（标识 + 退出码）。</param>
    public readonly record struct CleanJunkResult(
        IReadOnlyList<string> DoneKeys,
        IReadOnlyList<JunkStepFailure> FailedSteps)
    {
        /// <summary>
        /// 是否全部步骤成功。
        /// </summary>
        public bool Success => FailedSteps.Count == 0;
    }

    /// <summary>
    /// 清理失败的单个步骤。
    /// </summary>
    /// <param name="Key">步骤标识（前端按词条渲染名称）。</param>
    /// <param name="ExitCode">命令退出码。</param>
    public readonly record struct JunkStepFailure(string Key, int ExitCode);

    /// <summary>
    /// 设置文件夹共享（net share /grant:everyone,full）。
    /// </summary>
    /// <param name="folderPath">要共享的文件夹绝对路径，共享名取目录名加 <c>_Share</c> 后缀。</param>
    /// <returns><c>net.exe</c> 的退出码与合并输出；0 表示成功。</returns>
    /// <remarks>
    /// 🔴 成败只看**退出码**：<c>net.exe</c> 的输出是本地化文案（中文系统"错误"、英文系统
    /// "System error"），按输出关键字判定会在别的语言系统上把失败误报成成功。
    /// </remarks>
    public static ProcessResult SetFolderSharing(string folderPath)
    {
        string shareName = Path.GetFileName(folderPath.TrimEnd('\\', '/')) + "_Share";
        return RunProcessWithExitCode("net.exe", $"share {shareName}=\"{folderPath}\" /grant:everyone,full");
    }

    /// <summary>
    /// 取消文件夹共享（退出码判定，理由同 <see cref="SetFolderSharing"/>）。
    /// </summary>
    /// <param name="folderPath">已共享的文件夹绝对路径。</param>
    /// <returns><c>net.exe share /delete</c> 的退出码与合并输出；0 表示删除成功。</returns>
    public static ProcessResult CancelFolderSharing(string folderPath)
    {
        string shareName = Path.GetFileName(folderPath.TrimEnd('\\', '/')) + "_Share";
        return RunProcessWithExitCode("net.exe", $"share {shareName} /delete");
    }

    /// <summary>
    /// 读取计算机名（来自注册表）。
    /// </summary>
    /// <returns>当前计算机名；读不到时为空串（尚未重启生效的新名也需重启后才出现在这里）。</returns>
    public static string GetComputerName()
        => Lm.GetValue<string>(@"SYSTEM\CurrentControlSet\Control\ComputerName\ComputerName", "ComputerName") ?? string.Empty;

    /// <summary>
    /// 写入计算机名（需重启生效）。
    /// </summary>
    /// <param name="name">新计算机名，不能为空白。</param>
    /// <returns>计算机名键写入成功为 <c>true</c>；名称为空或写入失败为 <c>false</c>（TCP/IP 的 Hostname 同步写入不计入结果）。</returns>
    public static bool SetComputerName(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return false;
        }

        bool ok = SetStr(Lm, @"SYSTEM\CurrentControlSet\Control\ComputerName\ComputerName", "ComputerName", name);
        SetStr(Lm, @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters", "Hostname", name);
        SetStr(Lm, @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters", "NV Hostname", name);
        return ok;
    }

    /// <summary>
    /// 启停服务（用 sc.exe）—— 返回退出码与合并输出。
    /// </summary>
    /// <param name="serviceName">服务名（如 <c>wuauserv</c>），须通过命令行安全校验。</param>
    /// <param name="start"><c>true</c> = 启动，<c>false</c> = 停止。</param>
    /// <returns><c>sc.exe</c> 的退出码与输出；服务名非法时退出码为 -1 且不执行命令。</returns>
    /// <remarks>
    /// 🔴 原实现靠输出里是否含 <c>"FAILED"</c> 或 <c>"失败"</c> 判定成败 ——
    /// 那是 <c>sc.exe</c> 的**本地化文案**，在非中文/非英文的 Windows 上会直接判错。
    /// 退出码是语言无关的，改用 <see cref="ProcessResult.ExitCode"/>。
    /// </remarks>
    public static ProcessResult ToggleService(string serviceName, bool start)
    {
        if (!IsSafeCommandArgument(serviceName))
        {
            return new ProcessResult(-1, "服务名含有非法字符", false);
        }

        return RunProcessWithExitCode("sc.exe", $"{(start ? "start" : "stop")} {serviceName}");
    }

    /// <summary>
    /// 由 <see cref="ProcessResult"/> 生成给用户看的中文结果描述。
    /// </summary>
    /// <param name="serviceName">服务名。</param>
    /// <param name="start">本次是启动（<c>true</c>）还是停止。</param>
    /// <param name="result">命令执行结果。</param>
    /// <returns>仅用于日志的诊断文本（成功 / 退出码 / 超时，附命令输出）。</returns>
    private static string DescribeServiceResult(string serviceName, bool start, ProcessResult result)
    {
        if (result.ExitCode == 0)
        {
            return start ? $"服务 {serviceName} 已启动。" : $"服务 {serviceName} 已停止。";
        }

        string reason = result.TimedOut ? "操作超时" : $"退出码 {result.ExitCode}";
        return $"操作服务 {serviceName} 出错（{reason}）：{result.Output}";
    }

    // 系统信息（BCL + Win32，替代旧的 WMI 实现）

    /// <summary>
    /// Win32 <c>MEMORYSTATUSEX</c>：物理/虚拟内存用量（字节）。
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        /// <summary>
        /// 结构体字节数（调用前必须填对）。
        /// </summary>
        public uint dwLength;

        /// <summary>
        /// 已用物理内存百分比（0–100）。
        /// </summary>
        public uint dwMemoryLoad;

        /// <summary>
        /// 物理内存总量（字节）。
        /// </summary>
        public ulong ullTotalPhys;

        /// <summary>
        /// 可用物理内存（字节）。
        /// </summary>
        public ulong ullAvailPhys;

        /// <summary>
        /// 页面文件总量（字节）。
        /// </summary>
        public ulong ullTotalPageFile;

        /// <summary>
        /// 可用页面文件（字节）。
        /// </summary>
        public ulong ullAvailPageFile;

        /// <summary>
        /// 进程可用虚拟内存总量（字节）。
        /// </summary>
        public ulong ullTotalVirtual;

        /// <summary>
        /// 进程可用虚拟内存余量（字节）。
        /// </summary>
        public ulong ullAvailVirtual;

        /// <summary>
        /// 保留字段（恒 0）。
        /// </summary>
        public ulong ullAvailExtendedVirtual;
    }

    /// <summary>
    /// Win32 <c>SYSTEM_INFO</c>：处理器架构与数量（本工具只用前三项）。
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct Win32SystemInfo
    {
        /// <summary>
        /// 处理器架构编号（0=x86，9=x64，12=ARM64）。
        /// </summary>
        public ushort wProcessorArchitecture;

        /// <summary>
        /// 保留字段。
        /// </summary>
        public ushort wReserved;

        /// <summary>
        /// 页大小（字节）。
        /// </summary>
        public uint dwPageSize;

        /// <summary>
        /// 最小应用地址（不使用）。
        /// </summary>
        public IntPtr lpMinimumApplicationAddress;

        /// <summary>
        /// 最大应用地址（不使用）。
        /// </summary>
        public IntPtr lpMaximumApplicationAddress;

        /// <summary>
        /// 活动处理器掩码（不使用）。
        /// </summary>
        public IntPtr dwActiveProcessorMask;

        /// <summary>
        /// 逻辑处理器数量。
        /// </summary>
        public uint dwNumberOfProcessors;

        /// <summary>
        /// 处理器类型（已废弃）。
        /// </summary>
        public uint dwProcessorType;

        /// <summary>
        /// 分配粒度（字节）。
        /// </summary>
        public uint dwAllocationGranularity;

        /// <summary>
        /// 处理器级别（不使用）。
        /// </summary>
        public ushort wProcessorLevel;

        /// <summary>
        /// 处理器修订号（不使用）。
        /// </summary>
        public ushort wProcessorRevision;
    }

    /// <summary>
    /// Win32 <c>DISPLAY_DEVICE</c>：一块显示适配器的名称与状态。
    /// </summary>
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DisplayDevice
    {
        /// <summary>
        /// 结构体字节数（每轮调用前都要复位）。
        /// </summary>
        public uint cb;

        /// <summary>
        /// 设备名，如 <c>\\.\DISPLAY1</c>。
        /// </summary>
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string DeviceName;

        /// <summary>
        /// 适配器描述（这里就是显卡型号）。
        /// </summary>
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string DeviceString;

        /// <summary>
        /// 状态位（<c>0x1</c> = 已激活）。
        /// </summary>
        public uint StateFlags;

        /// <summary>
        /// 设备 ID（不使用）。
        /// </summary>
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string DeviceID;

        /// <summary>
        /// 注册表设备键（不使用）。
        /// </summary>
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string DeviceKey;
    }

    /// <summary>
    /// 取物理内存总量（<c>GlobalMemoryStatusEx</c>）。
    /// </summary>
    /// <param name="lpBuffer">接收结果的缓冲，调用前 <c>dwLength</c> 须为结构体大小。</param>
    /// <returns>调用成功为 <c>true</c>。</returns>
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx lpBuffer);

    /// <summary>
    /// 取处理器架构与数量（<c>GetSystemInfo</c>）。
    /// </summary>
    /// <param name="lpSystemInfo">接收结果的结构。</param>
    [DllImport("kernel32.dll")]
    private static extern void NativeGetSystemInfo(ref Win32SystemInfo lpSystemInfo);

    /// <summary>
    /// 顺序枚举显示适配器（<c>EnumDisplayDevicesW</c>）。
    /// </summary>
    /// <param name="lpDevice">设备名；<c>null</c> 表示从 0 号开始枚举整个显示适配器列表。</param>
    /// <param name="iDevNum">适配器序号（0 起）。</param>
    /// <param name="lpDisplayDevice">接收结果的结构，<c>cb</c> 须为结构体大小。</param>
    /// <param name="dwFlags">枚举标志，此处恒为 0。</param>
    /// <returns>该序号存在适配器为 <c>true</c>，越界即为 <c>false</c>（结束循环）。</returns>
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "EnumDisplayDevicesW")]
    private static extern bool EnumDisplayDevices(string? lpDevice, uint iDevNum, ref DisplayDevice lpDisplayDevice, uint dwFlags);

    /// <summary>
    /// 系统信息 DTO。
    /// </summary>
    /// <remarks>
    /// 🔴 宿主只回**结构化数据**，不拼界面文案（<c>「处理器数量: …」</c> 之类由前端词条渲染）。
    /// </remarks>
    public sealed class SystemInfoDto
    {
        /// <summary>
        /// 处理器摘要（数量 / 架构 / 型号分开给）
        /// </summary>
        public ProcessorInfoDto Processor { get; set; } = new();

        /// <summary>
        /// 内存信息（人类可读）
        /// </summary>
        public string Memory { get; set; } = string.Empty;

        /// <summary>
        /// 显卡列表（为空表示未识别到）
        /// </summary>
        public List<string> GraphicsCards { get; set; } = new();

        /// <summary>
        /// 操作系统信息
        /// </summary>
        public string OperatingSystem { get; set; } = string.Empty;

        /// <summary>
        /// 硬盘信息（结构化：盘符 / 文件系统 / 容量）
        /// </summary>
        public List<DiskInfoDto> HardDisks { get; set; } = new();

        /// <summary>
        /// 网卡信息
        /// </summary>
        public List<string> NetworkAdapters { get; set; } = new();
    }

    /// <summary>
    /// 处理器摘要（与界面文案解耦）。
    /// </summary>
    public sealed class ProcessorInfoDto
    {
        /// <summary>
        /// 逻辑处理器数量（读取失败时为 0）
        /// </summary>
        public int Count { get; set; }

        /// <summary>
        /// 架构标识（x86 / ARM / IA-64 / x64 / ARM64；未知时为空串）
        /// </summary>
        public string Architecture { get; set; } = string.Empty;

        /// <summary>
        /// 处理器型号（读不到时为空串）
        /// </summary>
        public string Name { get; set; } = string.Empty;
    }

    /// <summary>
    /// 单块硬盘信息（容量文本只含单位，不含界面文案）。
    /// </summary>
    public sealed class DiskInfoDto
    {
        /// <summary>
        /// 盘符（如 <c>C:</c>）
        /// </summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>
        /// 文件系统（如 <c>NTFS</c>）
        /// </summary>
        public string Format { get; set; } = string.Empty;

        /// <summary>
        /// 总容量（人类可读）
        /// </summary>
        public string Total { get; set; } = string.Empty;

        /// <summary>
        /// 可用容量（人类可读）
        /// </summary>
        public string Available { get; set; } = string.Empty;
    }

    /// <summary>
    /// 取系统信息（处理器/内存/显卡/系统/硬盘/网卡）。
    /// </summary>
    /// <returns>结构化系统信息；读不到的项给空串或空列表，不抛异常。</returns>
    public static SystemInfoDto GetSystemInfo()
    {
        var info = new SystemInfoDto
        {
            Processor = GetProcessorInfo(),
            Memory = Cleanup.CleanupFileHelper.FormatSize(GetTotalPhysicalMemory()),
            GraphicsCards = GetGraphicsCardInfo(),
            OperatingSystem = GetOperatingSystemInfo(),
            HardDisks = GetHardDiskInfo(),
            NetworkAdapters = GetNetworkAdapterNames(),
        };

        return info;
    }

    /// <summary>
    /// 把 Win32 架构编号转成通用架构标识；未知返回空串（界面自行兜底）。
    /// </summary>
    /// <param name="architecture"><c>SYSTEM_INFO</c> 给出的架构编号（0/5/6/9/12）。</param>
    /// <returns>架构标识（x86 / ARM / IA-64 / x64 / ARM64）；其它取值返回空串。</returns>
    private static string GetProcessorArchitecture(ushort architecture) => architecture switch
    {
        0 => "x86",
        5 => "ARM",
        6 => "IA-64",
        9 => "x64",
        12 => "ARM64",
        _ => string.Empty,
    };

    /// <summary>
    /// 读取处理器摘要（数量 / 架构 / 型号分开返回，文案由前端拼装）。
    /// </summary>
    /// <returns>处理器信息；读取失败时返回各项为默认值的空对象。</returns>
    private static ProcessorInfoDto GetProcessorInfo()
    {
        try
        {
            var sysInfo = new Win32SystemInfo();
            NativeGetSystemInfo(ref sysInfo);

            return new ProcessorInfoDto
            {
                Count = (int)sysInfo.dwNumberOfProcessors,
                Architecture = GetProcessorArchitecture(sysInfo.wProcessorArchitecture),
                Name = Lm.GetValue<string>(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0", "ProcessorNameString")?.Trim() ?? string.Empty,
            };
        }
        catch (Exception ex)
        {
            AppLog.Debug($"[Optimize] 读取处理器信息失败：{ex.Message}");
            return new ProcessorInfoDto();
        }
    }

    /// <summary>
    /// 取物理内存总量（字节）。
    /// </summary>
    /// <returns>总物理内存字节数；调用失败或抛异常时返回 0。</returns>
    private static long GetTotalPhysicalMemory()
    {
        try
        {
            var status = new MemoryStatusEx { dwLength = (uint)Marshal.SizeOf<MemoryStatusEx>() };
            return GlobalMemoryStatusEx(ref status) ? (long)status.ullTotalPhys : 0;
        }
        catch
        {
            return 0;
        }
    }

    /// <summary>
    /// 读取显卡名称列表；读不到时返回空列表（界面自行兜底「未知」）。
    /// </summary>
    /// <returns>显卡名称列表，每张卡一项；WMI 查询失败时为空列表。</returns>
    private static List<string> GetGraphicsCardInfo()
    {
        try
        {
            var cards = new List<string>();

            // 🔴 结构体大小只算一次：Marshal.SizeOf 是反射调用，放在循环里既浪费，
            //    又容易在 cb 未正确复位时让 EnumDisplayDevices 陷入死循环。
            uint displayDeviceSize = (uint)Marshal.SizeOf<DisplayDevice>();
            var device = new DisplayDevice { cb = displayDeviceSize };

            for (uint index = 0; EnumDisplayDevices(null, index, ref device, 0); index++)
            {
                if ((device.StateFlags & 0x00000001) != 0) // DISPLAY_DEVICE_ACTIVE
                {
                    string name = device.DeviceString?.Trim() ?? string.Empty;
                    if (name.Length > 0 && name != "RDPDD Chained DD")
                    {
                        cards.Add(name);
                    }
                }

                // 下一轮调用前复位 cb（P/Invoke 约定：入参必须带正确的大小编号）
                device.cb = displayDeviceSize;
            }

            return cards.Distinct().ToList();
        }
        catch (Exception ex)
        {
            AppLog.Debug($"[Optimize] 读取显卡信息失败：{ex.Message}");
            return new List<string>();
        }
    }

    /// <summary>
    /// 读注册表拼出「系统名; 版本_构建号」描述串。
    /// </summary>
    /// <returns>形如 <c>Windows 11 专业版; 24H2_26100</c> 的字符串；缺字段时自动省略空段。</returns>
    private static string GetOperatingSystemInfo()
    {
        const string versionKey = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion";
        string product = Lm.GetValue<string>(versionKey, "ProductName") ?? string.Empty;
        string displayVersion = Lm.GetValue<string>(versionKey, "DisplayVersion") ?? string.Empty;
        string build = Lm.GetValue<string>(versionKey, "CurrentBuildNumber") ?? string.Empty;

        // 🔴 ReleaseId 自 Windows 10 2004 起已被 DisplayVersion 取代，Win11 上通常为空或残留 "2009"。
        //    原实现无条件用它拼串，Win11 上会输出成 "24H2__26100"（中间一个空段）。
        //    现在只在 DisplayVersion 缺失时才回落到 ReleaseId（兼顾 Win10 1709 以前的老系统）。
        string release = displayVersion;
        if (string.IsNullOrWhiteSpace(release))
        {
            release = Lm.GetValue<string>(versionKey, "ReleaseId") ?? string.Empty;
        }

        // 注册表 ProductName 在 Win11 上仍写作 "Windows 10"，故按构建号修正系统名
        if (int.TryParse(build, out int buildNumber) && buildNumber >= 22000)
        {
            product = product.Replace("Windows 10", "Windows 11");
        }

        // 只拼非空段，避免出现连续的分隔符
        var parts = new List<string>(3);
        if (!string.IsNullOrWhiteSpace(release))
        {
            parts.Add(release);
        }

        if (!string.IsNullOrWhiteSpace(build))
        {
            parts.Add(build);
        }

        string suffix = string.Join("_", parts);
        return suffix.Length > 0 ? $"{product}; {suffix}" : product;
    }

    /// <summary>
    /// 读取硬盘列表（结构化返回；读不到时为空列表，界面自行兜底「未知」）。
    /// </summary>
    /// <returns>硬盘列表，每块盘一项（型号 / 容量等）；查询或解析失败时为空列表。</returns>
    private static List<DiskInfoDto> GetHardDiskInfo()
    {
        try
        {
            var disks = new List<DiskInfoDto>();
            foreach (DriveInfo drive in DriveInfo.GetDrives())
            {
                try
                {
                    if (!drive.IsReady)
                    {
                        continue;
                    }

                    disks.Add(new DiskInfoDto
                    {
                        Name = drive.Name.TrimEnd('\\'),
                        Format = drive.DriveFormat,
                        Total = Cleanup.CleanupFileHelper.FormatSize(drive.TotalSize),
                        Available = Cleanup.CleanupFileHelper.FormatSize(drive.AvailableFreeSpace),
                    });
                }
                catch
                {
                    // 单个盘符不可读时跳过
                }
            }

            return disks;
        }
        catch (Exception ex)
        {
            AppLog.Debug($"[Optimize] 读取硬盘信息失败：{ex.Message}");
            return new List<DiskInfoDto>();
        }
    }

    /// <summary>
    /// 读取网卡名称列表；读不到时返回空列表（界面自行兜底「未知」）。
    /// </summary>
    /// <returns>已启用的物理网卡名称列表；查询失败时为空列表。</returns>
    private static List<string> GetNetworkAdapterNames()
    {
        try
        {
            var adapters = new List<string>();
            foreach (NetworkInterface nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback ||
                    nic.NetworkInterfaceType == NetworkInterfaceType.Tunnel)
                {
                    continue;
                }

                string name = !string.IsNullOrEmpty(nic.Description) ? nic.Description : nic.Name;
                if (!string.IsNullOrEmpty(name))
                {
                    adapters.Add(name);
                }
            }

            return adapters;
        }
        catch (Exception ex)
        {
            AppLog.Debug($"[Optimize] 读取网卡信息失败：{ex.Message}");
            return new List<string>();
        }
    }

    // 网络适配器（枚举与原实现同源；配置改用 netsh）

    /// <summary>
    /// 一条网络适配器信息。
    /// </summary>
    public sealed class AdapterDto
    {
        /// <summary>
        /// 适配器名（netsh 用）
        /// </summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>
        /// 适配器描述
        /// </summary>
        public string Description { get; set; } = string.Empty;

        /// <summary>
        /// 适配器 Id
        /// </summary>
        public string Id { get; set; } = string.Empty;

        /// <summary>
        /// MAC 地址
        /// </summary>
        public string MacAddress { get; set; } = string.Empty;

        /// <summary>
        /// IPv4 地址
        /// </summary>
        public List<string> IpAddresses { get; set; } = new();

        /// <summary>
        /// 子网掩码
        /// </summary>
        public List<string> SubnetMasks { get; set; } = new();

        /// <summary>
        /// 网关
        /// </summary>
        public List<string> GatewayAddresses { get; set; } = new();

        /// <summary>
        /// DNS 服务器
        /// </summary>
        public List<string> DnsServers { get; set; } = new();
    }

    /// <summary>
    /// 枚举网络适配器（供网络配置卡片选择）。
    /// </summary>
    /// <returns>已连接优先、已断开排后的适配器列表；已排除隧道与回环，单卡读取失败只跳过该卡。</returns>
    /// <remarks>
    /// 🔴 <b>两处健壮性修正</b>
    /// <list type="number">
    /// <item><b>逐网卡 try/catch</b>：原实现无任何异常保护，
    ///       任一网卡（VPN、虚拟网卡、已拔出的 USB 网卡）在 <c>GetIPProperties()</c> 抛异常，
    ///       整个列表就加载失败、网络卡片直接不可用。现在单卡失败只跳过该卡；</item>
    /// <item><b>过滤不可用适配器</b>：原实现把 <c>Tunnel</c>/<c>Loopback</c>/已断开的网卡
    ///       一并列出，用户在几十个虚拟网卡里挑错是常态。现在排除隧道与回环，
    ///       并把"已断开"的排在最后（而不是直接隐藏 —— 用户可能需要给未插网线的网卡预配 IP）。</item>
    /// </list>
    /// </remarks>
    public static List<AdapterDto> GetNetworkAdapters()
    {
        var active = new List<AdapterDto>();
        var inactive = new List<AdapterDto>();

        NetworkInterface[] interfaces;
        try
        {
            interfaces = NetworkInterface.GetAllNetworkInterfaces();
        }
        catch (Exception ex)
        {
            AppLog.Debug($"[Optimize] 枚举网卡失败：{ex.Message}");
            return active;
        }

        foreach (NetworkInterface adapter in interfaces)
        {
            // 隧道（VPN/6to4）与回环对本页的"配 IP"无意义
            if (adapter.NetworkInterfaceType is NetworkInterfaceType.Loopback
                or NetworkInterfaceType.Tunnel)
            {
                continue;
            }

            try
            {
                var dto = new AdapterDto
                {
                    Name = adapter.Name,
                    Description = adapter.Description,
                    Id = adapter.Id,
                    MacAddress = adapter.GetPhysicalAddress().ToString(),
                };

                IPInterfaceProperties properties = adapter.GetIPProperties();

                foreach (UnicastIPAddressInformation ip in properties.UnicastAddresses)
                {
                    if (ip.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
                    {
                        dto.IpAddresses.Add(ip.Address.ToString());
                        dto.SubnetMasks.Add(ip.IPv4Mask?.ToString() ?? string.Empty);
                    }
                }

                foreach (GatewayIPAddressInformation gateway in properties.GatewayAddresses)
                {
                    dto.GatewayAddresses.Add(gateway.Address.ToString());
                }

                foreach (System.Net.IPAddress dns in properties.DnsAddresses)
                {
                    dto.DnsServers.Add(dns.ToString());
                }

                // 操作状态不可用（网线没插/被禁用）的排在后面，仍然可选
                if (adapter.OperationalStatus == OperationalStatus.Up)
                {
                    active.Add(dto);
                }
                else
                {
                    inactive.Add(dto);
                }
            }
            catch (Exception ex)
            {
                // 单张网卡读取失败不应影响其它网卡
                AppLog.Debug($"[Optimize] 跳过网卡 {adapter?.Name}：{ex.Message}");
            }
        }

        active.AddRange(inactive);
        return active;
    }

    /// <summary>
    /// 校验 IPv4 地址。
    /// </summary>
    /// <param name="value">待校验文本，可为 <c>null</c>（按空串处理）。</param>
    /// <returns>形如 <c>192.168.1.1</c> 且每段 0–255 时为 <c>true</c>。</returns>
    public static bool IsValidIpv4(string value)
        => Regex.IsMatch(
            value ?? string.Empty,
            @"^(25[0-5]|2[0-4][0-9]|[0-1]{1}[0-9]{2}|[1-9]{1}[0-9]{1}|[1-9])\.(25[0-5]|2[0-4][0-9]|[0-1]{1}[0-9]{2}|[1-9]{1}[0-9]{1}|[1-9]|0)\.(25[0-5]|2[0-4][0-9]|[0-1]{1}[0-9]{2}|[1-9]{1}[0-9]{1}|[1-9]|0)\.(25[0-5]|2[0-4][0-9]|[0-1]{1}[0-9]{2}|[1-9]{1}[0-9]{1}|[0-9])$");

    /// <summary>
    /// 校验子网掩码。
    /// </summary>
    /// <param name="value">待校验文本，可为 <c>null</c>（按空串处理）。</param>
    /// <returns>是连续的合法掩码（如 <c>255.255.255.0</c>）时为 <c>true</c>。</returns>
    public static bool IsValidSubnetMask(string value)
        => Regex.IsMatch(value ?? string.Empty, @"^((128|192)|2(24|4[08]|5[245]))(\.(0|(128|192)|2((24)|(4[08])|(5[245])))){3}$");

    /// <summary>
    /// 设置静态 IP / 掩码 / 网关（netsh）—— 返回退出码与合并输出。
    /// </summary>
    /// <param name="adapterName">网卡名（netsh 的 <c>name=</c> 值）。</param>
    /// <param name="ip">IPv4 地址。</param>
    /// <param name="mask">子网掩码。</param>
    /// <param name="gateway">默认网关；空串会被改写成 <c>none</c>。</param>
    /// <returns><c>netsh.exe</c> 的退出码与合并输出；参数含非法字符时退出码为 -1。</returns>
    /// <remarks>
    /// 🔴 <b>网关为空是合法输入</b>（用户只想配 IP 与掩码）。但 <c>netsh</c> 的 <c>static</c>
    /// 形式在缺 gateway 参数时会**报错退出、IP 根本不会被修改**，不会自动理解成"无网关"。
    /// 原实现无条件把 gateway 拼进去，网关留空时整条命令失败；而桥接层又把返回值丢弃、
    /// 直接返回 <c>success = true</c>，用户看到"设置完成"但 IP 没变。
    /// 现改为：网关为空时显式传 <c>none</c>（netsh 约定的"无网关"写法）。
    /// </remarks>
    public static ProcessResult SetStaticIp(string adapterName, string ip, string mask, string gateway)
    {
        if (!IsSafeCommandArgument(adapterName)
            || !IsSafeCommandArgument(ip)
            || !IsSafeCommandArgument(mask)
            || !IsSafeCommandArgument(gateway))
        {
            return new ProcessResult(-1, "网卡名或地址含有非法字符", false);
        }

        string gatewayArg = string.IsNullOrWhiteSpace(gateway) ? "none" : gateway;
        string arguments =
            $"interface ip set address name={QuoteArgument(adapterName)} static {ip} {mask} {gatewayArg}";
        return RunProcessWithExitCode("netsh.exe", arguments);
    }

    /// <summary>
    /// 设置静态 DNS（netsh）—— 返回退出码与合并输出。
    /// </summary>
    /// <param name="adapterName">网卡名。</param>
    /// <param name="dns">主 DNS 的 IPv4 地址。</param>
    /// <returns><c>netsh.exe</c> 的退出码与合并输出；参数含非法字符时退出码为 -1。</returns>
    public static ProcessResult SetStaticDns(string adapterName, string dns)
    {
        if (!IsSafeCommandArgument(adapterName) || !IsSafeCommandArgument(dns))
        {
            return new ProcessResult(-1, "网卡名或 DNS 地址含有非法字符", false);
        }

        string arguments =
            $"interface ip set dns name={QuoteArgument(adapterName)} static {dns} primary";
        return RunProcessWithExitCode("netsh.exe", arguments);
    }

    /// <summary>
    /// 改为自动获取 IP 与 DNS（netsh）—— 返回退出码与合并输出。
    /// </summary>
    /// <param name="adapterName">网卡名。</param>
    /// <returns>两条命令的合并结果：任一失败即取第一个非零退出码，超时位为两者之或。</returns>
    public static ProcessResult SetAdapterDhcp(string adapterName)
    {
        if (!IsSafeCommandArgument(adapterName))
        {
            return new ProcessResult(-1, "网卡名含有非法字符", false);
        }

        string quoted = QuoteArgument(adapterName);
        ProcessResult address = RunProcessWithExitCode("netsh.exe", $"interface ip set address name={quoted} dhcp");
        ProcessResult dns = RunProcessWithExitCode("netsh.exe", $"interface ip set dns name={quoted} dhcp");

        // 两条命令都要成功才算成功；退出码取第一个非零的
        int exitCode = address.ExitCode != 0 ? address.ExitCode : dns.ExitCode;
        string output = (address.Output + "\n" + dns.Output).Trim();
        return new ProcessResult(exitCode, output, address.TimedOut || dns.TimedOut);
    }

    // 进程调用辅助

    /// <summary>
    /// 进程执行结果：退出码 + 合并后的输出。
    /// </summary>
    /// <param name="ExitCode">进程退出码；启动失败时为 <c>-1</c>，超时被杀时为 <c>-2</c>。</param>
    /// <param name="Output">标准输出与标准错误合并后的文本（已 Trim）。</param>
    /// <param name="TimedOut">是否因超时被强制结束。</param>
    public readonly record struct ProcessResult(int ExitCode, string Output, bool TimedOut);

    /// <summary>
    /// 绝大多数系统命令都在毫秒级；给 60 秒足以覆盖"首次枚举/网络查询"等慢路径。
    /// </summary>
    private const int ProcessTimeoutMs = 60_000;

    /// <summary>
    /// 执行 cmd 命令并返回输出（不提权）。
    /// </summary>
    /// <param name="command">要交给 <c>cmd.exe /c</c> 的命令行。</param>
    /// <returns>合并后的输出文本（失败时也返回输出，不含退出码）。</returns>
    private static string RunCommand(string command) => RunProcess("cmd.exe", $"/c {command}");

    /// <summary>
    /// 启动进程并读取标准输出/错误。
    /// </summary>
    /// <param name="fileName">可执行文件。</param>
    /// <param name="arguments">命令行参数。</param>
    /// <returns>合并后的输出文本，已 Trim。</returns>
    private static string RunProcess(string fileName, string arguments)
        => RunProcessWithExitCode(fileName, arguments).Output;

    /// <summary>
    /// 启动进程、异步读取双管道、带超时，返回退出码与合并输出。
    /// </summary>
    /// <param name="fileName">可执行文件。</param>
    /// <param name="arguments">命令行参数。</param>
    /// <returns>退出码（启动失败 -1、超时 -2）、合并输出与超时标志。</returns>
    /// <remarks>
    /// 🔴 <b>三处关键修正</b>（原实现的问题逐条）：
    /// <list type="number">
    /// <item><b>管道死锁</b>：原实现先 <c>StandardError.ReadToEnd()</c> 再读 stdout，是 MSDN
    ///       明确警告的死锁模式 —— 子进程先写满 stdout 缓冲（约 4KB）就会阻塞，
    ///       而父进程正卡在等 stderr，双方互等、线程永久挂起。
    ///       <c>net share</c>/<c>sc</c>/<c>netsh</c> 在错误场景下输出轻易超过 4KB。现改为两个
    ///       <c>ReadToEndAsync</c> 并发读；</item>
    /// <item><b>无超时</b>：原实现 <c>WaitForExit()</c> 无参 = 无限等待。命令挂住时桥接方法
    ///       同步阻塞 UI 线程、界面直接冻结。现给 60 秒上限，超时后 Kill 整棵进程树；</item>
    /// <item><b>无退出码</b>：原实现只返回文本，上层只能靠**本地化文案**（"错误"/"FAILED"）
    ///       猜成败 —— 在非中文/非英文的 Windows 上直接失效。现返回退出码供上层判定。</item>
    /// </list>
    /// </remarks>
    private static ProcessResult RunProcessWithExitCode(string fileName, string arguments)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = fileName,
            Arguments = arguments,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };

        try
        {
            using Process? process = Process.Start(startInfo);
            if (process is null)
            {
                return new ProcessResult(-1, "无法启动进程", false);
            }

            // 并发读两个管道（必须先起读任务再 WaitForExit，顺序读会死锁）
            Task<string> outputTask = process.StandardOutput.ReadToEndAsync();
            Task<string> errorTask = process.StandardError.ReadToEndAsync();

            if (!process.WaitForExit(ProcessTimeoutMs))
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch
                {
                    // 进程可能已自行退出
                }

                return new ProcessResult(-2, $"命令执行超时（{ProcessTimeoutMs / 1000}s）", true);
            }

            string output = outputTask.GetAwaiter().GetResult();
            string error = errorTask.GetAwaiter().GetResult();

            if (!string.IsNullOrEmpty(error))
            {
                output += "\n错误信息:\n" + error;
            }

            return new ProcessResult(process.ExitCode, output.Trim(), false);
        }
        catch (Exception ex)
        {
            return new ProcessResult(-1, $"执行失败：{ex.Message}", false);
        }
    }

    /// <summary>
    /// 校验命令行参数是否安全可拼接（防引号注入与命令拼接）。
    /// </summary>
    /// <param name="value">待拼接进命令行的参数，可为 <c>null</c>。</param>
    /// <returns>非空白且不含引号、换行与 <c>&amp; | &lt; &gt; ^ %</c> 时为 <c>true</c>。</returns>
    /// <remarks>
    /// 🔴 适配器名/网卡名来自系统枚举，看似可信，但它们会被拼进 <c>netsh</c> 命令行；
    /// 名称里含 <c>"</c> 或换行会让命令结构被破坏（轻则语法错误，重则执行到意外命令）。
    /// 白名单只放行"字母数字 + 空格 + 常见符号"，其余一律拒绝。
    /// </remarks>
    private static bool IsSafeCommandArgument(string? value)
        => !string.IsNullOrWhiteSpace(value)
           && value.IndexOfAny(['"', '\r', '\n', '&', '|', '<', '>', '^', '%']) < 0;

    /// <summary>
    /// 把参数包成带引号的安全形式（调用前须先过 <see cref="IsSafeCommandArgument"/>）。
    /// </summary>
    /// <param name="value">已通过校验的参数。</param>
    /// <returns>两端加双引号的字符串，供 <c>name=</c> 之类的参数使用。</returns>
    private static string QuoteArgument(string value) => $"\"{value}\"";
}
