/**
 * pomodoro 页的词条（中文 / English 成对）。
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 *
 * 结构说明：
 * - `phases.*` 是三个阶段的名称（专注 / 短休 / 长休）；
 * - 通知标题里的 emoji 属于**文案的一部分**，跟着语言走；
 * - 计时数值（秒数、轮数）是数据，不入词条。
 */

import type { PageMessages } from '../../catalog-types/types'

const zh = {
  phases: {
    work: "专注",
    short: "短休",
    long: "长休",
  },
  pause: "暂停",
  start: "开始",
  reset: "重置",
  roundsDone: "{count} 轮已完成",
  statSession: "本次会话专注",
  statToday: "今日完成",
  settingsTitle: "设置",
  unitMinutes: "分钟",
  labelWork: "专注",
  labelShort: "短休",
  labelLong: "长休",
  labelLongInterval: "长休间隔",
  unitFocusRounds: "个专注",
  optSound: "结束提示音",
  labelAlarm: "结束闹铃",
  labelAlarmDuration: "响铃时长",
  labelAlarmRepeat: "响铃次数",
  labelAlarmAt: "定时提醒",
  unitSeconds: "秒",
  unitTimes: "次",
  tip: "窗口最小化到别的页面时，标题栏会显示 (MM:SS) 倒计时；完成时响铃 + 弹出提醒。计时基于时间戳防休眠漂移",
  notifyLongBreak: "该长休了 🌿",
  notifyShortBreak: "该休息了 ☕",
  notifyFocusDone: "完成 {count} 个专注！休息 {minutes} 分钟",
  notifyFocusStart: "开始专注 🎯",
  notifyFocusStartMsg: "{minutes} 分钟专注开始",
  notifyAlarm: "定时提醒",
  notifyAlarmMsg: "到设定时间了",
  /** 任务注册名：关闭标签页前的确认框里展示 */
  taskTimer: "番茄计时进行中",
  documentTitle: "({time}) {phase} · 番茄计时器",
  /** 灵动岛番茄卡：第 N 个番茄（右上角元信息） */
  islandCount: "第 {count} 个番茄",
  /** 灵动岛番茄卡：阶段结束后的提示行 */
  islandNextBreak: "完成后休息 {minutes} 分钟",
} as const

const en: PageMessages<typeof zh> = {
  phases: {
    work: "Focus",
    short: "Short break",
    long: "Long break",
  },
  pause: "Pause",
  start: "Start",
  reset: "Reset",
  roundsDone: "{count} rounds completed",
  statSession: "Focus rounds this session",
  statToday: "Completed today",
  settingsTitle: "Settings",
  unitMinutes: "min",
  labelWork: "Focus",
  labelShort: "Short break",
  labelLong: "Long break",
  labelLongInterval: "Long break interval",
  unitFocusRounds: "focus rounds",
  optSound: "Sound on completion",
  labelAlarm: "End-of-phase alarm",
  labelAlarmDuration: "Alarm duration",
  labelAlarmRepeat: "Alarm repeats",
  labelAlarmAt: "Scheduled reminder",
  unitSeconds: "s",
  unitTimes: "times",
  tip: "When the window is minimized onto another page, the title bar shows the (MM:SS) countdown; a chime plays and a reminder pops up on completion. The timer is timestamp-based, so it does not drift when the machine sleeps",
  notifyLongBreak: "Time for a long break 🌿",
  notifyShortBreak: "Time for a break ☕",
  notifyFocusDone: "{count} focus round(s) done! Take a {minutes}-minute break",
  notifyFocusStart: "Back to focus 🎯",
  notifyFocusStartMsg: "A {minutes}-minute focus session starts",
  notifyAlarm: "Scheduled reminder",
  notifyAlarmMsg: "It is the time you scheduled",
  /** Task label shown in the close-confirmation dialog */
  taskTimer: "Pomodoro timer running",
  documentTitle: "({time}) {phase} · Pomodoro",
  /** Dynamic Island card: which pomodoro we are on */
  islandCount: "Pomodoro #{count}",
  /** Dynamic Island card: what happens after this phase */
  islandNextBreak: "Break for {minutes} minutes after this",
}

export default { zh, en }
