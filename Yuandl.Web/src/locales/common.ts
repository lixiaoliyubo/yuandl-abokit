/**
 * 跨页面共享词条（中文 / English 成对）。
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 *
 * 命名空间：`common` —— 不属于任何单一页面、被多个页面共用的文案。
 * 目前只有宿主桥接的错误消息（`src/api/bridge.ts` 抛出的，被 100+ 文件消费）。
 */

import type { PageMessages } from './catalog-types/types'

const zh = {
  host: {
    /** 宿主桥接不可用（未指定域） */
    unavailable: "宿主桥接不可用：当前不在 WebView2 宿主中，或宿主对象尚未注册",
    /** 宿主域不可用：{domain} */
    domainUnavailable: "宿主域 '{domain}' 不可用：当前不在 WebView2 宿主中，或该域尚未注册",
    /** 宿主调用超时：{method}（{ms}ms） */
    timeout: "宿主调用超时：{method}（{ms}ms）",
    /** 宿主域上不存在该方法：{domain} {method} */
    methodMissing: "宿主域 '{domain}' 上不存在方法 '{method}'（方法名大小写敏感，需与 C# 完全一致）",
    /** 宿主调用失败（带错误码）：{code} {message} */
    callFailedWithCode: "宿主调用失败（{code}）：{message}",
    /** 宿主调用失败：{message} */
    callFailed: "宿主调用失败：{message}",
    /** 宿主返回值不是合法 JSON：{method} {raw} */
    invalidJson: "{method} 的返回值不是合法 JSON：{raw}",
    /** 宿主返回值不符合约定：{method} */
    badResult: "{method} 的返回值不符合 BridgeResult 约定",
    /** 宿主方法调用失败（宿主未给消息）：{method} */
    methodCallFailed: "{method} 调用失败",
  },
  /**
   * 宿主数据层错误（`src/api/appData.ts` 的 `describeDataError`）。
   * 🔴 被多个页面共用 —— 各页的「动作名」由调用方传入 `action`。
   */
  dataError: {
    /** 数据库未配置：{msg} */
    dbNotConfigured: "数据库未配置 —— {msg}",
    /** 数据表未登记：{msg} */
    unknownTable: "数据表未登记 —— {msg}",
    /** {action}失败：{msg} */
    actionFailed: "{action}失败：{msg}",
  },
  /**
   * 通用 UI 词条（被多个页面 / 组件共用）。
   */
  ui: {
    /**
     * 表格操作列的「更多」下拉按钮文案。
     *
     * 🔴 `RowActionMenu` 组件的默认文案 —— 组件内部兜底，
     *    避免每个调用方都要记得传 `label`（漏传就会在英文态留中文）。
     */
    rowActions: "操作",
    /** 表格操作列的列头 */
    colActions: "操作",
  },
  /**
   * 系统保留快捷键（宿主判定「不能占用电脑快捷键」的结果）。
   *
   * 🔴 概览页的卡片快捷键与键鼠录制页的启停热键**共用宿主那一份判定**，
   *    原因标识也必须共用一份文案 —— 各页各写一份必然漂移。
   * 🔴 宿主只回传**稳定标识**（如 `taskManager`），成品文案归词条：
   *    与「键名换算只有宿主一份实现」同一原则 —— 可枚举的清单放宿主，界面文案放 i18n。
   */
  shortcutReserved: {
    /** 通用兜底（宿主回传的标识查不到时用，避免把 key 路径糊到界面上） */
    fallback: "Windows 系统功能",
    /** 原因标识 → 说法 */
    reasons: {
      safeSequence: "安全序列（Ctrl+Alt+Del）",
      taskManager: "任务管理器",
      startMenu: "开始菜单",
      switchWindow: "窗口切换",
      cancelMenu: "取消菜单",
      closeWindow: "关闭窗口",
      taskView: "任务视图",
      inputMethod: "输入法切换",
      closeTab: "关闭标签页",
      browserReopenTab: "浏览器重开标签页",
      browserIncognito: "浏览器无痕窗口",
      browserSearch: "浏览器搜索栏",
      screenshot: "系统截图",
      openExplorer: "文件资源管理器",
      virtualDesktop: "虚拟桌面",
      notification: "通知中心",
      graphicsReset: "重置显卡驱动",
      projectMode: "投影模式",
      winShell: "Windows 系统功能",
      snapLayout: "窗口贴靠布局",
      help: "帮助",
    },
  },
} as const

const en: PageMessages<typeof zh> = {
  host: {
    unavailable: "The host bridge is unavailable: not running inside a WebView2 host, or the host object is not registered yet",
    domainUnavailable: "The host domain '{domain}' is unavailable: not running inside a WebView2 host, or that domain is not registered yet",
    timeout: "The host call timed out: {method} ({ms}ms)",
    methodMissing: "The host domain '{domain}' has no method '{method}' (method names are case-sensitive and must match C# exactly)",
    callFailedWithCode: "Host call failed ({code}): {message}",
    callFailed: "Host call failed: {message}",
    invalidJson: "The return value of {method} is not valid JSON: {raw}",
    badResult: "The return value of {method} does not follow the BridgeResult contract",
    methodCallFailed: "{method} call failed",
  },
  dataError: {
    dbNotConfigured: "The database is not configured — {msg}",
    unknownTable: "The data table is not registered — {msg}",
    actionFailed: "{action} failed: {msg}",
  },
  ui: {
    rowActions: "Actions",
    colActions: "Actions",
  },
  shortcutReserved: {
    fallback: "a Windows system feature",
    reasons: {
      safeSequence: "the secure attention sequence (Ctrl+Alt+Del)",
      taskManager: "Task Manager",
      startMenu: "the Start menu",
      switchWindow: "window switching",
      cancelMenu: "cancelling the active menu",
      closeWindow: "closing a window",
      taskView: "Task View",
      inputMethod: "switching the input method",
      closeTab: "closing a tab",
      browserReopenTab: "reopening the last browser tab",
      browserIncognito: "the browser incognito window",
      browserSearch: "the browser search bar",
      screenshot: "the system screenshot tool",
      openExplorer: "File Explorer",
      virtualDesktop: "creating a virtual desktop",
      notification: "the notification center",
      graphicsReset: "resetting the graphics driver",
      projectMode: "project mode",
      winShell: "a Windows system feature",
      snapLayout: "the snap layout",
      help: "the help key",
    },
  },
}

export default { zh, en }
