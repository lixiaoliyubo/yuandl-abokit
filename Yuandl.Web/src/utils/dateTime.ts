/**
 * 统一时间戳格式化（本地时区）。
 * ---------------------------------------------------------------------------
 * 🔴 全站展示用时间戳统一 `yyyy-MM-dd HH:mm:ss`：不用 toLocaleString ——
 *    它受运行环境区域设置影响（zh-CN 出「2026/10/30 09:32:01」斜杠格式、
 *    某些环境带「上午/下午」），且与宿主侧表格（yyyy-MM-dd HH:mm:ss）不一致。
 *    手写补零与 CertificateView 的既有口径相同。
 */

/** 补零（0-99 足够，日期字段不会越界）。 */
function pad(n: number): string {
  return String(n).padStart(2, '0')
}

/** Date → `yyyy-MM-dd HH:mm:ss`；无法解析返回空串。 */
export function formatDateTimeFull(value: Date | string | number): string {
  const d = value instanceof Date ? value : new Date(value)
  if (Number.isNaN(d.getTime())) return ''
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())} ${pad(d.getHours())}:${pad(d.getMinutes())}:${pad(d.getSeconds())}`
}

/** Date → `HH:mm:ss`（日志/监视器行内时间戳用，无日期部分）。 */
export function formatTimeOnly(value: Date | string | number): string {
  const d = value instanceof Date ? value : new Date(value)
  if (Number.isNaN(d.getTime())) return ''
  return `${pad(d.getHours())}:${pad(d.getMinutes())}:${pad(d.getSeconds())}`
}
