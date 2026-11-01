/**
 * 前端环境部署（FrontEnvDevView）—— 页面文案
 * ---------------------------------------------------------------------------
 * 命名空间：`frontEnvDev`
 *
 * 🔴 **数据 vs 文案**：宿主只回受控标识符（步骤 Id、目录/变量名等参数）与
 *    日志词条键；步骤名、进度文本、日志模板**全部**由本文件的 `steps.*` / `log.*` 渲染。
 *    只有工具原始输出（cmd.exe 的 stdout）按约定豁免翻译，原样展示。
 *
 * 🔴 **进度状态用独立字段**：进度文案经 `t()` 取值后**不能再与中文字面量比较**，
 *    所以页面用 `progressState`（ready / preparing / running / canceled / failed / done）
 *    驱动文案与进度条状态。
 */

import type { PageMessages } from "../../catalog-types/types";

const zh = {
  // ---- 顶部工具条 ----
  rootDirLabel: "部署根目录",
  admin: "管理员权限",
  nonAdmin: "非管理员",
  startDeploy: "开始部署",

  // ---- 非管理员告警 ----
  notAdminTitle: "未以管理员身份运行",
  notAdminDesc:
    "设置系统环境变量与系统 Path 需要管理员权限。建议关闭程序，右键以管理员身份运行后再部署。",

  // ---- 进度 ----
  progressReady: "准备就绪",
  progressPreparing: "准备中…",
  progressRunning: "部署中…",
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
  warnText:
    "⚠️ 部署会写入系统级环境变量与 Path，属不可撤销操作，请确认后再执行。部署完成后需重新启动命令行窗口才能生效。",

  // ---- 日志 ----
  logEmpty: "部署日志将显示在这里。",

  // ---- 提示消息 ----
  noHost: "当前环境没有宿主桥接，环境部署不可用",
  needRootDir: "请选择部署根目录",
  needStep: "请至少勾选一个部署步骤",
  adminLogWarn: "⚠️ 警告：程序当前未以管理员权限运行！",
  adminLogNeed: "部分操作（如设置系统环境变量）需要管理员权限才能成功执行。",
  adminLogAdvice:
    "建议：关闭程序，右键点击程序图标，选择「以管理员身份运行」。",
  adminConfirmTitle: "权限提示",
  adminConfirmBody:
    "程序当前未以管理员身份运行，这可能导致环境变量设置失败。\n是否继续执行部署？",
  adminConfirmOk: "继续执行",
  adminConfirmCancel: "取消",
  canceledLog: "❌ 部署操作已由用户取消。",
  cancelRequested: "已请求取消部署…",
  doneCanceled: "部署已取消",
  deployError: "环境部署过程中发生错误：{msg}",
  doneSuccess:
    "环境部署已完成！\n\n注意：环境变量设置需要重新启动命令行窗口才能生效。",

  // ---- 进度（按步骤标识渲染） ----
  progressStep: "正在执行：{step}（{index}/{total}）",

  // ---- 步骤清单（宿主只回 Id，文案全在前端） ----
  steps: {
    createDirs: {
      name: "创建目录结构",
      hint: "在根目录下建立 pnpm / npm 的 store、global、cache 等目录",
    },
    installPnpm: {
      name: "全局安装 pnpm",
      hint: "cmd.exe /c npm i -g pnpm",
    },
    setRegistry: {
      name: "设置 npm/pnpm 淘宝源",
      hint: "pnpm/npm config set registry http://registry.npm.taobao.org",
    },
    configDirs: {
      name: "配置 npm/pnpm 全局目录",
      hint: "pnpm store-dir / global-dir / state-dir / cache-dir；npm prefix / cache",
    },
    javaHome: {
      name: "设置 JAVA_HOME 环境变量",
      hint: "JAVA_HOME = [Root]\\Android\\Java\\jdk-17",
    },
    androidEnv: {
      name: "设置 Android 相关环境变量",
      hint: "ANDROID_HOME / ANDROID_SDK_ROOT / ANDROID_SDK_HOME / ANDROID_AVD_HOME",
    },
    sysPath: {
      name: "配置系统 Path 环境变量",
      hint: "%JAVA_HOME%\\bin；platform-tools；emulator；scrcpy；pnpm\\globalBinDir",
    },
  },

  // ---- 部署日志（宿主只回 key + 参数） ----
  log: {
    cancelRequested: "🔴 正在取消部署操作…",
    adminWarn: "⚠️ 警告：程序当前未以管理员权限运行！",
    adminNeed: "部分操作（如设置系统环境变量）需要管理员权限才能成功执行。",
    adminAdvice: "建议：关闭程序，右键点击程序图标，选择「以管理员身份运行」。",
    rootDirInvalid: "❌ 错误：根目录 '{rootDir}' 不合法！",
    rootDirMissing: "❌ 错误：根目录 '{rootDir}' 不存在！",
    rootDirMissingHint: "请确保指定的磁盘已存在并且程序有权限访问。",
    start: "🚀 开始环境部署…",
    rootDir: "📁 部署根目录：{rootDir}",
    canceled: "⏹️ 部署操作已被用户取消。",
    stepSkipped: "⏭️ 跳过：{step}",
    stepRunning: "🔄 正在执行：{step}…",
    stepException: "❌ 步骤「{step}」发生异常：{detail}",
    stepFailed: "❌ 步骤「{step}」执行失败。",
    abortAfterError: "⚠️ 部署过程中出现错误，已停止执行后续步骤。",
    stepSuccess: "✅ 步骤「{step}」执行成功。",
    doneTitle: "🎉 环境部署完成！",
    doneSummaryTitle: "📋 部署结果总结：",
    doneRoot: "- 根目录：{rootDir}",
    donePnpmDirs: "- 已创建 pnpm 和 npm 的相关目录",
    donePnpm: "- 已全局安装 pnpm",
    doneRegistry: "- 已配置淘宝源和目录路径",
    doneJava: "- 已设置 JAVA_HOME 和相关 Path 环境变量",
    doneAndroidEnv:
      "- 已设置 Android 相关环境变量：ANDROID_HOME、ANDROID_SDK_ROOT、ANDROID_SDK_HOME、ANDROID_AVD_HOME",
    doneHint: "💡 提示：环境变量设置需要重新启动命令行窗口才能生效。",
    canceledEnd: "⏹️ 部署已取消。",
    failedEnd: "❌ 部署失败。",
    dirCreated: "✅ 已创建目录：{path}",
    dirExists: "ℹ️ 目录已存在：{path}",
    dirPermissionDenied:
      "❌ 创建目录错误（权限不足）：{path}，请确保程序有足够权限访问该目录。",
    dirError: "❌ 创建目录错误：{detail}",
    envSet: "✅ 环境变量 '{name}' 已成功设置为 '{value}'",
    envSetFailed: "❌ 环境变量 '{name}' 设置失败",
    envError: "❌ 设置环境变量错误：{detail}",
    pathExists: "✅ 路径 '{path}' 已存在于系统 Path 环境变量中",
    pathAdded: "✅ 路径 '{path}' 已成功添加到系统 Path 环境变量",
    pathAddFailed: "❌ 路径 '{path}' 添加失败",
    pathError: "❌ 添加到 Path 错误：{detail}",
    warnNeedAdminEnv: "⚠️ 警告：设置系统环境变量需要管理员权限！",
    warnNeedAdminPath: "⚠️ 警告：修改系统 Path 需要管理员权限！",
    warnNeedAdminHint: "请以管理员身份重新运行程序以完成设置。",
    commandErrorLine: "错误：{detail}",
    commandError: "执行命令错误：{detail}",
  },

  // ---- 宿主失败 ----
  errors: {
    busy: "已有正在进行的部署任务",
  },
} as const;

