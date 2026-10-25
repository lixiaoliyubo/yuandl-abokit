/**
 * 前端环境部署（FrontEnvDevView）—— 页面文案
 * ---------------------------------------------------------------------------
 * 命名空间：`frontEnvDev`
 *
 * 🔴 **数据 vs 文案**：步骤名 / 步骤参数 / 宿主回推的当前步骤与进度文本
 *    都是**宿主数据**，不翻译；本页只翻译界面文案（按钮、状态标签、进度状态、
 *    警告与提示消息）。
 *
 * 🔴 **进度状态用独立字段**：进度文案经 `t()` 取值后**不能再与中文字面量比较**，
 *    所以页面用 `progressState`（ready / preparing / running / canceled / failed / done）
 *    驱动文案与进度条状态。
 */

import type { PageMessages } from '../catalog-types/types'

const zh = {
  // ---- 顶部工具条 ----
  rootDirLabel: "部署根目录",
  admin: "管理员权限",
  nonAdmin: "非管理员",
  startDeploy: "开始部署",
  cancelDeploy: "取消",

  // ---- 非管理员告警 ----
  notAdminTitle: "未以管理员身份运行",
  notAdminDesc: "设置系统环境变量与系统 Path 需要管理员权限。建议关闭程序，右键以管理员身份运行后再部署。",

  // ---- 进度 ----
  progressReady: "准备就绪",
  progressPreparing: "准备中…",
  progressRunning: "部署中…",
  progressCanceled: "部署已取消",
  progressFailed: "部署失败",
  progressDone: "部署完成",
  stepNotStarted: "未开始",
  currentStep: "当前步骤：{step}",

  // ---- 步骤清单 ----
  stepsTitle: "部署步骤（可自由勾选）：",
  stepsSummary: "共 {total} 步，已选 {selected} 步 · 镜像源 {registry}",
  statusRunning: "执行中",
  statusDone: "已完成",
  statusFailed: "失败",
  statusWaiting: "等待",
  warnText: "⚠️ 部署会写入系统级环境变量与 Path，属不可撤销操作，请确认后再执行。部署完成后需重新启动命令行窗口才能生效。",

  // ---- 日志 ----
  logEmpty: "部署日志将显示在这里。",

  // ---- 提示消息 ----
  noHost: "当前环境没有宿主桥接，环境部署不可用",
  needRootDir: "请选择部署根目录",
  needStep: "请至少勾选一个部署步骤",
  adminLogWarn: "⚠️ 警告：程序当前未以管理员权限运行！",
  adminLogNeed: "部分操作（如设置系统环境变量）需要管理员权限才能成功执行。",
  adminLogAdvice: "建议：关闭程序，右键点击程序图标，选择「以管理员身份运行」。",
  adminConfirmTitle: "权限提示",
  adminConfirmBody: "程序当前未以管理员身份运行，这可能导致环境变量设置失败。\n是否继续执行部署？",
  adminConfirmOk: "继续执行",
  adminConfirmCancel: "取消",
  canceledLog: "❌ 部署操作已由用户取消。",
  cancelRequested: "已请求取消部署…",
  doneCanceled: "部署已取消",
  deployError: "环境部署过程中发生错误：{msg}",
  doneSuccess: "环境部署已完成！\n\n注意：环境变量设置需要重新启动命令行窗口才能生效。",
} as const

const en: PageMessages<typeof zh> = {
  rootDirLabel: "Deployment root directory",
  admin: "Administrator",
  nonAdmin: "Not elevated",
  startDeploy: "Start deployment",
  cancelDeploy: "Cancel",

  notAdminTitle: "Not running as administrator",
  notAdminDesc: "Setting system environment variables and the system Path requires administrator rights. Close the app, run it as administrator, then deploy.",

  progressReady: "Ready",
  progressPreparing: "Preparing…",
  progressRunning: "Deploying…",
  progressCanceled: "Deployment canceled",
  progressFailed: "Deployment failed",
  progressDone: "Deployment completed",
  stepNotStarted: "Not started",
  currentStep: "Current step: {step}",

  stepsTitle: "Deployment steps (tick them freely):",
  stepsSummary: "{total} steps in total, {selected} selected · registry {registry}",
  statusRunning: "Running",
  statusDone: "Done",
  statusFailed: "Failed",
  statusWaiting: "Waiting",
  warnText: "⚠️ The deployment writes system-level environment variables and the system Path, which cannot be undone. Confirm before running it. A new command prompt is required afterwards for the changes to take effect.",

  logEmpty: "The deployment log will show up here.",

  noHost: "There is no host bridge in this environment, so environment deployment is unavailable",
  needRootDir: "Please pick a deployment root directory",
  needStep: "Please tick at least one deployment step",
  adminLogWarn: "⚠️ Warning: the app is not running with administrator rights!",
  adminLogNeed: "Some operations (such as setting system environment variables) only succeed with administrator rights.",
  adminLogAdvice: "Suggestion: close the app, right-click its icon and choose Run as administrator.",
  adminConfirmTitle: "Permission notice",
  adminConfirmBody: "The app is not running with administrator rights, so setting environment variables may fail.\nContinue with the deployment?",
  adminConfirmOk: "Continue",
  adminConfirmCancel: "Cancel",
  canceledLog: "❌ The deployment was canceled by the user.",
  cancelRequested: "Cancellation requested…",
  doneCanceled: "Deployment canceled",
  deployError: "An error occurred during the deployment: {msg}",
  doneSuccess: "The environment deployment finished!\n\nNote: the environment variables only take effect after you open a new command prompt.",
}

export default { zh, en }
