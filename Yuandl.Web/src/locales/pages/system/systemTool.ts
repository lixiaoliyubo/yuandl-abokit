/**
 * 系统工具（SystemToolView）—— 页面文案 + 工具按钮标签
 * ---------------------------------------------------------------------------
 * 命名空间：`systemTool`
 *
 * 说明：按钮标签与分组标题原本写在 `src/utils/systemTools.ts` 里（中文常量），
 * 现已改为 `labelKey` / `titleKey` 存词条 key，视图里用 `$t(...)` 取值。
 */

import type { PageMessages } from '../../catalog-types/types'

const zh = {
  group: {
    common: '常用',
    config: '配置',
    performanceSecurity: '性能和安全',
    network: '网络',
  },
  tool: {
    cmd: '命令提示符',
    linuxShell: 'LinuxShell',
    powerShell: 'PowerShell',
    taskManager: '任务管理器',
    registryEditor: '注册表',
    services: '服务管理',
    computerName: '计算机名',
    environmentVariables: '环境变量',
    programsAndFeatures: '程序管理',
    calculator: '计算器',
    installedApps: '已安装的应用',
    recentItems: '历史记录',
    systemInformation: '系统信息',
    windowsVersion: '系统版本',
    desktopIcons: '桌面图标',
    taskScheduler: '计划任务',
    deviceManager: '设备管理',
    diskManagement: '磁盘管理',
    dateTime: '时间日期',
    wallpaper: '墙纸',
    credentialManager: '凭据管理',
    uacSettings: 'UAC 设置',
    localUsersAndGroups: '用户管理',
    securityPolicy: '安全策略',
    groupPolicy: '组策略',
    eventViewer: '事件查看',
    performanceMonitor: '性能监视',
    performanceOptions: '性能设置',
    resourceMonitor: '资源监视',
    powerOptions: '电源设置',
    certificates: '证书管理',
    hostsFile: 'Hosts 文件',
    internetOptions: '代理设置',
    firewall: '防火墙',
    ipv6: 'IPv6',
    ipv4: 'IPv4',
    routingTable: '路由表',
    networkConnections: '网络连接',
    sharedFolders: '共享',
    netstat: 'netstat',
    bluetooth: '蓝牙',
  },
  messages: {
    bridgeUnavailable: '宿主桥接不可用',
    launchFailed: '启动失败：{msg}',
  },
} as const

const en: PageMessages<typeof zh> = {
  group: {
    common: 'Common',
    config: 'Configuration',
    performanceSecurity: 'Performance & Security',
    network: 'Network',
  },
  tool: {
    cmd: 'Command Prompt',
    linuxShell: 'LinuxShell',
    powerShell: 'PowerShell',
    taskManager: 'Task Manager',
    registryEditor: 'Registry Editor',
    services: 'Services',
    computerName: 'Computer Name',
    environmentVariables: 'Environment Variables',
    programsAndFeatures: 'Programs and Features',
    calculator: 'Calculator',
    installedApps: 'Installed Apps',
    recentItems: 'Recent Items',
    systemInformation: 'System Information',
    windowsVersion: 'Windows Version',
    desktopIcons: 'Desktop Icons',
    taskScheduler: 'Task Scheduler',
    deviceManager: 'Device Manager',
    diskManagement: 'Disk Management',
    dateTime: 'Date & Time',
    wallpaper: 'Wallpaper',
    credentialManager: 'Credential Manager',
    uacSettings: 'UAC Settings',
    localUsersAndGroups: 'Local Users and Groups',
    securityPolicy: 'Security Policy',
    groupPolicy: 'Group Policy',
    eventViewer: 'Event Viewer',
    performanceMonitor: 'Performance Monitor',
    performanceOptions: 'Performance Options',
    resourceMonitor: 'Resource Monitor',
    powerOptions: 'Power Options',
    certificates: 'Certificates',
    hostsFile: 'Hosts File',
    internetOptions: 'Internet Options',
    firewall: 'Windows Firewall',
    ipv6: 'IPv6',
    ipv4: 'IPv4',
    routingTable: 'Routing Table',
    networkConnections: 'Network Connections',
    sharedFolders: 'Shared Folders',
    netstat: 'netstat',
    bluetooth: 'Bluetooth',
  },
  messages: {
    bridgeUnavailable: 'Host bridge is unavailable',
    launchFailed: 'Failed to launch: {msg}',
  },
}

export default { zh, en }
