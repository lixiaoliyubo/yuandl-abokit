/**
 * 系统工具 —— 快捷启动命令（转录旧版 SystemToolPageViewModel 的 OnButtonClick）
 * ----------------------------------------------------------------------------
 * 每个按钮对应 `ProcessHelper.ShellRun(exe, args, workingDirectory)`。
 * workingDirectory 为 `@system32` 时由桥接层替换成系统 System32 路径。
 */

export interface SystemTool {
  label: string
  exe: string
  args: string
  /** `@system32` → 桥接层替换成 System32 路径 */
  workingDirectory?: string
}

export interface SystemToolGroup {
  title: string
  items: SystemTool[]
}

export const SYSTEM_TOOLS: SystemToolGroup[] = [
  {
    title: '常用',
    items: [
      { label: '命令提示符', exe: 'cmd.exe', args: '/k cd /d %userprofile%' },
      { label: 'LinuxShell', exe: 'wsl.exe', args: '' },
      { label: 'PowerShell', exe: 'powershell.exe', args: '' },
      { label: '任务管理器', exe: 'taskmgr.exe', args: '' },
      { label: '注册表', exe: 'regedit.exe', args: '' },
      { label: '服务管理', exe: 'services.msc', args: '' },
      { label: '计算机名', exe: 'SystemPropertiesComputerName.exe', args: '' },
      { label: '环境变量', exe: 'SystemPropertiesAdvanced.exe', args: '' },
      { label: '程序管理', exe: 'control.exe', args: 'appwiz.cpl' },
      { label: '计算器', exe: 'calc.exe', args: '' },
      { label: '已安装的应用', exe: 'explorer.exe', args: 'shell:::{4234d49b-0245-4df3-b780-3893943456e1}' },
      { label: '历史记录', exe: 'cmd.exe', args: '/k start %APPDATA%\\Microsoft\\Windows\\Recent && exit' },
    ],
  },
  {
    title: '配置',
    items: [
      { label: '系统信息', exe: 'cmd.exe', args: '/c systeminfo |more & pause', workingDirectory: '@system32' },
      { label: '系统版本', exe: 'winver.exe', args: '' },
      { label: '桌面图标', exe: 'rundll32.exe', args: 'shell32.dll,Control_RunDLL desk.cpl,,0' },
      { label: '计划任务', exe: 'mmc.exe', args: 'taskschd.msc' },
      { label: '设备管理', exe: 'mmc.exe', args: 'devmgmt.msc' },
      { label: '磁盘管理', exe: 'mmc.exe', args: 'diskmgmt.msc' },
      { label: '时间日期', exe: 'control.exe', args: 'date/time' },
      { label: '墙纸', exe: 'control.exe', args: '/name Microsoft.Personalization /page pageWallpaper' },
    ],
  },
  {
    title: '性能和安全',
    items: [
      { label: '凭据管理', exe: 'control.exe', args: '/name Microsoft.CredentialManager' },
      { label: 'UAC 设置', exe: 'UserAccountControlSettings.exe', args: '' },
      { label: '用户管理', exe: 'mmc.exe', args: 'lusrmgr.msc' },
      { label: '安全策略', exe: 'mmc.exe', args: 'secpol.msc' },
      { label: '组策略', exe: 'mmc.exe', args: 'gpedit.msc' },
      { label: '事件查看', exe: 'mmc.exe', args: 'eventvwr.msc' },
      { label: '性能监视', exe: 'perfmon.exe', args: '' },
      { label: '性能设置', exe: 'SystemPropertiesPerformance.exe', args: '' },
      { label: '资源监视', exe: 'resmon.exe', args: '' },
      { label: '电源设置', exe: 'control.exe', args: 'powercfg.cpl,,3' },
      { label: '证书管理', exe: 'mmc.exe', args: 'certmgr.msc' },
    ],
  },
  {
    title: '网络',
    items: [
      { label: 'Hosts 文件', exe: 'notepad.exe', args: 'C:\\Windows\\System32\\drivers\\etc\\hosts' },
      { label: '代理设置', exe: 'rundll32.exe', args: 'shell32.dll,Control_RunDLL inetcpl.cpl,,4' },
      { label: '防火墙', exe: 'control.exe', args: 'firewall.cpl' },
      { label: 'IPv6', exe: 'cmd.exe', args: '/k ipconfig | findstr /i ipv6', workingDirectory: '@system32' },
      { label: 'IPv4', exe: 'cmd.exe', args: '/k ipconfig | findstr /i ipv4', workingDirectory: '@system32' },
      { label: '路由表', exe: 'cmd.exe', args: '/k route print' },
      { label: '网络连接', exe: 'control.exe', args: 'ncpa.cpl' },
      { label: '共享', exe: 'mmc.exe', args: 'fsmgmt.msc' },
      { label: 'netstat', exe: 'cmd.exe', args: '/k netstat -ano', workingDirectory: '@system32' },
      { label: '蓝牙', exe: 'explorer.exe', args: 'shell:::{28803F59-3A75-4058-995F-4EE5503B023C}' },
    ],
  },
]
