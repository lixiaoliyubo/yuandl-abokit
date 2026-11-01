/**
 * 系统工具 —— 快捷启动命令
 * 每个按钮对应 `ProcessHelper.ShellRun(exe, args, workingDirectory)`。
 * workingDirectory 为 `@system32` 时由桥接层替换成系统 System32 路径。
 *
 * ⚠️ 标签与分组标题为 i18n 词条 key（`labelKey` / `titleKey`），
 *    视图里用 `$t(...)` 取值；文案本体在 `src/locales/pages/systemTool.ts`。
 */

export interface SystemTool {
  /** 按钮文案的 i18n 词条 key（如 `pages.systemTool.tool.cmd`），非文案本身 */
  labelKey: string
  /** 要启动的可执行文件名或 `.msc`/`.cpl` 组件名，原样传给 `ShellRun` */
  exe: string
  /** 命令行参数；为空串表示不传参 */
  args: string
  /** `@system32` → 桥接层替换成 System32 路径 */
  workingDirectory?: string
}

export interface SystemToolGroup {
  /** 分组标题的 i18n 词条 key（如 `pages.systemTool.group.common`） */
  titleKey: string
  /** 该分组下的工具按钮列表，按展示顺序排列 */
  items: SystemTool[]
}

export const SYSTEM_TOOLS: SystemToolGroup[] = [
  {
    titleKey: 'pages.systemTool.group.common',
    items: [
      { labelKey: 'pages.systemTool.tool.cmd', exe: 'cmd.exe', args: '/k cd /d %userprofile%' },
      { labelKey: 'pages.systemTool.tool.linuxShell', exe: 'wsl.exe', args: '' },
      { labelKey: 'pages.systemTool.tool.powerShell', exe: 'powershell.exe', args: '' },
      { labelKey: 'pages.systemTool.tool.taskManager', exe: 'taskmgr.exe', args: '' },
      { labelKey: 'pages.systemTool.tool.registryEditor', exe: 'regedit.exe', args: '' },
      { labelKey: 'pages.systemTool.tool.services', exe: 'services.msc', args: '' },
      { labelKey: 'pages.systemTool.tool.computerName', exe: 'SystemPropertiesComputerName.exe', args: '' },
      { labelKey: 'pages.systemTool.tool.environmentVariables', exe: 'SystemPropertiesAdvanced.exe', args: '' },
      { labelKey: 'pages.systemTool.tool.programsAndFeatures', exe: 'control.exe', args: 'appwiz.cpl' },
      { labelKey: 'pages.systemTool.tool.calculator', exe: 'calc.exe', args: '' },
      { labelKey: 'pages.systemTool.tool.installedApps', exe: 'explorer.exe', args: 'shell:::{4234d49b-0245-4df3-b780-3893943456e1}' },
      { labelKey: 'pages.systemTool.tool.recentItems', exe: 'cmd.exe', args: '/k start %APPDATA%\\Microsoft\\Windows\\Recent && exit' },
    ],
  },
  {
    titleKey: 'pages.systemTool.group.config',
    items: [
      { labelKey: 'pages.systemTool.tool.systemInformation', exe: 'cmd.exe', args: '/c systeminfo |more & pause', workingDirectory: '@system32' },
      { labelKey: 'pages.systemTool.tool.windowsVersion', exe: 'winver.exe', args: '' },
      { labelKey: 'pages.systemTool.tool.desktopIcons', exe: 'rundll32.exe', args: 'shell32.dll,Control_RunDLL desk.cpl,,0' },
      { labelKey: 'pages.systemTool.tool.taskScheduler', exe: 'mmc.exe', args: 'taskschd.msc' },
      { labelKey: 'pages.systemTool.tool.deviceManager', exe: 'mmc.exe', args: 'devmgmt.msc' },
      { labelKey: 'pages.systemTool.tool.diskManagement', exe: 'mmc.exe', args: 'diskmgmt.msc' },
      { labelKey: 'pages.systemTool.tool.dateTime', exe: 'control.exe', args: 'date/time' },
      { labelKey: 'pages.systemTool.tool.wallpaper', exe: 'control.exe', args: '/name Microsoft.Personalization /page pageWallpaper' },
    ],
  },
  {
    titleKey: 'pages.systemTool.group.performanceSecurity',
    items: [
      { labelKey: 'pages.systemTool.tool.credentialManager', exe: 'control.exe', args: '/name Microsoft.CredentialManager' },
      { labelKey: 'pages.systemTool.tool.uacSettings', exe: 'UserAccountControlSettings.exe', args: '' },
      { labelKey: 'pages.systemTool.tool.localUsersAndGroups', exe: 'mmc.exe', args: 'lusrmgr.msc' },
      { labelKey: 'pages.systemTool.tool.securityPolicy', exe: 'mmc.exe', args: 'secpol.msc' },
      { labelKey: 'pages.systemTool.tool.groupPolicy', exe: 'mmc.exe', args: 'gpedit.msc' },
      { labelKey: 'pages.systemTool.tool.eventViewer', exe: 'mmc.exe', args: 'eventvwr.msc' },
      { labelKey: 'pages.systemTool.tool.performanceMonitor', exe: 'perfmon.exe', args: '' },
      { labelKey: 'pages.systemTool.tool.performanceOptions', exe: 'SystemPropertiesPerformance.exe', args: '' },
      { labelKey: 'pages.systemTool.tool.resourceMonitor', exe: 'resmon.exe', args: '' },
      { labelKey: 'pages.systemTool.tool.powerOptions', exe: 'control.exe', args: 'powercfg.cpl,,3' },
      { labelKey: 'pages.systemTool.tool.certificates', exe: 'mmc.exe', args: 'certmgr.msc' },
    ],
  },
  {
    titleKey: 'pages.systemTool.group.network',
    items: [
      { labelKey: 'pages.systemTool.tool.hostsFile', exe: 'notepad.exe', args: 'C:\\Windows\\System32\\drivers\\etc\\hosts' },
      { labelKey: 'pages.systemTool.tool.internetOptions', exe: 'rundll32.exe', args: 'shell32.dll,Control_RunDLL inetcpl.cpl,,4' },
      { labelKey: 'pages.systemTool.tool.firewall', exe: 'control.exe', args: 'firewall.cpl' },
      { labelKey: 'pages.systemTool.tool.ipv6', exe: 'cmd.exe', args: '/k ipconfig | findstr /i ipv6', workingDirectory: '@system32' },
      { labelKey: 'pages.systemTool.tool.ipv4', exe: 'cmd.exe', args: '/k ipconfig | findstr /i ipv4', workingDirectory: '@system32' },
      { labelKey: 'pages.systemTool.tool.routingTable', exe: 'cmd.exe', args: '/k route print' },
      { labelKey: 'pages.systemTool.tool.networkConnections', exe: 'control.exe', args: 'ncpa.cpl' },
      { labelKey: 'pages.systemTool.tool.sharedFolders', exe: 'mmc.exe', args: 'fsmgmt.msc' },
      { labelKey: 'pages.systemTool.tool.netstat', exe: 'cmd.exe', args: '/k netstat -ano', workingDirectory: '@system32' },
      { labelKey: 'pages.systemTool.tool.bluetooth', exe: 'explorer.exe', args: 'shell:::{28803F59-3A75-4058-995F-4EE5503B023C}' },
    ],
  },
]
