/**
 * Iis 页的词条（中文 / English 成对）。
 * `PageMessages<typeof zh>` 在编译期保证 en 与 zh 同构。
 * 🔴 词条里不要裸写保留字符（@、{、|）：需要时按项目约定转义。
 */
import type { PageMessages } from '../../catalog-types/types'

const zh = {
  hostUnavailable: '宿主不可用，无法读取本机 IIS',

  // ---- 未安装降级 ----
  notInstalledTitle: '本机未安装 IIS',
  notInstalledHint: '检测不到 IIS 配置（applicationHost.config 不存在）。安装「Internet Information Services」功能后重启本应用即可管理站点与应用池。',
  installHintWin11: '安装路径：控制面板 → 程序 → 启用或关闭 Windows 功能 → Internet Information Services',

  // ---- 概要 ----
  versionLabel: 'IIS 版本',
  siteCountLabel: '站点',
  poolCountLabel: '应用池',
  refresh: '刷新',

  // ---- 站点表 ----
  sitesCard: '站点',
  colSiteId: 'ID',
  colSiteName: '站点名',
  colSiteState: '状态',
  colAppPool: '应用池',
  colPhysicalPath: '物理路径',
  colBindings: '绑定',
  colOps: '操作',
  siteStarted: '运行中',
  siteStopped: '已停止',
  siteStarting: '启动中',
  siteStopping: '停止中',
  siteUnknown: '未知',
  startSite: '启动',
  stopSite: '停止',
  confirmSiteStopTitle: '停止站点',
  confirmSiteStop: '停止站点「{name}」会使所有绑定域名立即不可访问。确定继续？',
  siteStartedTip: '站点已启动',
  siteStoppedTip: '站点已停止',
  emptySites: '没有任何站点',

  // ---- 应用池表 ----
  poolsCard: '应用池',
  colPoolName: '应用池名',
  colPoolState: '状态',
  colRuntime: '运行时',
  colPipeline: '管线模式',
  colStartMode: '启动模式',
  colWorkers: '工作进程',
  poolStarted: '运行中',
  poolStopped: '已停止',
  pipelineIntegrated: '集成',
  pipelineClassic: '经典',
  startModeOnDemand: '按需',
  startModeAlways: '常驻',
  startPool: '启动',
  stopPool: '停止',
  recyclePool: '回收',
  confirmRecycleTitle: '回收应用池',
  confirmRecycle: '回收「{name}」会重启其工作进程，进行中的请求会中断。确定继续？',
  poolStartedTip: '应用池已启动',
  poolStoppedTip: '应用池已停止',
  poolRecycledTip: '应用池已回收',
  emptyPools: '没有任何应用池',

  noManagedCode: '无托管代码',
  loadFailed: '加载失败',
  adminRequiredHint: '启停 / 回收需要管理员权限；当前会话以普通权限运行，只能查看。',
}

const en: PageMessages<typeof zh> = {
  hostUnavailable: 'Host unavailable; local IIS cannot be read',

  notInstalledTitle: 'IIS is not installed on this machine',
  notInstalledHint:
    'The IIS configuration (applicationHost.config) was not found. Install the "Internet Information Services" Windows feature and restart this app to manage sites and app pools.',
  installHintWin11:
    'Install via: Control Panel → Programs → Turn Windows features on or off → Internet Information Services',

  versionLabel: 'IIS version',
  siteCountLabel: 'Sites',
  poolCountLabel: 'App pools',
  refresh: 'Refresh',

  sitesCard: 'Sites',
  colSiteId: 'ID',
  colSiteName: 'Site',
  colSiteState: 'State',
  colAppPool: 'App pool',
  colPhysicalPath: 'Physical path',
  colBindings: 'Bindings',
  colOps: 'Actions',
  siteStarted: 'Started',
  siteStopped: 'Stopped',
  siteStarting: 'Starting',
  siteStopping: 'Stopping',
  siteUnknown: 'Unknown',
  startSite: 'Start',
  stopSite: 'Stop',
  confirmSiteStopTitle: 'Stop site',
  confirmSiteStop:
    'Stopping site "{name}" makes all its bindings unreachable immediately. Continue?',
  siteStartedTip: 'Site started',
  siteStoppedTip: 'Site stopped',
  emptySites: 'No sites',

  poolsCard: 'Application Pools',
  colPoolName: 'Pool',
  colPoolState: 'State',
  colRuntime: 'Runtime',
  colPipeline: 'Pipeline',
  colStartMode: 'Start mode',
  colWorkers: 'Workers',
  poolStarted: 'Started',
  poolStopped: 'Stopped',
  pipelineIntegrated: 'Integrated',
  pipelineClassic: 'Classic',
  startModeOnDemand: 'On demand',
  startModeAlways: 'Always running',
  startPool: 'Start',
  stopPool: 'Stop',
  recyclePool: 'Recycle',
  confirmRecycleTitle: 'Recycle app pool',
  confirmRecycle:
    'Recycling "{name}" restarts its worker processes and aborts in-flight requests. Continue?',
  poolStartedTip: 'App pool started',
  poolStoppedTip: 'App pool stopped',
  poolRecycledTip: 'App pool recycled',
  emptyPools: 'No application pools',

  noManagedCode: 'No managed code',
  loadFailed: 'Load failed',
  adminRequiredHint:
    'Start / stop / recycle require administrator rights; this session runs unprivileged and can only view.',
}

export default { zh, en }
