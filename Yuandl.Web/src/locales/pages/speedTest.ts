/**
 * 网速测试面板（`src/components/net/SpeedTestPanel.vue`）的词条。
 * 中文 / English 成对。
 *
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 *
 * 命名空间：`speedTest` —— 挂在 `pages.speedTest.*`（Ping 页的 Tab 3）。
 */

import type { PageMessages } from '../catalog-types/types'

const zh = {
  /** 历史记录区标题（{max} = 最多保留的条数） */
  historyTitle: '历史记录（最多 {max} 条）',
  /** 清空历史按钮 */
  clear: '清空',
  /** 空态 */
  empty: '暂无测速记录',
  /** 表头：时间 */
  colTime: '时间',
  /** 表头：延迟 */
  colLatency: '延迟',
  /** 表头：下载 */
  colDownload: '下载',
  /** 表头：上传 */
  colUpload: '上传',
  /** 测速失败：{msg} */
  failed: '测速失败：{msg}',
  /** 阶段：测延迟中 */
  phaseLatency: '测延迟中…',
  /** 阶段：下载中 */
  phaseDownload: '下载中…',
  /** 阶段：上传中 */
  phaseUpload: '上传中…',
  /** 阶段：完成 */
  phaseDone: '测速完成',
  /** 圆盘提示：点击开始 */
  clickStart: '点击开始测速',
  /** 圆盘提示：点击重测 */
  clickRestart: '点击重新测速',
  /** 指标卡：延迟 */
  metricLatency: '延迟',
  /** 指标卡：抖动 */
  metricJitter: '抖动',
  /** 指标卡：下载 */
  metricDownload: '下载',
  /** 指标卡：上传 */
  metricUpload: '上传',
} as const

const en: PageMessages<typeof zh> = {
  historyTitle: 'History (up to {max} entries)',
  clear: 'Clear',
  empty: 'No speed test records yet',
  colTime: 'Time',
  colLatency: 'Latency',
  colDownload: 'Download',
  colUpload: 'Upload',
  failed: 'Speed test failed: {msg}',
  phaseLatency: 'Testing latency…',
  phaseDownload: 'Downloading…',
  phaseUpload: 'Uploading…',
  phaseDone: 'Speed test done',
  clickStart: 'Click to start',
  clickRestart: 'Click to run again',
  metricLatency: 'Latency',
  metricJitter: 'Jitter',
  metricDownload: 'Download',
  metricUpload: 'Upload',
}

export default { zh, en }
