/**
 * winServices 页的词条（中文 / English 成对）。
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 */

import type { PageMessages } from "../catalog-types/types";

const zh = {
  tabServices: "Windows 服务",
  tabTasks: "计划任务",
  searchPlaceholder: "搜索名称…",
  refresh: "刷新",
  colDisplayName: "显示名",
  colServiceName: "服务名",
  colStatus: "状态",
  colStartType: "启动类型",
  colActions: "操作",
  colTaskName: "任务名",
  colNextRun: "下次运行",
  actionStart: "启动",
  actionStop: "停止",
  actionRestart: "重启",
  actionRun: "运行",
  actionEnd: "结束",
  actionEnable: "启用",
  actionDisable: "禁用",
  actionDelete: "删除",
  statusRunning: "运行中",
  statusStopped: "已停止",
  statusPaused: "已暂停",
  statusStarting: "启动中",
  statusStopping: "停止中",
  confirmTitle: "确认",
  confirmService: "确定{verb}服务「{name}」（{id}）？",
  confirmTask: "确定对任务「{name}」执行「{verb}」？",
  serviceOk: "{verb}成功，当前状态：{status}",
  serviceFailed: "{verb}失败：{msg}",
  taskOk: "{verb}成功",
  loadServicesFailed: "读取服务失败：{msg}",
  loadTasksFailed: "读取计划任务失败：{msg}",
  readyState: "准备就绪",
  errors: {
    serviceNameRequired: "服务名不能为空",
    taskNameRequired: "任务名不能为空",
  },
} as const;

const en: PageMessages<typeof zh> = {
  tabServices: "Windows services",
  tabTasks: "Scheduled tasks",
  searchPlaceholder: "Search by name…",
  refresh: "Refresh",
  colDisplayName: "Display name",
  colServiceName: "Service name",
  colStatus: "Status",
  colStartType: "Start type",
  colActions: "Actions",
  colTaskName: "Task name",
  colNextRun: "Next run",
  actionStart: "Start",
  actionStop: "Stop",
  actionRestart: "Restart",
  actionRun: "Run",
  actionEnd: "End",
  actionEnable: "Enable",
  actionDisable: "Disable",
  actionDelete: "Delete",
  statusRunning: "Running",
  statusStopped: "Stopped",
  statusPaused: "Paused",
  statusStarting: "Starting",
  statusStopping: "Stopping",
  confirmTitle: "Confirm",
  confirmService: '{verb} the service "{name}" ({id})?',
  confirmTask: '{verb} the task "{name}"?',
  serviceOk: "{verb} succeeded, current status: {status}",
  serviceFailed: "{verb} failed: {msg}",
  taskOk: "{verb} succeeded",
  loadServicesFailed: "Failed to load services: {msg}",
  loadTasksFailed: "Failed to load scheduled tasks: {msg}",
  readyState: "Ready",
  errors: {
    serviceNameRequired: "The service name cannot be empty",
    taskNameRequired: "The task name cannot be empty",
  },
};

export default { zh, en };

