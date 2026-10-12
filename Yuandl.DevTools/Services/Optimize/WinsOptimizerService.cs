using System.Diagnostics;
using System.IO;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Yuandl.DevTools.Services.RegistryWrap;

namespace Yuandl.DevTools.Services.Optimize;

/// <summary>系统优化设置项的分组。</summary>
internal static class OptimizeGroups
{
    /// <summary>开关设置</summary>
    public const string Switch = "switch";

    /// <summary>行为设置</summary>
    public const string Behavior = "behavior";

    /// <summary>WIN11 专有</summary>
    public const string Win11 = "win11";
}

/// <summary>
/// 系统优化设置项定义（读/写各一条委托，表驱动）。
/// </summary>
/// <param name="Tag">标识（与旧 VM 的 <c>Tag</c> 一致）。</param>
/// <param name="Content">复选框/下拉的显示文本（与旧 XAML 一致）。</param>
/// <param name="Tooltip">悬停说明（旧 XAML 的 ToolTip，可为空）。</param>
/// <param name="Group">所属分组。</param>
/// <param name="Kind">取值类型：<c>bool</c> 或 <c>int</c>。</param>
/// <param name="Read">读取当前值。</param>
/// <param name="Write">写入值（下拉传 int，开关传 bool），返回是否成功。</param>
internal sealed record SettingDefinition(
    string Tag,
    string Content,
    string Tooltip,
    string Group,
    string Kind,
    Func<object> Read,
    Func<object, bool> Write);

/// <summary>
/// Windows 系统优化服务。
/// </summary>
/// <remarks>
/// <para>
/// 迁移自旧工程 <c>WinsOptimizerPageViewModel</c>（1075 行）+ <c>WinToolHelper</c>
/// + <c>ComputerInfoManager</c> + <c>NetworkHelper</c>。
/// </para>
/// <para>
/// <b>差异（已登记，逐条）</b>：
/// <list type="number">
/// <item>设置项的读/写**逐条转录**旧 VM 的 <c>LoadRegistryAsync</c> 与 <c>OnCheckBoxChange</c>
///       （含键路径、值名、写入类型、默认值），仅在组织方式上改为表驱动（便于扩展）；</item>
/// <item>服务启停（旧 <c>WinToolHelper.ToggleService</c> 用 <c>ServiceController</c>）
///       改为 <c>sc.exe</c> 调用 —— 避免为新工程引入 <c>System.ServiceProcess.ServiceController</c> 包，
///       文案保持"服务 X 已启动/已停止"；</item>
/// <item>系统信息（旧 <c>ComputerInfoManager</c> 用 WMI）改为 **BCL + Win32 API**：
///       内存走 <c>GlobalMemoryStatusEx</c>、显卡走 <c>EnumDisplayDevices</c>（与旧实现完全一致），
///       处理器名称走注册表、操作系统名走注册表 + 构建号修正、硬盘走 <c>DriveInfo</c>、网卡走
///       <c>NetworkInterface</c> —— 避免引入 <c>System.Management</c> 包；</item>
/// <item>网卡 IP 配置（旧 <c>NetworkHelper</c> 用 WMI <c>Win32_NetworkAdapterConfiguration</c>）
///       改为 <c>netsh interface ip</c> 调用（同样需要管理员权限）；
///       网卡**枚举**仍用 <c>NetworkInterface</c>（与旧实现同源，无差异）；</item>
/// <item>文件夹共享、重启资源管理器、清理垃圾、打开系统工具的进程调用保持原样（含
///       旧 <c>ExecuteCommand</c> 的 <c>Verb="runas"</c> 实际不生效这一行为，即**不提权**）。</item>
/// </list>
/// </para>
/// </remarks>
internal static class WinsOptimizerService
{
    // ---------------------------------------------------------------------
    // 设置表
    // ---------------------------------------------------------------------

    private const string CuAdvanced = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
    private const string CuDesktopIcons = @"Software\Microsoft\Windows\CurrentVersion\Explorer\HideDesktopIcons\NewStartPanel";
    private const string LmShellIcons = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Shell Icons";

    /// <summary>「隐藏快捷方式小箭头」的设置标识（需要在 <see cref="ApplySetting"/> 里单独做前置校验）。</summary>
    private const string ShellIconsTag = "ShellIcons";
    private const string LmImmersive = @"Software\Microsoft\Windows\CurrentVersion\ImmersiveShell";
    private const string LmLanman = @"SYSTEM\CurrentControlSet\Services\lanmanserver\parameters";

    private static IRegistryKey Cu => WindowsRegistry.CurrentUser;

    private static IRegistryKey Lm => WindowsRegistry.LocalMachine;

    /// <summary>全部设置项（顺序与旧页面一致）。</summary>
    private static readonly IReadOnlyList<SettingDefinition> s_settings = BuildSettings();

    private static bool SetInt(IRegistryKey root, string path, string name, int value) => root.SetValue(path, name, value);

    private static bool SetStr(IRegistryKey root, string path, string name, string value) => root.SetValue(path, name, value);

    private static bool DelVal(IRegistryKey root, string path, string name) => root.DeleteValue(path, name);

    /// <summary>删除整个子键（对应旧代码的 <c>DeleteValue(path, null)</c>）。</summary>
    private static bool DelSubKey(IRegistryKey root, string path) => root.DeleteValue(path, (string?)null);

