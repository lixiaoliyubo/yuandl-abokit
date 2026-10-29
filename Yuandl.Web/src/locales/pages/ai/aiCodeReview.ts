/**
 * aiCodeReview 词条 —— AI 代码审查页。
 */
import type { PageMessages } from '../../catalog-types/types'

const zh = {
  title: 'AI 代码审查',
  subtitle: '粘贴 diff 或整段代码，按严重级别给出问题、原因与可直接替换的补丁；只读不改文件',
  codeLabel: '待审查的代码 / diff',
  codePlaceholder: '粘贴 git diff 或一段完整代码…',
  languageLabel: '语言',
  languageAuto: '自动识别',
  contextLabel: '相关上下文（可选）',
  contextPlaceholder: '调用方、类型定义、报错信息等，帮助模型判断上下文',
  issuesTitle: '问题清单',
  noIssues: '没有发现需要修改的问题',
  summaryLabel: '结论',
  positives: '做得好的地方',
  nextSteps: '后续建议',
  patchLabel: '补丁',
  copyPatch: '复制补丁',
  locationLabel: '位置',
  detailLabel: '原因',
  suggestionLabel: '建议',
}

const en: PageMessages<typeof zh> = {
  title: 'AI Code Review',
  subtitle: 'Paste a diff or a whole file to get issues by severity with causes and drop-in patches; read-only',
  codeLabel: 'Code / diff to review',
  codePlaceholder: 'Paste a git diff or a complete file…',
  languageLabel: 'Language',
  languageAuto: 'Auto detect',
  contextLabel: 'Extra context (optional)',
  contextPlaceholder: 'Callers, type definitions, error messages — anything that helps the model',
  issuesTitle: 'Issues',
  noIssues: 'No issues found',
  summaryLabel: 'Summary',
  positives: 'What is done well',
  nextSteps: 'Suggested next steps',
  patchLabel: 'Patch',
  copyPatch: 'Copy patch',
  locationLabel: 'Location',
  detailLabel: 'Why',
  suggestionLabel: 'Suggestion',
}

export default { zh, en }
