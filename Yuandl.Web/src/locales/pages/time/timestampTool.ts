/**
 * timestampTool 页的词条（中文 / English 成对）。
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 */

import type { PageMessages } from "../../catalog-types/types";

const zh = {
  invalidValue: "无效值",
  timezone: "时区",
  offset: "偏移量",
  utcTicks: "UTC 时间戳",
  localDateTime: "当地日期和时间",
  utcDateTime: "世界标准时间（UTC）",
  timestamp: "时间戳",
  now: "当前时间",
  paste: "粘贴",
  copy: "复制",
  unixPlaceholder: "Unix 时间戳（秒）",
  bridgeUnavailable: "原生桥接不可用（需在宿主内运行）",
  year: "年",
  month: "月",
  day: "日",
  hour: "小时（24 小时制）",
  minute: "分",
  second: "秒",
  copied: "复制成功",
  notANumber: "剪贴板内容不是有效数字",
  convertFailed: "转换失败：{msg}",
  copyFailed: "复制失败：{msg}",
  pasteFailed: "粘贴失败：{msg}",
  tzLoadFailed: "加载时区失败：{msg}",
  /** 夏令时状态（宿主只回受控标识 ambiguous / daylight / supported / none） */
  dst: {
    ambiguous: "夏令时模糊时间",
    daylight: "夏令时",
    supported: "实行夏令时",
    none: "未实行夏令时",
  },
} as const;

const en: PageMessages<typeof zh> = {
  invalidValue: "Invalid value",
  timezone: "Time zone",
  offset: "Offset",
  utcTicks: "UTC timestamp",
  localDateTime: "Local date and time",
  utcDateTime: "Coordinated Universal Time (UTC)",
  timestamp: "Timestamp",
  now: "Now",
  paste: "Paste",
  copy: "Copy",
  unixPlaceholder: "Unix timestamp (seconds)",
  bridgeUnavailable:
    "The native bridge is unavailable (must run inside the host)",
  year: "Year",
  month: "Month",
  day: "Day",
  hour: "Hour (24-hour)",
  minute: "Minute",
  second: "Second",
  copied: "Copied",
  notANumber: "The clipboard content is not a valid number",
  convertFailed: "Conversion failed: {msg}",
  copyFailed: "Copy failed: {msg}",
  pasteFailed: "Paste failed: {msg}",
  tzLoadFailed: "Failed to load the time zone: {msg}",
  dst: {
    ambiguous: "Ambiguous daylight-saving time",
    daylight: "Daylight saving time",
    supported: "Observes daylight saving time",
    none: "Does not observe daylight saving time",
  },
};

export default { zh, en };