const en: PageMessages<typeof zh> = {
  rootDirLabel: "Deployment root directory",
  admin: "Administrator",
  nonAdmin: "Not elevated",
  startDeploy: "Start deployment",

  notAdminTitle: "Not running as administrator",
  notAdminDesc:
    "Setting system environment variables and the system Path requires administrator rights. Close the app, run it as administrator, then deploy.",

  progressReady: "Ready",
  progressPreparing: "Preparing…",
  progressRunning: "Deploying…",
  progressFailed: "Deployment failed",
  progressDone: "Deployment completed",
  stepNotStarted: "Not started",
  currentStep: "Current step: {step}",

  stepsTitle: "Deployment steps (tick them freely):",
  stepsSummary:
    "{total} steps in total, {selected} selected · registry {registry}",
  statusRunning: "Running",
  statusDone: "Done",
  statusFailed: "Failed",
  statusWaiting: "Waiting",
  warnText:
    "⚠️ The deployment writes system-level environment variables and the system Path, which cannot be undone. Confirm before running it. A new command prompt is required afterwards for the changes to take effect.",

  logEmpty: "The deployment log will show up here.",

  noHost:
    "There is no host bridge in this environment, so environment deployment is unavailable",
  needRootDir: "Please pick a deployment root directory",
  needStep: "Please tick at least one deployment step",
  adminLogWarn: "⚠️ Warning: the app is not running with administrator rights!",
  adminLogNeed:
    "Some operations (such as setting system environment variables) only succeed with administrator rights.",
  adminLogAdvice:
    "Suggestion: close the app, right-click its icon and choose Run as administrator.",
  adminConfirmTitle: "Permission notice",
  adminConfirmBody:
    "The app is not running with administrator rights, so setting environment variables may fail.\nContinue with the deployment?",
  adminConfirmOk: "Continue",
  adminConfirmCancel: "Cancel",
  canceledLog: "❌ The deployment was canceled by the user.",
  cancelRequested: "Cancellation requested…",
  doneCanceled: "Deployment canceled",
  deployError: "An error occurred during the deployment: {msg}",
  doneSuccess:
    "The environment deployment finished!\n\nNote: the environment variables only take effect after you open a new command prompt.",

  progressStep: "Running: {step} ({index}/{total})",

  steps: {
    createDirs: {
      name: "Create directory structure",
      hint: "Create the pnpm / npm store, global, cache and related folders under the root",
    },
    installPnpm: {
      name: "Install pnpm globally",
      hint: "cmd.exe /c npm i -g pnpm",
    },
    setRegistry: {
      name: "Set the npm/pnpm registry",
      hint: "pnpm/npm config set registry http://registry.npm.taobao.org",
    },
    configDirs: {
      name: "Configure npm/pnpm global directories",
      hint: "pnpm store-dir / global-dir / state-dir / cache-dir; npm prefix / cache",
    },
    javaHome: {
      name: "Set the JAVA_HOME environment variable",
      hint: "JAVA_HOME = [Root]\\Android\\Java\\jdk-17",
    },
    androidEnv: {
      name: "Set Android environment variables",
      hint: "ANDROID_HOME / ANDROID_SDK_ROOT / ANDROID_SDK_HOME / ANDROID_AVD_HOME",
    },
    sysPath: {
      name: "Configure the system Path variable",
      hint: "%JAVA_HOME%\\bin; platform-tools; emulator; scrcpy; pnpm\\globalBinDir",
    },
  },

  log: {
    cancelRequested: "🔴 Cancelling the deployment…",
    adminWarn: "⚠️ Warning: the app is not running with administrator rights!",
    adminNeed:
      "Some operations (such as setting system environment variables) only succeed with administrator rights.",
    adminAdvice:
      "Suggestion: close the app, right-click its icon and choose Run as administrator.",
    rootDirInvalid:
      "❌ Error: the root directory '{rootDir}' is not a valid absolute path!",
    rootDirMissing: "❌ Error: the root directory '{rootDir}' does not exist!",
    rootDirMissingHint: "Make sure the drive exists and the app can access it.",
    start: "🚀 Starting the environment deployment…",
    rootDir: "📁 Deployment root: {rootDir}",
    canceled: "⏹️ The deployment was canceled by the user.",
    stepSkipped: "⏭️ Skipped: {step}",
    stepRunning: "🔄 Running: {step}…",
    stepException: '❌ Step "{step}" failed with an exception: {detail}',
    stepFailed: '❌ Step "{step}" failed.',
    abortAfterError:
      "⚠️ The deployment hit an error and stopped running further steps.",
    stepSuccess: '✅ Step "{step}" finished successfully.',
    doneTitle: "🎉 The environment deployment finished!",
    doneSummaryTitle: "📋 Deployment summary:",
    doneRoot: "- Root directory: {rootDir}",
    donePnpmDirs: "- Created the pnpm and npm directories",
    donePnpm: "- Installed pnpm globally",
    doneRegistry: "- Configured the registry and directory paths",
    doneJava: "- Set JAVA_HOME and the related Path entries",
    doneAndroidEnv:
      "- Set the Android environment variables: ANDROID_HOME, ANDROID_SDK_ROOT, ANDROID_SDK_HOME, ANDROID_AVD_HOME",
    doneHint:
      "💡 Note: the environment variables only take effect after you open a new command prompt.",
    canceledEnd: "⏹️ The deployment was canceled.",
    failedEnd: "❌ The deployment failed.",
    dirCreated: "✅ Created directory: {path}",
    dirExists: "ℹ️ Directory already exists: {path}",
    dirPermissionDenied:
      "❌ Failed to create the directory (access denied): {path}. Make sure the app has permission to access it.",
    dirError: "❌ Failed to create the directory: {detail}",
    envSet: "✅ Environment variable '{name}' was set to '{value}'",
    envSetFailed: "❌ Failed to set the environment variable '{name}'",
    envError: "❌ Failed to set the environment variable: {detail}",
    pathExists: "✅ The path '{path}' is already in the system Path variable",
    pathAdded: "✅ The path '{path}' was added to the system Path variable",
    pathAddFailed: "❌ Failed to add the path '{path}'",
    pathError: "❌ Failed to add the path: {detail}",
    warnNeedAdminEnv:
      "⚠️ Warning: setting system environment variables requires administrator rights!",
    warnNeedAdminPath:
      "⚠️ Warning: modifying the system Path requires administrator rights!",
    warnNeedAdminHint: "Run the app as administrator to finish the setup.",
    commandErrorLine: "Error: {detail}",
    commandError: "Failed to run the command: {detail}",
  },

  errors: {
    busy: "A deployment is already running",
  },
};

export default { zh, en };

