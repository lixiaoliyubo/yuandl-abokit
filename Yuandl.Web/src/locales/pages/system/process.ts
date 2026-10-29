/**
 * process 页的词条（中文 / English 成对）。
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 *
 * 结构说明：
 * - 进程名、路径、命令行是**被展示的数据**，不翻译、不入词条；
 * - 单位（GB / MB / KB / B）是技术量纲，不翻译。
 */

import type { PageMessages } from '../../catalog-types/types'

const zh = {
  refresh: "刷新",
  processCount: "共 {count} 个进程",
  colIcon: "图标",
  colId: "ID",
  colName: "名称",
  colMemory: "内存",
  colPath: "路径",
  colCommandLine: "命令行",
  colActions: "操作",
  kill: "结束进程",
  errRefresh: "刷新失败：{msg}",
  errKill: "结束进程失败：{msg}",
  killed: "进程 {name} (ID: {id}) 已结束",
  columns: "列设置",
  columnsDiagnostic: "排查类列",
  columnsHint: "父进程与启动时间默认隐藏，勾选后记住选择。",
  colParent: "父进程",
  colStartTime: "启动时间",
  exited: "已退出",
  filterChildOf: "只看 {name} 的子进程",
  focusedPid: "已定位到 PID {pid}",
  clear: "清除",
  uptimeDaysHours: "已运行 {d} 天 {h} 小时",
  uptimeHoursMinutes: "已运行 {h} 小时 {m} 分",
  uptimeMinutes: "已运行 {m} 分",
} as const

const en: PageMessages<typeof zh> = {
  refresh: "Refresh",
  processCount: "{count} processes in total",
  colIcon: "Icon",
  colId: "ID",
  colName: "Name",
  colMemory: "Memory",
  colPath: "Path",
  colCommandLine: "Command line",
  colActions: "Actions",
  kill: "Kill process",
  errRefresh: "Failed to refresh: {msg}",
  errKill: "Failed to kill the process: {msg}",
  killed: "Process {name} (ID: {id}) has been terminated",
  columns: "Columns",
  columnsDiagnostic: "Diagnostic columns",
  columnsHint: "Parent process and start time stay hidden by default; your choice is remembered.",
  colParent: "Parent",
  colStartTime: "Started at",
  exited: "exited",
  filterChildOf: "Only children of {name}",
  focusedPid: "Focused PID {pid}",
  clear: "Clear",
  uptimeDaysHours: "Up {d}d {h}h",
  uptimeHoursMinutes: "Up {h}h {m}m",
  uptimeMinutes: "Up {m}m",
}

export default { zh, en }
