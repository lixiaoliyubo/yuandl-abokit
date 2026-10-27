/**
 * winsOptimizer 页的词条（中文 / English 成对）。
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 *
 * 结构说明：
 * - 设置项的 `content` / `tooltip` 由**宿主**下发（宿主读注册表时自带的说明文案），
 *   属于数据，不翻译 —— 与 WinServices 页的 `displayName` 同理；
 * - 分组标题、下拉选项、按钮与提示语都在本文件；
 * - 系统信息里的字段名（处理器 / 内存 …）是 UI 文案，要翻译。
 */

import type { PageMessages } from "../../catalog-types/types";

const zh = {
  alertNoHost: "当前不在桌面宿主中，系统优化功能不可用",
  cardComputer: "计算机",
  labelComputerName: "计算机名称",
  placeholderComputerName: "输入新的计算机名",
  btnSaveComputerName: "确定修改",
  hintRestartRequired: "修改后需重启 Windows 生效",
  groupSwitch: "开关设置",
  groupBehavior: "行为设置",
  groupWin11: "WIN11 专有",
  win11Supported: "当前系统支持",
  win11Unsupported: "仅 Windows 11 可用",
  optionTaskbarAlways: "始终合并",
  optionTaskbarWhenFull: "已满时合并",
  optionTaskbarNever: "从不合并",
  optionSearchHidden: "隐藏",
  optionSearchIcon: "显示图标",
  optionSearchBox: "默认显示搜索框",
  placeholderNotSet: "未设置",
  errReadSettings: "读取设置失败：{msg}",
  msgApplied: "{content} 已生效",
  msgAppliedRestartedExplorer: "{content} 已生效（已自动重启资源管理器）",
  errApplySetting: "设置失败：{msg}",
  confirmUndoWithSnapshot:
    "将把注册表还原到 {time}（首次修改前）的状态，确定继续？",
  confirmUndoNoSnapshot: "将把注册表还原到首次修改前状态，确定继续？",
  confirmUndoOk: "还原",
  msgUndoDone: "已还原 {restored} 项注册表设置。",
  msgUndoPartial:
    "已还原 {restored} 项，{failed} 项还原失败（可能无权限或已被系统策略接管）。",
  undoNoRecord: "没有可还原的记录。",
  undoFailed: "还原失败：{detail}",
  tooltipUndoWithSnapshot: "把注册表还原到 {time} 的状态",
  tooltipUndoNoSnapshot: "还没有可撤销的修改记录",
  snapshotFallback: "首次修改前",
  errComputerNameEmpty: "计算机名不能为空",
  msgComputerNameSaved: "修改计算机名称完成，请自行重启 Windows。",
  errSetComputerName: "修改计算机名失败：{msg}",
  pickSharingFolderTitle: "选择要共享的文件夹",
  errPickFolder: "选择文件夹失败：{msg}",
  msgExplorerRestarted: "资源管理器已重启",
  msgShared: "文件夹 {folder} 已成功共享",
  msgSharingCanceled: "已取消共享：{name}",
  msgNetworkApplied: "IP 设置完成",
  errRestartExplorer: "重启资源管理器失败：{msg}",
  confirmRestartTitle: "危险操作",
  confirmRestartBody: "确定要立即重启计算机吗？未保存的工作将丢失。",
  confirmRestartOk: "立即重启",
  confirmRestartCancel: "取消",
  errRestartComputer: "重启计算机失败：{msg}",
  errOpenTool: "打开工具失败：{msg}",
  msgJunkDone: "已清理 {done} 项：{doneList}",
  msgJunkPartial:
    "已清理 {done} 项：{doneList}；{failedCount} 项跳过（多半是被占用或无权限）：{failedList}",
  msgJunkAllFailed: "清理未完成，全部步骤失败：{failed}",
  exitCode: "退出码 {code}",
  listSeparator: "、",
  junkStep: {
    tempFiles: "临时文件",
    systemTempFiles: "系统临时文件",
    windowsLogs: "Windows 日志",
    backupFiles: "系统日志",
    dumpFiles: "转储文件",
    updateCache: "更新缓存",
  },
  fail: {
    settingKeyRequired: "设置项标识不能为空",
    toolUnknown: "未知的系统工具：{tool}",
    computerNameEmpty: "计算机名不能为空",
    shareFolderRequired: "请先选择要共享的文件夹",
    shareFolderNotExist: "所选文件夹不存在",
    shareTargetRequired: "请先选择已共享的文件夹",
    adapterRequired: "请先选择网卡",
    ipInvalid: "IP 地址不合法，请重新输入",
    maskInvalid: "子网掩码不合法，请重新输入",
    dnsInvalid: "DNS 服务器地址不合法，请重新输入",
    unknownSetting: "未知的设置项：{tag}",
    writeFailed: "{name} 设置修改失败",
    verifyFailed:
      "{name} 已写入但回读校验未通过，可能被系统策略覆盖；请重启资源管理器后重试",
    exception: "设置写入异常：{detail}",
    win11Only:
      "该项仅在 Windows 11 上有效，当前系统为 Windows 10，未做任何修改。",
    classicStartRemoved:
      "微软已在 Windows 11 正式版（22H2 及以后）移除经典开始菜单支持，此项在当前系统上不会生效。如需经典开始菜单请使用第三方工具（Open-Shell / StartAllBack）。",
    explorerClassicRemoved:
      "Windows 11 24H2 及以后版本已忽略该方式，此项在当前系统上不会生效。",
    iconReadFailed: "无法读取系统图标资源：{detail}",
    iconMissing:
      "系统图标资源文件不存在：{path}。请先运行「sfc /scannow」修复系统文件后再试。",
    iconNoBlank:
      "无法从 {path} 中解析出可用的空白图标资源（已尝试索引 {indexes}，文件 {size} 字节）。此状态下强行开启会把桌面与文件夹图标替换成异常图形，故已阻止。请以管理员身份运行「sfc /scannow」和「DISM /Online /Cleanup-Image /RestoreHealth」修复系统文件后重试。",
  },
  errReadSystemInfo: "读取系统信息失败：{msg}",
  errListAdapters: "枚举网卡失败：{msg}",
  msgCopyOk: "复制成功",
  errCopy: "复制失败：{msg}",
  btnReenumerate: "重新枚举网卡",
  colAdapter: "网卡",
  colMac: "MAC 地址",
  colIp: "IP 地址",
  colSubnet: "子网掩码",
  colGateway: "默认网关",
  colDns: "DNS",
  emptyAdapters: "未枚举到可用网卡",
  placeholderSelectAdapter: "请选择网卡",
  labelDnsServer: "DNS 服务器",
  btnSave: "保存",
  btnDhcp: "自动获取IP地址",
  cardSystem: "系统管理",
  placeholderSharingFolder: "已选择的共享文件夹路径",
  btnPickFolder: "选择文件夹",
  btnSetSharing: "设置共享",
  btnCancelSharing: "取消共享",
  btnRestartExplorer: "重启资源管理器",
  btnRestartComputer: "重启计算机",
  btnOpenDeviceManager: "打开设备管理器",
  btnOpenServices: "打开服务",
  btnOpenControlPanel: "打开控制面板",
  btnCleanJunk: "清理系统垃圾",
  btnSystemInfo: "系统信息",
  btnNetwork: "网络",
  btnReload: "刷新数据",
  btnUndo: "撤销上一次优化",
  btnReread: "重新读取",
  btnCopyInfo: "复制信息",
  infoProcessor: "处理器：",
  infoMemory: "内 存：",
  infoGraphics: "显 卡：",
  infoOs: "系 统：",
  infoDisk: "硬 盘：",
  infoAdapters: "网 卡：",
  labelProcessor: "处理器",
  processorSummary: "处理器数量: {count}, 架构: {arch}",
  unknownArch: "未知",
  unknownProcessor: "未知处理器",
  unknownGraphics: "未知显卡",
  unknownDisk: "未知硬盘",
  unknownAdapter: "未知网卡",
  diskLine: "{name} {format} 总 {total} / 可用 {available}",
  labelMemory: "内存",
  labelGraphics: "显卡",
  labelOs: "操作系统",
  labelDisk: "硬盘",
  emptySystemInfo: "正在读取系统信息…",
  setting: {
    // ---------- 开关设置 ----------
    ShowCortanaButton: {
      content: "隐藏Cortana",
      tooltip:
        "控制小娜按钮是否显示。注意：Windows 11 已移除 Cortana 任务栏按钮，此项仅在 Windows 10 上有效。",
    },
    TaskbarBadges: {
      content: "隐藏图标上的角标",
      tooltip: "决定是否显示图标上的角标",
    },
    ShellFeedsTaskbarViewMode: {
      content: "隐藏资讯和兴趣",
      tooltip:
        "仅 Windows 10 有效；Windows 11 上对应的是小部件（见 WIN11 专有分组）",
    },
    ShellIcons: {
      content: "隐藏快捷方式小箭头",
      tooltip:
        "隐藏桌面/资源管理器中快捷方式的左下角小箭头；写入后会自动重建图标缓存并重启资源管理器，桌面会闪一下属正常现象",
    },
    ShowTaskViewButton: {
      content: "隐藏任务视图",
      tooltip: "决定任务视图按钮是否显示",
    },
    PeopleBand: {
      content: "隐藏人脉",
      tooltip: "仅 Windows 10 有效；Windows 11 任务栏没有人脉按钮",
    },
    ShowSuperHidden: {
      content: "显示超级隐藏文件",
      tooltip: "控制是否显示超级隐藏文件（通常是系统文件）",
    },
    ShowHidden: {
      content: "显示隐藏文件",
      tooltip: "控制是否显示隐藏的文件和文件夹",
    },
    HideFileExt: { content: "显示文件扩展名" },
    HibernateEnabledDefault: { content: "禁止系统休眠" },
    SystemRestore: { content: "禁止系统还原" },
    DisableLightDismiss: {
      content: "关闭通知中心",
      tooltip: "仅 Windows 10 有效；Windows 11 的通知中心不响应该设置",
    },
    AutoShareServer: { content: "关闭默认共享" },
    SecurityHealthService: { content: "关闭安全中心" },
    NewStartPanel: {
      content: "关闭防火墙",
      tooltip:
        "设置 Windows Defender 防火墙服务 (MpsSvc) 的启动类型。重启后生效；若系统开启了篡改保护，可能被 Windows 自动恢复。",
    },
    WindowsUpdate: { content: "关闭WindowsUpdate" },
    AllowToGetHelp: { content: "关闭远程协助" },
    EnableLUA: { content: "关闭用户账户控制（UAC）" },
    NoLockScreen: {
      content: "关闭锁屏",
      tooltip: "跳过锁定屏幕，开机/唤醒后直接进入登录界面",
    },
    TipbandDesired: { content: "开启触摸键盘" },
    TouchpadDesired: {
      content: "开启触摸板",
      tooltip:
        "仅部分带精确式触摸板驱动的笔记本有效；台式机与多数新系统请使用「设置 > 蓝牙和其他设备 > 触摸板」",
    },
    // ---------- 行为设置 ----------
    ShowComputer: { content: "桌面显示此电脑" },
    ShowControlPanel: { content: "桌面显示控制面板" },
    ShowNetwork: { content: "桌面显示网络" },
    LastActiveClick: {
      content: "点击图标切换窗口",
      tooltip:
        "设置合并标签页按钮单击时的行为，是打开最后一次活动窗口还是弹出多个缩略图",
    },
    ShowSecondsInSystemClock: {
      content: "时钟中显示秒数",
      tooltip:
        "系统托盘时钟中显示秒数。注意：Windows 11 22H2 及以后原生支持；Windows 10 与 Win11 21H2 上不生效",
    },
    ShowWeekdayInSystemTray: {
      content: "系统托盘显示星期",
      tooltip: "系统托盘时钟中显示星期几",
    },
    SeparateProcess: {
      content: "资源管理器单独进程中运行",
      tooltip: "控制资源管理器是否在单独的进程中运行",
    },
    DisableLinkName: { content: "创建快捷方式时隐藏快捷方式文字" },
    TaskbarGlomLevel: {
      content: "任务栏按钮合并方式",
      tooltip: "控制任务栏按钮的合并方式，例如始终合并、已满时合并或从不合并",
    },
    SearchboxTaskbarMode: {
      content: "搜索框样式",
      tooltip: "搜索框样式",
    },
    // ---------- WIN11 专有 ----------
    ExplorerClassicMode: { content: "恢复Windows10经典资源管理器" },
    StartShowClassicMode: {
      content: "恢复WIN10开始菜单（仅 Win11 早期版本有效）",
      tooltip:
        "Windows 11 正式版已移除对该设置的支持，勾选后通常不会生效；如需经典开始菜单请使用第三方工具（Open-Shell / StartAllBack）",
    },
    InprocServer32: { content: "恢复经典右键菜单" },
    TaskbarAl: { content: "设置任务栏居左显示" },
    TaskbarDa: {
      content: "隐藏小部件图标",
      tooltip:
        "隐藏 Windows 11 任务栏上的小部件图标。注意：Windows 11 24H2 及以后版本小部件已改为“资讯板”，实际表现可能不同。",
    },
  },
} as const;

