/**
 * aiExplain 词条 —— AI 代码解释 / 注释生成页。
 */
import type { PageMessages } from '../../catalog-types/types'

const zh = {
  title: 'AI 代码解释 / 注释生成',
  subtitle: '贴一段代码：逐段中文解释、复杂度与风险提示，并补全可直接替换的中文注释版代码',
  codeLabel: '待解释的代码',
  codePlaceholder: '粘贴一段完整代码（含函数签名效果最好）…',
  languageLabel: '语言',
  languageAuto: '自动识别',
  contextLabel: '调用方上下文（可选）',
  contextPlaceholder: '这段代码被谁调用、数据从哪来，都会影响解释的准确度',
  summaryLabel: '这段代码在做什么',
  segmentsTitle: '逐段解释',
  complexityTitle: '复杂度',
  timeLabel: '时间',
  spaceLabel: '空间',
  risksTitle: '风险与边界',
  commentedTitle: '带中文注释的代码',
  copyCode: '复制代码',
  noComments: '模型没有返回注释版代码',
}

const en: PageMessages<typeof zh> = {
  title: 'AI Code Explainer',
  subtitle: 'Walk through the code, call out complexity and risks, and return a commented version you can drop in',
  codeLabel: 'Code to explain',
  codePlaceholder: 'Paste a complete snippet (including the signature works best)…',
  languageLabel: 'Language',
  languageAuto: 'Auto detect',
  contextLabel: 'Caller context (optional)',
  contextPlaceholder: 'Who calls this and where the data comes from both change the explanation',
  summaryLabel: 'What this code does',
  segmentsTitle: 'Segment by segment',
  complexityTitle: 'Complexity',
  timeLabel: 'Time',
  spaceLabel: 'Space',
  risksTitle: 'Risks & edge cases',
  commentedTitle: 'Commented code',
  copyCode: 'Copy code',
  noComments: 'The model returned no commented code',
}

export default { zh, en }