    private static bool SetBin(IRegistryKey root, string path, string name, byte[] value) => root.SetValue(path, name, value);

    private static List<SettingDefinition> BuildSettings()
    {
        var list = new List<SettingDefinition>();

        // ---------- 开关设置（21 项，与旧 XAML 顺序一致） ----------
        list.Add(Toggle("ShowCortanaButton", "隐藏Cortana", "控制小娜按钮是否显示",
            () => Cu.GetValue<int>(CuAdvanced, "ShowCortanaButton") == 1,
            v => SetInt(Cu, CuAdvanced, "ShowCortanaButton", v ? 1 : 0)));

        list.Add(Toggle("TaskbarBadges", "隐藏图标上的角标", "决定是否显示图标上的角标",
            () => Cu.GetValue<int>(CuAdvanced, "TaskbarBadges") == 1,
            v => SetInt(Cu, CuAdvanced, "TaskbarBadges", v ? 1 : 0)));

        list.Add(Toggle("ShellFeedsTaskbarViewMode", "隐藏资讯和兴趣", string.Empty,
            () => Cu.GetValue<int>(@"Software\Microsoft\Windows\CurrentVersion\Feeds", "ShellFeedsTaskbarViewMode", true, 0) == 1,
            v => SetInt(Cu, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Feeds", "ShellFeedsTaskbarViewMode", v ? 2 : 0)));

        list.Add(Toggle(ShellIconsTag, "隐藏快捷方式小箭头", string.Empty,
            // 读取：只在"值存在**且指向的文件仍然可用**"时才算已开启。
            // 🔴 否则系统里 imageres.dll 一旦损坏，界面显示"已勾选"却看不到任何效果（箭头还在），
            //    用户会反复点它、以为是开关坏了 —— 实际是图标源文件没了（见 GuardShortcutArrow）。
            () => IsShortcutArrowSuppressed(),
            v => v
                ? SetStr(Lm, LmShellIcons, "29", ShortcutArrowSource)
                : DelVal(Lm, LmShellIcons, "29")));

        list.Add(Toggle("ShowTaskViewButton", "隐藏任务视图", "决定任务视图按钮是否显示",
            () => Cu.GetValue<int>(CuAdvanced, "ShowTaskViewButton", true, 0) == 0,
            v => SetInt(Cu, CuAdvanced, "ShowTaskViewButton", v ? 0 : 1)));

        list.Add(Toggle("PeopleBand", "隐藏人脉", string.Empty,
            () => Cu.GetValue<int>(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced\People", "PeopleBand", true, 0) == 0,
            v => SetInt(Cu, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced\People", "PeopleBand", v ? 0 : 1)));

        list.Add(Toggle("ShowSuperHidden", "显示超级隐藏文件", "控制是否显示超级隐藏文件（通常是系统文件）",
            () => Cu.GetValue<int>(CuAdvanced, "ShowSuperHidden") == 1,
            v => SetInt(Cu, CuAdvanced, "ShowSuperHidden", v ? 1 : 0)));

        list.Add(Toggle("ShowHidden", "显示隐藏文件", "控制是否显示隐藏的文件和文件夹",
            () => Cu.GetValue<int>(CuAdvanced, "Hidden") == 1,
            v => SetInt(Cu, CuAdvanced, "Hidden", v ? 1 : 0)));

        list.Add(Toggle("HideFileExt", "显示文件扩展名", string.Empty,
            () => Cu.GetValue<int>(CuAdvanced, "HideFileExt", false, 1) == 0,
            v => SetInt(Cu, CuAdvanced, "HideFileExt", v ? 0 : 1)));

        list.Add(Toggle("HibernateEnabledDefault", "禁止系统休眠", string.Empty,
            () => Lm.GetValue<int>(@"SYSTEM\CurrentControlSet\Control\Power", "HibernateEnabledDefault", true, 0) == 0,
            v => SetInt(Lm, @"SYSTEM\CurrentControlSet\Control\Power", "HibernateEnabledDefault", v ? 0 : 1)));

        list.Add(Toggle("SystemRestore", "禁止系统还原", string.Empty,
            () => Lm.GetValue<int>(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\SystemRestore", "SystemRestore", true, 0) == 1,
            v => SetInt(Lm, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\SystemRestore", "SystemRestore", v ? 1 : 0)));

        list.Add(Toggle("DisableLightDismiss", "关闭通知中心", string.Empty,
            () => Lm.GetValue<int>(LmImmersive, "UseActionCenterExperience", false, -1) == 0,
            v =>
            {
                // 旧实现连写两处（两处的返回值都被赋给 isSuccess，后者覆盖前者），此处保持一致
                bool ok = v
                    ? SetInt(Lm, LmImmersive, "UseActionCenterExperience", 0)
                    : SetInt(Lm, LmImmersive, "UseActionCenterExperience", 1);

                ok = v
                    ? SetInt(Lm, $@"{LmImmersive}\Launcher", "DisableLightDismiss", 1)
                    : DelVal(Lm, $@"{LmImmersive}\Launcher", "DisableLightDismiss");

                return ok;
            }));

        list.Add(Toggle("AutoShareServer", "关闭默认共享", string.Empty,
            () => Lm.GetValue<int>(LmLanman, "AutoShareServer", true, 0) == 0,
            v =>
            {
                SetInt(Lm, LmLanman, "AutoShareServer", v ? 0 : 1);
                return SetInt(Lm, LmLanman, "AutoShareWks", v ? 0 : 1);
            }));

        list.Add(Toggle("SecurityHealthService", "关闭安全中心", string.Empty,
            () => Lm.GetValue<int>(@"SYSTEM\CurrentControlSet\services\SecurityHealthService", "Start", false, -1) == 4,
            v => SetInt(Lm, @"SYSTEM\CurrentControlSet\services\SecurityHealthService", "Start", v ? 4 : 2)));

        // 注意：旧 XAML 中本项文案为"关闭防火墙"，但实际写的是桌面图标键的 "Start" 值
        // （旧实现的原样保留，属既有怪癖，迁移时不做"修正"，以免改变用户机器上的既有行为）
        list.Add(Toggle("NewStartPanel", "关闭防火墙", string.Empty,
            () => Cu.GetValue<int>(CuDesktopIcons, "Start", false, -1) == 4,
            v => SetInt(Cu, CuDesktopIcons, "Start", v ? 4 : 2)));

        list.Add(Toggle("WindowsUpdate", "关闭WindowsUpdate", string.Empty,
            () => Lm.GetValue<int>(@"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate\AU", "NoAutoUpdate", false, 0) == 1,
            v =>
            {
                bool ok = SetInt(Lm, @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate\AU", "NoAutoUpdate", v ? 1 : 0);
                ToggleService("wuauserv", !v);
                return ok;
            }));

        list.Add(Toggle("AllowToGetHelp", "关闭远程协助", string.Empty,
            () => Lm.GetValue<int>(@"SYSTEM\CurrentControlSet\Control\Remote Assistance", "fAllowToGetHelp", false, 0) == 0,
            v => SetInt(Lm, @"SYSTEM\CurrentControlSet\Control\Remote Assistance", "fAllowToGetHelp", v ? 0 : 1)));

        list.Add(Toggle("EnableLUA", "关闭用户账户控制（UAC）", string.Empty,
            () => Lm.GetValue<int>(@"Software\Microsoft\Windows\CurrentVersion\Policies\System", "EnableLUA", false, -1) == 0,
            v => SetInt(Lm, @"Software\Microsoft\Windows\CurrentVersion\Policies\System", "EnableLUA", v ? 0 : 1)));

        list.Add(Toggle("NoLockScreen", "关闭锁屏", string.Empty,
            () => Lm.GetValue<int>(LmLanman, "NoLockScreen", true, 1) == 1,
            // 旧实现无论勾选与否都执行删除（注释掉了写入分支），此处保持一致
            _ => DelVal(Lm, LmLanman, "NoLockScreen")));

        list.Add(Toggle("TipbandDesired", "开启触摸键盘", string.Empty,
            () => Cu.GetValue<int>(@"Software\Microsoft\TabletTip\1.7", "TipbandDesiredVisibility", true, 0) == 1,
            v => SetInt(Cu, @"Software\Microsoft\TabletTip\1.7", "TipbandDesiredVisibility", v ? 1 : 0)));

        list.Add(Toggle("TouchpadDesired", "开启触摸板", string.Empty,
            () => Cu.GetValue<int>(@"Software\Microsoft\Touchpad", "TouchpadDesiredVisibility", true, 0) == 1,
            v => SetInt(Cu, @"Software\Microsoft\Touchpad", "TouchpadDesiredVisibility", v ? 1 : 0)));

        // ---------- 行为设置（8 个开关 + 2 个下拉） ----------
        list.Add(Define("ShowComputer", "桌面显示此电脑", string.Empty, OptimizeGroups.Behavior, "bool",
            () => Cu.GetValue<int>(CuDesktopIcons, "{20D04FE0-3AEA-1069-A2D8-08002B30309D}", true, 0) == 0,
            v => SetInt(Cu, CuDesktopIcons, "{20D04FE0-3AEA-1069-A2D8-08002B30309D}", (bool)v ? 0 : 1)));

        list.Add(Define("ShowControlPanel", "桌面显示控制面板", string.Empty, OptimizeGroups.Behavior, "bool",
            () => Cu.GetValue<int>(CuDesktopIcons, "{5399E694-6CE5-4D6C-8FCE-1D8870FDCBA0}", true, 0) == 0,
            v => SetInt(Cu, CuDesktopIcons, "{5399E694-6CE5-4D6C-8FCE-1D8870FDCBA0}", (bool)v ? 0 : 1)));

        list.Add(Define("ShowNetwork", "桌面显示网络", string.Empty, OptimizeGroups.Behavior, "bool",
            () => Cu.GetValue<int>(CuDesktopIcons, "{F02C1A0D-BE21-4350-88B0-7367FC96EF3C}", true, 0) == 0,
            v => SetInt(Cu, CuDesktopIcons, "{F02C1A0D-BE21-4350-88B0-7367FC96EF3C}", (bool)v ? 0 : 1)));

        list.Add(Define("LastActiveClick", "点击图标切换窗口",
            "设置合并标签页按钮单击时的行为，是打开最后一次活动窗口还是弹出多个缩略图",
            OptimizeGroups.Behavior, "bool",
            () => Cu.GetValue<int>(CuAdvanced, "LastActiveClick", true, 1) == 1,
            v => SetInt(Cu, CuAdvanced, "LastActiveClick", (bool)v ? 1 : 0)));

        list.Add(Define("ShowSecondsInSystemClock", "时钟中显示秒数", "系统托盘时钟中显示秒数",
            OptimizeGroups.Behavior, "bool",
            () => Cu.GetValue<int>(CuAdvanced, "ShowSecondsInSystemClock", true, 1) == 1,
            v => SetInt(Cu, CuAdvanced, "ShowSecondsInSystemClock", (bool)v ? 1 : 0)));

        list.Add(Define("ShowWeekdayInSystemTray", "系统托盘显示星期", "系统托盘时钟中显示星期几",
            OptimizeGroups.Behavior, "bool",
            () =>
            {
                string? shortDate = Cu.GetValue<string>(@"Control Panel\International", "sShortDate");
                return shortDate?.Contains("dddd") == true;
            },
            v => SetStr(Cu, @"Control Panel\International", "sShortDate", (bool)v ? "yyyy/M/d  dddd" : "yyyy/M/d")));

        list.Add(Define("SeparateProcess", "资源管理器单独进程中运行", "控制资源管理器是否在单独的进程中运行",
            OptimizeGroups.Behavior, "bool",
            () => Cu.GetValue<int>(CuAdvanced, "SeparateProcess") == 1,
            v => SetInt(Cu, CuAdvanced, "SeparateProcess", (bool)v ? 1 : 0)));

        list.Add(Define("DisableLinkName", "创建快捷方式时隐藏快捷方式文字", string.Empty,
            OptimizeGroups.Behavior, "bool",
            () => Cu.GetValue<byte[]>(@"Software\Microsoft\Windows\CurrentVersion\Explorer", "Link")?.Length > 0,
            v => (bool)v
                ? SetBin(Cu, @"Software\Microsoft\Windows\CurrentVersion\Explorer", "Link", new byte[] { 0x00, 0x00, 0x00, 0x00 })
                : DelVal(Cu, @"Software\Microsoft\Windows\CurrentVersion\Explorer", "Link")));

        list.Add(Define("TaskbarGlomLevel", "任务栏按钮合并方式",
            "控制任务栏按钮的合并方式，例如始终合并、已满时合并或从不合并",
            OptimizeGroups.Behavior, "int",
            () => Cu.GetValue<int>(CuAdvanced, "TaskbarGlomLevel", false, -1),
            v => SetInt(Cu, CuAdvanced, "TaskbarGlomLevel", (int)v)));

        list.Add(Define("SearchboxTaskbarMode", "搜索框样式", "搜索框样式",
            OptimizeGroups.Behavior, "int",
            () => Cu.GetValue<int>(@"Software\Microsoft\Windows\CurrentVersion\Search", "SearchboxTaskbarMode"),
            v => SetInt(Cu, @"Software\Microsoft\Windows\CurrentVersion\Search", "SearchboxTaskbarMode", (int)v)));

        // ---------- WIN11 专有（5 项） ----------
        list.Add(Define("ExplorerClassicMode", "恢复Windows10经典资源管理器", string.Empty,
            OptimizeGroups.Win11, "bool",
            () => Lm.GetValue<string>(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Shell Extensions\Blocked", "{e2bf9676-5f8f-435c-97eb-11607a5bedf7}") != null,
            v => (bool)v
                ? SetStr(Lm, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Shell Extensions\Blocked", "{e2bf9676-5f8f-435c-97eb-11607a5bedf7}", string.Empty)
                : DelSubKey(Lm, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Shell Extensions\Blocked")));

        list.Add(Define("StartShowClassicMode", "恢复WIN10开始菜单", string.Empty,
            OptimizeGroups.Win11, "bool",
            () => Cu.GetValue<int>(CuAdvanced, "Start_ShowClassicMode", false, -1) == 1,
            v => (bool)v
                ? SetInt(Cu, CuAdvanced, "Start_ShowClassicMode", 1)
                : DelVal(Cu, CuAdvanced, "Start_ShowClassicMode")));

        list.Add(Define("InprocServer32", "恢复经典右键菜单", string.Empty,
            OptimizeGroups.Win11, "bool",
            () => Cu.GetValue<string>(@"SOFTWARE\CLASSES\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}\InprocServer32", string.Empty, false, string.Empty) != null,
            v => (bool)v
                ? SetStr(Cu, @"SOFTWARE\CLASSES\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}\InprocServer32", string.Empty, string.Empty)
                : DelSubKey(Cu, @"SOFTWARE\CLASSES\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}\InprocServer32")));

        list.Add(Define("TaskbarAl", "设置任务栏居左显示", string.Empty,
            OptimizeGroups.Win11, "bool",
            () => Cu.GetValue<int>(CuAdvanced, "TaskbarAl", false, -1) == 0,
            v => SetInt(Cu, CuAdvanced, "TaskbarAl", (bool)v ? 0 : 1)));

        list.Add(Define("TaskbarDa", "隐藏小部件图标", "隐藏 Windows 11 任务栏上的小部件图标",
            OptimizeGroups.Win11, "bool",
            () => Lm.GetValue<int>(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarDa", true, 0) == 0,
            v => SetInt(Lm, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarDa", (bool)v ? 0 : 1)));

        return list;
    }

    private static SettingDefinition Toggle(string tag, string content, string tooltip, Func<bool> read, Func<bool, bool> write)
        => new(tag, content, tooltip, OptimizeGroups.Switch, "bool",
            () => read(),
            v => write(v is bool b && b));

    private static SettingDefinition Define(
        string tag,
        string content,
        string tooltip,
        string group,
        string kind,
        Func<object> read,
        Func<object, bool> write)
        => new(tag, content, tooltip, group, kind, read, write);

    // ---------------------------------------------------------------------
    // 快捷方式箭头（Shell Icons\29）—— 带前置校验的写入
    // ---------------------------------------------------------------------

    /// <summary>「隐藏快捷方式小箭头」写入的图标源：<c>imageres.dll</c> 里的空白图标。</summary>
    private const string ShortcutArrowSource = @"C:\WINDOWS\system32\imageres.dll,197";

    /// <summary>图标源 dll 的路径（去掉 <c>,索引</c> 后缀）。</summary>
    private static readonly string ShortcutArrowDll =
        Path.Combine(Environment.SystemDirectory, "imageres.dll");

    /// <summary>
    /// <c>imageres.dll</c> 的最小合理体积 —— 正常 Win10/11 约 20 MB。
    /// </summary>
    /// <remarks>
    /// 阈值取得很松（1 MB）：只为拦住"文件被替换成空壳/占位"这类彻底损坏，
    /// 不去猜具体版本的大小差异。
    /// </remarks>
    private const long MinImageresSize = 1L * 1024 * 1024;

    /// <summary>
    /// 当前是否已"隐藏快捷方式小箭头"—— 值存在<b>且</b>图标源仍可用才算开启。
    /// </summary>
    private static bool IsShortcutArrowSuppressed()
    {
        try
        {
            if (Lm.GetValue<string>(LmShellIcons, "29") is null)
            {
                return false;
            }
        }
        catch
        {
            return false;
        }

        // 值在，但图标源文件坏/被删：explorer 取不到图标，桌面快捷方式与文件夹图标会**整体空白**。
        // 这属于"系统已被破坏"的状态，一律显示为未开启，并在 ApplySetting 里拦住重复写入。
        return ValidateShortcutArrowSource() is null;
    }

    /// <summary>
    /// 校验 <c>imageres.dll</c> 是否可用作图标源。
    /// </summary>
    /// <returns>可用返回 <see langword="null"/>；不可用返回给用户看的失败原因。</returns>
    /// <remarks>
    /// 🔴 <b>为什么必须校验</b>（用户 2026-10-12 实际事故）：原实现直接把
    /// <c>Shell Icons\29</c> 写成 <c>imageres.dll,197</c>。当该 dll 已被损坏/替换
    /// （实测：12288 字节、仅 1467 个非零字节、PE 头只有 1 个区段），
    /// explorer 解析不出任何图标 → **桌面快捷方式与文件夹图标全部不显示**。
    /// 用户以为"是这个开关害的"，实际是这个开关把系统里早就坏掉的图标源暴露了出来。
    /// 开关本身不该为系统的既有损坏负责，但**绝不能在源不可用时照写** ——
    /// 那等于再确认一次"用坏文件当图标源"。
    /// </remarks>
    private static string? ValidateShortcutArrowSource()
    {
        try
        {
            var file = new FileInfo(ShortcutArrowDll);
            if (!file.Exists)
            {
                return $"系统图标资源文件不存在：{ShortcutArrowDll}。"
                    + "请先运行「sfc /scannow」修复系统文件后再试。";
            }

            if (file.Length < MinImageresSize)
            {
                return $"系统图标资源文件已损坏（{ShortcutArrowDll} 仅 {file.Length} 字节，"
                    + "正常约 20 MB），开启后桌面与文件夹图标会全部消失。"
                    + "请先以管理员身份运行「sfc /scannow」和"
                    + "「DISM /Online /Cleanup-Image /RestoreHealth」修复系统文件。";
            }
        }
        catch (Exception ex)
        {
            return $"无法校验系统图标资源文件：{ex.Message}";
        }

        return null;
    }

    // ---------------------------------------------------------------------
    // 对外读写
    // ---------------------------------------------------------------------

    /// <summary>当前系统是否为 Windows 11 或更新（用于 WIN11 分组是否可用）。</summary>
    public static bool IsWindows11OrNewer
    {
        get
        {
            try
            {
                string build = Lm.GetValue<string>(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion", "CurrentBuildNumber");
                return int.TryParse(build, out int value) && value >= 22000;
            }
            catch
            {
                return false;
            }
        }
    }

    /// <summary>读取全部设置项的当前值。</summary>
    public static List<object> ReadSettings()
    {
        var result = new List<object>(s_settings.Count);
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
                content = setting.Content,
                tooltip = setting.Tooltip,
                group = setting.Group,
                kind = setting.Kind,
                value,
            });
        }

        return result;
    }

    /// <summary>写入一个设置项；返回是否成功。</summary>
    /// <param name="tag">设置标识。</param>
    /// <param name="boolValue">开关类型的新值。</param>
    /// <param name="intValue">下拉类型的新值。</param>
    /// <param name="failureReason">失败原因（成功时为空串），供上层原样提示给用户。</param>
    public static bool ApplySetting(string tag, bool boolValue, int intValue, out string failureReason)
    {
        failureReason = string.Empty;

        SettingDefinition? setting = s_settings.FirstOrDefault(s => s.Tag == tag);
        if (setting is null)
        {
            failureReason = $"未知的设置项：{tag}";
            return false;
        }

        // 前置校验：只在"开启"方向拦，关闭永远放行（否则用户没法从这个状态里退出来）。
        if (tag == ShellIconsTag && boolValue && ValidateShortcutArrowSource() is string reason)
        {
            failureReason = reason;
            return false;
        }

        try
        {
            bool ok = setting.Kind == "int" ? setting.Write(intValue) : setting.Write(boolValue);
            if (!ok)
            {
                failureReason = $"{setting.Content} 设置修改失败";
            }

            return ok;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Optimize] 写入设置 {tag} 失败：{ex.Message}");
            failureReason = ex.Message;
            return false;
        }
    }

    /// <summary>写入一个设置项（不关心失败原因的重载）。</summary>
    public static bool ApplySetting(string tag, bool boolValue, int intValue)
        => ApplySetting(tag, boolValue, intValue, out _);

    /// <summary>取设置项的显示文本（用于结果提示）。</summary>
    public static string GetSettingContent(string tag)
        => s_settings.FirstOrDefault(s => s.Tag == tag)?.Content ?? tag;

    // ---------------------------------------------------------------------
    // 系统管理动作
    // ---------------------------------------------------------------------

    /// <summary>重启 Windows 资源管理器（杀进程后重新拉起）。</summary>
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
            Debug.WriteLine($"[Optimize] 重启资源管理器失败：{ex.Message}");
            return false;
        }
    }

    /// <summary>立即重启计算机。</summary>
    public static bool RestartComputer()
    {
        try
        {
            Process.Start("shutdown", "/r /t 0")?.Dispose();
            return true;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Optimize] 重启计算机失败：{ex.Message}");
            return false;
        }
    }

    /// <summary>打开设备管理器 / 服务 / 控制面板（<paramref name="target"/> 取 <c>devmgmt</c>/<c>services</c>/<c>control</c>）。</summary>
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

    /// <summary>清理系统临时文件（旧的 <c>WinToolHelper.CleanTempFiles</c> 命令原样保留）。</summary>
    public static bool CleanSystemJunk()
    {
        const string command =
            "del /f /s /q %systemdrive%\\*.tmp &&del /f /s /q %systemdrive%\\*._mp &&del /f /s /q %systemdrive%\\*.log &&" +
            "del /f /s /q %windir%\\*.bak &&del /f /s /q %systemdrive%\\*.gid&&del /f /s /q %systemdrive%\\*.chk &&" +
            "del /f /s /q %systemdrive%\\*.old &&del /f /s /q %systemdrive%\\recycled\\*.* &&" +
            "del /f /s /q %windir%\\prefetch\\*.* &&del /f /q %userprofile%\\recent\\*.* &&" +
            "rd /s /q %windir%\\temp & md %windir%\\temp";

        try
        {
            // 旧实现 StartInCmd 使用 UseShellExecute=true 且不等待输出，等价于"异步执行、不阻塞 UI"
            var startInfo = new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/C {command}",
                CreateNoWindow = true,
                UseShellExecute = false,
            };

            using Process? process = Process.Start(startInfo);
            return process is not null;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Optimize] 清理系统垃圾失败：{ex.Message}");
            return false;
        }
    }

    /// <summary>设置文件夹共享（net share /grant:everyone,full）。</summary>
    public static string SetFolderSharing(string folderPath)
    {
        string shareName = Path.GetFileName(folderPath.TrimEnd('\\', '/')) + "_Share";
        string command = $"share {shareName}=\"{folderPath}\" /grant:everyone,full";
        return RunProcess("net.exe", command);
    }

    /// <summary>取消文件夹共享。</summary>
    public static string CancelFolderSharing(string folderPath)
    {
        string shareName = Path.GetFileName(folderPath.TrimEnd('\\', '/')) + "_Share";
        return RunProcess("net.exe", $"share {shareName} /delete");
    }

    /// <summary>读取计算机名（来自注册表，与旧实现同源）。</summary>
    public static string GetComputerName()
        => Lm.GetValue<string>(@"SYSTEM\CurrentControlSet\Control\ComputerName\ComputerName", "ComputerName") ?? string.Empty;

    /// <summary>写入计算机名（需重启生效）。</summary>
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

    /// <summary>启停服务（用 sc.exe；旧实现用 ServiceController，文案保持一致）。</summary>
    public static string ToggleService(string serviceName, bool start)
    {
        try
        {
            string output = RunProcess("sc.exe", $"{(start ? "start" : "stop")} {serviceName}");
            if (output.Contains("FAILED", StringComparison.OrdinalIgnoreCase) ||
                output.Contains("失败", StringComparison.Ordinal))
            {
                return $"操作服务 {serviceName} 出错：{output.Trim()}";
            }

            return start ? $"服务 {serviceName} 已启动。" : $"服务 {serviceName} 已停止。";
        }
        catch (Exception ex)
        {
            return $"操作服务 {serviceName} 出错：{ex.Message}";
        }
    }

    // ---------------------------------------------------------------------
    // 系统信息（BCL + Win32，替代旧的 WMI 实现）
    // ---------------------------------------------------------------------

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SystemInfo
    {
        public ushort wProcessorArchitecture;
        public ushort wReserved;
        public uint dwPageSize;
        public IntPtr lpMinimumApplicationAddress;
        public IntPtr lpMaximumApplicationAddress;
        public IntPtr dwActiveProcessorMask;
        public uint dwNumberOfProcessors;
        public uint dwProcessorType;
        public uint dwAllocationGranularity;
        public ushort wProcessorLevel;
        public ushort wProcessorRevision;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DisplayDevice
    {
        public uint cb;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string DeviceName;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string DeviceString;

        public uint StateFlags;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string DeviceID;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string DeviceKey;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx lpBuffer);

    [DllImport("kernel32.dll")]
    private static extern void GetSystemInfo(ref SystemInfo lpSystemInfo);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "EnumDisplayDevicesW")]
    private static extern bool EnumDisplayDevices(string? lpDevice, uint iDevNum, ref DisplayDevice lpDisplayDevice, uint dwFlags);

    /// <summary>系统信息 DTO（与旧 <c>ComputerInfo</c> 字段一一对应）。</summary>
    public sealed class SystemInfoDto
    {
        /// <summary>处理器信息</summary>
        public string Processor { get; set; } = string.Empty;

        /// <summary>内存信息（人类可读）</summary>
        public string Memory { get; set; } = string.Empty;

        /// <summary>显卡信息</summary>
        public string GraphicsCard { get; set; } = string.Empty;

        /// <summary>操作系统信息</summary>
        public string OperatingSystem { get; set; } = string.Empty;

        /// <summary>硬盘信息</summary>
        public List<string> HardDisk { get; set; } = new();

        /// <summary>网卡信息</summary>
        public List<string> NetworkAdapters { get; set; } = new();
    }

    /// <summary>取系统信息（处理器/内存/显卡/系统/硬盘/网卡）。</summary>
    public static SystemInfoDto GetSystemInfo()
    {
        var info = new SystemInfoDto
        {
            Processor = GetProcessorInfo(),
            Memory = Cleanup.CleanupFileHelper.FormatSize(GetTotalPhysicalMemory()),
            GraphicsCard = GetGraphicsCardInfo(),
            OperatingSystem = GetOperatingSystemInfo(),
            HardDisk = GetHardDiskInfo(),
            NetworkAdapters = GetNetworkAdapterNames(),
        };

        return info;
    }

    private static string GetProcessorArchitecture(ushort architecture) => architecture switch
    {
        0 => "x86",
        5 => "ARM",
        6 => "IA-64",
        9 => "x64",
        12 => "ARM64",
        _ => $"未知({architecture})",
    };

    private static string GetProcessorInfo()
    {
        try
        {
            var sysInfo = new SystemInfo();
            GetSystemInfo(ref sysInfo);

            string architecture = GetProcessorArchitecture(sysInfo.wProcessorArchitecture);
            string text = $"处理器数量: {sysInfo.dwNumberOfProcessors}, 架构: {architecture}";

            string name = Lm.GetValue<string>(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0", "ProcessorNameString")?.Trim() ?? string.Empty;
            if (name.Length > 0)
            {
                text += $"\r\n{name}";
            }

            return text;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Optimize] 读取处理器信息失败：{ex.Message}");
            return "未知处理器";
        }
    }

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

    private static string GetGraphicsCardInfo()
    {
        try
        {
            var cards = new List<string>();
            var device = new DisplayDevice { cb = (uint)Marshal.SizeOf<DisplayDevice>() };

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

                device.cb = (uint)Marshal.SizeOf<DisplayDevice>();
            }

            return cards.Count > 0 ? string.Join("\r\n", cards.Distinct()) : "未知显卡";
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Optimize] 读取显卡信息失败：{ex.Message}");
            return "未知显卡";
        }
    }

    private static string GetOperatingSystemInfo()
    {
        const string versionKey = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion";
        string product = Lm.GetValue<string>(versionKey, "ProductName") ?? string.Empty;
        string displayVersion = Lm.GetValue<string>(versionKey, "DisplayVersion") ?? string.Empty;
        string releaseId = Lm.GetValue<string>(versionKey, "ReleaseId") ?? string.Empty;
        string build = Lm.GetValue<string>(versionKey, "CurrentBuildNumber") ?? string.Empty;

        // 注册表 ProductName 在 Win11 上仍写作 "Windows 10"，按构建号修正（旧实现的 WMI Caption 直接给出 11）
        if (int.TryParse(build, out int buildNumber) && buildNumber >= 22000)
        {
            product = product.Replace("Windows 10", "Windows 11");
        }

        return $"{product}; {displayVersion}_{releaseId}_{build}";
    }

    private static List<string> GetHardDiskInfo()
    {
        try
        {
            var disks = new List<string>();
            foreach (DriveInfo drive in DriveInfo.GetDrives())
            {
                try
                {
                    if (!drive.IsReady)
                    {
                        continue;
                    }

                    disks.Add($"{drive.Name.TrimEnd('\\')} {drive.DriveFormat} 总 {Cleanup.CleanupFileHelper.FormatSize(drive.TotalSize)} / 可用 {Cleanup.CleanupFileHelper.FormatSize(drive.AvailableFreeSpace)}");
                }
                catch
                {
                    // 单个盘符不可读时跳过
                }
            }

            return disks.Count > 0 ? disks : new List<string> { "未知硬盘" };
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Optimize] 读取硬盘信息失败：{ex.Message}");
            return new List<string> { "未知硬盘" };
        }
    }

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

            return adapters.Count > 0 ? adapters : new List<string> { "未知网卡" };
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Optimize] 读取网卡信息失败：{ex.Message}");
            return new List<string> { "未知网卡" };
        }
    }

    // ---------------------------------------------------------------------
    // 网络适配器（枚举与原实现同源；配置改用 netsh）
    // ---------------------------------------------------------------------

    /// <summary>一条网络适配器信息（与旧 <c>NetworkAdapterInfo</c> 字段一致）。</summary>
    public sealed class AdapterDto
    {
        /// <summary>适配器名（netsh 用）</summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>适配器描述</summary>
        public string Description { get; set; } = string.Empty;

        /// <summary>适配器 Id</summary>
        public string Id { get; set; } = string.Empty;

        /// <summary>MAC 地址</summary>
        public string MacAddress { get; set; } = string.Empty;

        /// <summary>IPv4 地址</summary>
        public List<string> IpAddresses { get; set; } = new();

        /// <summary>子网掩码</summary>
        public List<string> SubnetMasks { get; set; } = new();

        /// <summary>网关</summary>
        public List<string> GatewayAddresses { get; set; } = new();

        /// <summary>DNS 服务器</summary>
        public List<string> DnsServers { get; set; } = new();
    }

    /// <summary>枚举全部网络适配器（与旧 <c>NetworkHelper.GetNetworkAdapters</c> 同源同序）。</summary>
    public static List<AdapterDto> GetNetworkAdapters()
    {
        var list = new List<AdapterDto>();

        foreach (NetworkInterface adapter in NetworkInterface.GetAllNetworkInterfaces())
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

            list.Add(dto);
        }

        return list;
    }

    /// <summary>校验 IPv4 地址（旧 VM 的正则原样搬运）。</summary>
    public static bool IsValidIpv4(string value)
        => Regex.IsMatch(
            value ?? string.Empty,
            @"^(25[0-5]|2[0-4][0-9]|[0-1]{1}[0-9]{2}|[1-9]{1}[0-9]{1}|[1-9])\.(25[0-5]|2[0-4][0-9]|[0-1]{1}[0-9]{2}|[1-9]{1}[0-9]{1}|[1-9]|0)\.(25[0-5]|2[0-4][0-9]|[0-1]{1}[0-9]{2}|[1-9]{1}[0-9]{1}|[1-9]|0)\.(25[0-5]|2[0-4][0-9]|[0-1]{1}[0-9]{2}|[1-9]{1}[0-9]{1}|[0-9])$");

    /// <summary>校验子网掩码（旧 VM 的正则原样搬运）。</summary>
    public static bool IsValidSubnetMask(string value)
        => Regex.IsMatch(value ?? string.Empty, @"^((128|192)|2(24|4[08]|5[245]))(\.(0|(128|192)|2((24)|(4[08])|(5[245])))){3}$");

    /// <summary>设置静态 IP / 掩码 / 网关（netsh）。</summary>
    public static string SetStaticIp(string adapterName, string ip, string mask, string gateway)
        => RunProcess("netsh.exe", $"interface ip set address name=\"{adapterName}\" static {ip} {mask} {gateway}");

    /// <summary>设置静态 DNS（netsh）。</summary>
    public static string SetStaticDns(string adapterName, string dns)
        => RunProcess("netsh.exe", $"interface ip set dns name=\"{adapterName}\" static {dns} primary");

    /// <summary>改为自动获取 IP 与 DNS（netsh）。</summary>
    public static string SetAdapterDhcp(string adapterName)
    {
        string output = RunProcess("netsh.exe", $"interface ip set address name=\"{adapterName}\" dhcp");
        output += RunProcess("netsh.exe", $"interface ip set dns name=\"{adapterName}\" dhcp");
        return output;
    }

    // ---------------------------------------------------------------------
    // 进程调用辅助
    // ---------------------------------------------------------------------

    /// <summary>执行 cmd 命令并返回输出（等价旧 <c>WinToolHelper.ExecuteCommand</c>，但不提权）。</summary>
    private static string RunCommand(string command) => RunProcess("cmd.exe", $"/c {command}");

    /// <summary>启动进程并读取标准输出/错误（等价旧 <c>ProcessHelper.StartExE</c>）。</summary>
    private static string RunProcess(string fileName, string arguments)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = fileName,
            Arguments = arguments,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        try
        {
            using Process? process = Process.Start(startInfo);
            if (process is null)
            {
                return "无法启动进程";
            }

            string error = process.StandardError.ReadToEnd();
            string output = process.StandardOutput.ReadToEnd();
            process.WaitForExit();

            if (!string.IsNullOrEmpty(error))
            {
                output += "\n错误信息:\n" + error;
            }

            return output;
        }
        catch (Exception ex)
        {
            return $"执行失败：{ex.Message}";
        }
    }
}
