/**
 * 持续监控面板（`src/components/net/PingMonitorPanel.vue`）的词条。
 * 中文 / English 成对。
 *
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 *
 * 命名空间：`pingMonitor` —— 挂在 `pages.pingMonitor.*`（Ping 页的 Tab 2）。
 */

import type { PageMessages } from '../catalog-types/types'

const zh = {
  /** 主机地址输入的标签 */
  hostLabel: '主机地址：',
  /** 采样间隔输入的标签 */
  intervalLabel: '间隔(秒)：',
  /** 开始监控按钮 */
  start: '开始监控',
  /** 停止按钮 */
  stop: '停止',
  /** 导出 CSV 按钮 */
  exportCsv: '导出 CSV',
  /** 统计卡：已测次数 */
  count: '已测次数',
  /** 统计卡：最小 */
  min: '最小',
  /** 统计卡：平均 */
  avg: '平均',
  /** 统计卡：最大 */
  max: '最大',
  /** 统计卡：丢包率 */
  loss: '丢包率',
  /** 图表标题（{count} = 实际显示的点数） */
  chartTitle: '延迟曲线（最近 {count} 个点）',
  /** 图表空态 */
  chartEmpty: '点击「开始监控」后实时绘制延迟曲线',
  /** CSV 里表示「本次未收到响应」的占位值 */
  csvLoss: '丢包',
  /** CSV 复制成功提示 */
  csvCopied: 'CSV 已复制到剪贴板（粘贴到文件另存即可）',
  /** CSV 导出失败 */
  csvFailed: '导出失败：{msg}',
  /** 任务注册名：关闭标签页前的确认框里展示 */
  taskMonitoring: '持续监控运行中',
} as const

const en: PageMessages<typeof zh> = {
  hostLabel: 'Host:',
  intervalLabel: 'Interval (s):',
  start: 'Start monitoring',
  stop: 'Stop',
  exportCsv: 'Export CSV',
  count: 'Samples',
  min: 'Min',
  avg: 'Average',
  max: 'Max',
  loss: 'Packet loss',
  chartTitle: 'Latency curve (last {count} points)',
  chartEmpty: 'The latency curve is drawn in real time after you click "Start monitoring"',
  csvLoss: 'loss',
  csvCopied: 'The CSV has been copied to the clipboard (paste it into a file and save it)',
  csvFailed: 'Export failed: {msg}',
  /** Task label shown in the close-confirmation dialog */
  taskMonitoring: 'Continuous monitoring is running',
}

export default { zh, en }