const en: PageMessages<typeof zh> = {
  alertNoHost:
    "Not running in the desktop host, so the system optimization features are unavailable",
  cardComputer: "Computer",
  labelComputerName: "Computer name",
  placeholderComputerName: "Enter the new computer name",
  btnSaveComputerName: "Apply the change",
  hintRestartRequired:
    "A Windows restart is required for the change to take effect",
  groupSwitch: "Switch settings",
  groupBehavior: "Behavior settings",
  groupWin11: "Windows 11 only",
  win11Supported: "Supported by the current system",
  win11Unsupported: "Windows 11 only",
  optionTaskbarAlways: "Always combine",
  optionTaskbarWhenFull: "Combine when full",
  optionTaskbarNever: "Never combine",
  optionSearchHidden: "Hidden",
  optionSearchIcon: "Show the icon",
  optionSearchBox: "Show the search box by default",
  placeholderNotSet: "Not set",
  errReadSettings: "Failed to read the settings: {msg}",
  msgApplied: "{content} applied",
  msgAppliedRestartedExplorer:
    "{content} applied (Windows Explorer was restarted automatically)",
  errApplySetting: "Failed to apply the setting: {msg}",
  confirmUndoWithSnapshot:
    "The registry will be restored to its state at {time} (before the first change). Continue?",
  confirmUndoNoSnapshot:
    "The registry will be restored to its state before the first change. Continue?",
  confirmUndoOk: "Restore",
  msgUndoDone: "Restored {restored} registry setting(s).",
  msgUndoPartial:
    "Restored {restored} item(s); {failed} item(s) could not be restored (possibly no permission or taken over by system policy).",
  undoNoRecord: "There is nothing to restore.",
  undoFailed: "Failed to restore: {detail}",
  tooltipUndoWithSnapshot: "Restore the registry to its state at {time}",
  tooltipUndoNoSnapshot: "There is no change to undo yet",
  snapshotFallback: "before the first change",
  errComputerNameEmpty: "The computer name cannot be empty",
  msgComputerNameSaved:
    "The computer name was changed; restart Windows to apply it.",
  errSetComputerName: "Failed to change the computer name: {msg}",
  pickSharingFolderTitle: "Pick the folder to share",
  errPickFolder: "Failed to pick the folder: {msg}",
  msgExplorerRestarted: "Windows Explorer was restarted",
  msgShared: "Folder {folder} shared successfully",
  msgSharingCanceled: "Sharing removed: {name}",
  msgNetworkApplied: "The IP settings were applied",
  errRestartExplorer: "Failed to restart Windows Explorer: {msg}",
  confirmRestartTitle: "Dangerous operation",
  confirmRestartBody:
    "Restart the computer right now? Unsaved work will be lost.",
  confirmRestartOk: "Restart now",
  confirmRestartCancel: "Cancel",
  errRestartComputer: "Failed to restart the computer: {msg}",
  errOpenTool: "Failed to open the tool: {msg}",
  msgJunkDone: "Cleaned {done} item(s): {doneList}",
  msgJunkPartial:
    "Cleaned {done} item(s): {doneList}; {failedCount} item(s) skipped (mostly in use or no permission): {failedList}",
  msgJunkAllFailed: "The cleanup did not finish; every step failed: {failed}",
  exitCode: "exit code {code}",
  listSeparator: ", ",
  junkStep: {
    tempFiles: "Temporary files",
    systemTempFiles: "System temporary files",
    windowsLogs: "Windows logs",
    backupFiles: "System logs",
    dumpFiles: "Dump files",
    updateCache: "Update cache",
  },
  fail: {
    settingKeyRequired: "The setting key cannot be empty",
    toolUnknown: "Unknown system tool: {tool}",
    computerNameEmpty: "The computer name cannot be empty",
    shareFolderRequired: "Select the folder to share first",
    shareFolderNotExist: "The selected folder does not exist",
    shareTargetRequired: "Select the shared folder first",
    adapterRequired: "Select a network adapter first",
    ipInvalid: "Invalid IP address, please re-enter",
    maskInvalid: "Invalid subnet mask, please re-enter",
    dnsInvalid: "Invalid DNS server address, please re-enter",
    unknownSetting: "Unknown setting: {tag}",
    writeFailed: "Failed to change {name}",
    verifyFailed:
      "{name} was written but the read-back check failed; it may be overridden by system policy. Restart Windows Explorer and try again",
    exception: "Failed to write the setting: {detail}",
    win11Only:
      "This setting only works on Windows 11; the current system is Windows 10, so nothing was changed.",
    classicStartRemoved:
      "Microsoft removed the classic Start menu support in Windows 11 release versions (22H2 and later), so this setting has no effect on the current system. Use third-party tools (Open-Shell / StartAllBack) for a classic Start menu.",
    explorerClassicRemoved:
      "Windows 11 24H2 and later ignore this approach, so this setting has no effect on the current system.",
    iconReadFailed: "Failed to read the system icon resources: {detail}",
    iconMissing:
      'The system icon resource file does not exist: {path}. Run "sfc /scannow" to repair the system files and try again.',
    iconNoBlank:
      'No usable blank icon resource could be extracted from {path} (tried indexes {indexes}; the file is {size} bytes). Enabling this in such a state would replace desktop and folder icons with abnormal graphics, so it was blocked. Run "sfc /scannow" and "DISM /Online /Cleanup-Image /RestoreHealth" as administrator to repair the system files and try again.',
  },
  errReadSystemInfo: "Failed to read the system information: {msg}",
  errListAdapters: "Failed to enumerate the network adapters: {msg}",
  msgCopyOk: "Copied",
  errCopy: "Failed to copy: {msg}",
  btnReenumerate: "Re-enumerate the adapters",
  colAdapter: "Adapter",
  colMac: "MAC address",
  colIp: "IP address",
  colSubnet: "Subnet mask",
  colGateway: "Default gateway",
  colDns: "DNS",
  emptyAdapters: "No usable network adapter was found",
  placeholderSelectAdapter: "Pick a network adapter",
  labelDnsServer: "DNS server",
  btnSave: "Save",
  btnDhcp: "Obtain the IP address automatically",
  cardSystem: "System management",
  placeholderSharingFolder: "Path of the selected shared folder",
  btnPickFolder: "Pick folder",
  btnSetSharing: "Share it",
  btnCancelSharing: "Stop sharing",
  btnRestartExplorer: "Restart Windows Explorer",
  btnRestartComputer: "Restart the computer",
  btnOpenDeviceManager: "Open the Device Manager",
  btnOpenServices: "Open the Services",
  btnOpenControlPanel: "Open the Control Panel",
  btnCleanJunk: "Clean up system junk",
  btnSystemInfo: "System information",
  btnNetwork: "Network",
  btnReload: "Reload the data",
  btnUndo: "Undo the last optimization",
  btnReread: "Read again",
  btnCopyInfo: "Copy the information",
  infoProcessor: "Processor: ",
  infoMemory: "Memory: ",
  infoGraphics: "Graphics card: ",
  infoOs: "Operating system: ",
  infoDisk: "Disks: ",
  infoAdapters: "Network adapters: ",
  labelProcessor: "Processor",
  processorSummary: "Processors: {count}, architecture: {arch}",
  unknownArch: "Unknown",
  unknownProcessor: "Unknown processor",
  unknownGraphics: "Unknown graphics card",
  unknownDisk: "Unknown disk",
  unknownAdapter: "Unknown network adapter",
  diskLine: "{name} {format}, total {total} / free {available}",
  labelMemory: "Memory",
  labelGraphics: "Graphics card",
  labelOs: "Operating system",
  labelDisk: "Disks",
  emptySystemInfo: "Reading the system information…",
  setting: {
    // ---------- Switch settings ----------
    ShowCortanaButton: {
      content: "Hide Cortana",
      tooltip:
        "Controls whether the Cortana button is shown. Note: Windows 11 removed the Cortana taskbar button, so this only applies to Windows 10.",
    },
    TaskbarBadges: {
      content: "Hide badges on icons",
      tooltip: "Controls whether badges are shown on icons",
    },
    ShellFeedsTaskbarViewMode: {
      content: "Hide news and interests",
      tooltip:
        "Windows 10 only; on Windows 11 the equivalent is widgets (see the Windows 11 only group)",
    },
    ShellIcons: {
      content: "Hide shortcut arrow overlays",
      tooltip:
        "Hides the arrow overlay on desktop/File Explorer shortcuts; after writing, the icon cache is rebuilt and Explorer restarts, so the desktop may flicker briefly",
    },
    ShowTaskViewButton: {
      content: "Hide Task View",
      tooltip: "Controls whether the Task View button is shown",
    },
    PeopleBand: {
      content: "Hide People",
      tooltip:
        "Windows 10 only; Windows 11 has no People button on the taskbar",
    },
    ShowSuperHidden: {
      content: "Show super hidden files",
      tooltip:
        "Controls whether super hidden files (usually system files) are shown",
    },
    ShowHidden: {
      content: "Show hidden files",
      tooltip: "Controls whether hidden files and folders are shown",
    },
    HideFileExt: { content: "Show file extensions" },
    HibernateEnabledDefault: { content: "Disable system hibernation" },
    SystemRestore: { content: "Disable System Restore" },
    DisableLightDismiss: {
      content: "Close the Notification Center",
      tooltip:
        "Windows 10 only; the Windows 11 notification center ignores this setting",
    },
    AutoShareServer: { content: "Disable default shares" },
    SecurityHealthService: { content: "Disable Security Center" },
    NewStartPanel: {
      content: "Disable the firewall",
      tooltip:
        "Sets the startup type of the Windows Defender Firewall service (MpsSvc). Takes effect after a restart; if tamper protection is enabled, Windows may revert it automatically.",
    },
    WindowsUpdate: { content: "Disable Windows Update" },
    AllowToGetHelp: { content: "Disable Remote Assistance" },
    EnableLUA: { content: "Disable User Account Control (UAC)" },
    NoLockScreen: {
      content: "Disable the lock screen",
      tooltip:
        "Skips the lock screen and goes straight to the sign-in screen after boot/wake",
    },
    TipbandDesired: { content: "Enable the touch keyboard" },
    TouchpadDesired: {
      content: "Enable the touchpad",
      tooltip:
        "Only works on laptops with a precision touchpad driver; on desktops and most newer systems use Settings > Bluetooth & devices > Touchpad",
    },
    // ---------- Behavior settings ----------
    ShowComputer: { content: "Show This PC on the desktop" },
    ShowControlPanel: { content: "Show Control Panel on the desktop" },
    ShowNetwork: { content: "Show Network on the desktop" },
    LastActiveClick: {
      content: "Switch windows by clicking icons",
      tooltip:
        "Sets what clicking a combined taskbar button does: open the last active window or show thumbnails",
    },
    ShowSecondsInSystemClock: {
      content: "Show seconds in the clock",
      tooltip:
        "Shows seconds in the system tray clock. Note: natively supported on Windows 11 22H2 and later; does not work on Windows 10 or Windows 11 21H2",
    },
    ShowWeekdayInSystemTray: {
      content: "Show the weekday in the system tray",
      tooltip: "Shows the day of the week in the system tray clock",
    },
    SeparateProcess: {
      content: "Run Explorer in a separate process",
      tooltip: "Controls whether Explorer runs in its own process",
    },
    DisableLinkName: { content: "Hide shortcut text when creating shortcuts" },
    TaskbarGlomLevel: {
      content: "Taskbar button combining",
      tooltip:
        "Controls how taskbar buttons are combined, e.g. always, when full, or never",
    },
    SearchboxTaskbarMode: {
      content: "Search box style",
      tooltip: "Search box style",
    },
    // ---------- Windows 11 only ----------
    ExplorerClassicMode: {
      content: "Restore the classic Windows 10 File Explorer",
    },
    StartShowClassicMode: {
      content: "Restore the Windows 10 Start menu (early Windows 11 only)",
      tooltip:
        "Windows 11 release versions removed support for this setting, so it usually has no effect; use third-party tools (Open-Shell / StartAllBack) for a classic Start menu",
    },
    InprocServer32: { content: "Restore the classic context menu" },
    TaskbarAl: { content: "Align the taskbar to the left" },
    TaskbarDa: {
      content: "Hide the widgets icon",
      tooltip:
        'Hides the widgets icon on the Windows 11 taskbar. Note: from Windows 11 24H2 onward widgets became the "Widgets board", so the actual behavior may differ.',
    },
  },
};

export default { zh, en };

