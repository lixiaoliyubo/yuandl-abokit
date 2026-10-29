/**
 * aiDiagnose 词条 —— AI 报错诊断页。
 */
import type { PageMessages } from '../../catalog-types/types'

const zh = {
  title: 'AI 报错诊断',
  subtitle: '贴异常栈与相关代码，按概率给出根因候选、验证步骤与修复示例；可继续追问',
  errorLabel: '异常栈 / 错误日志',
  errorPlaceholder: '粘贴完整堆栈（第一行通常是异常类型与消息，最有价值）…',
  contextLabel: '相关代码 / 日志（可选）',
  contextPlaceholder: '出错的那段代码、上下文日志、依赖版本…',
  summaryLabel: '判断',
  causesTitle: '根因候选',
  reasonLabel: '依据',
  verifyLabel: '怎么验证',
  fixLabel: '怎么修',
  nextSteps: '排查步骤',
  patchLabel: '修复示例',
  copyPatch: '复制',
  followUpLabel: '继续追问',
  followUpPlaceholder: '例如：如果我没有权限改索引，还有别的办法吗？',
  ask: '追问',
  qaTitle: '追问记录',
  noCauses: '模型没有给出根因候选，可换个说法再问一次',
  probability: '可能性',
}

const en: PageMessages<typeof zh> = {
  title: 'AI Error Diagnosis',
  subtitle: 'Paste a stack trace with related code to get ranked root causes, verification steps and fixes; ask follow-ups',
  errorLabel: 'Stack trace / error log',
  errorPlaceholder: 'Paste the full trace (the first line with type and message matters most)…',
  contextLabel: 'Related code / logs (optional)',
  contextPlaceholder: 'The failing snippet, surrounding logs, dependency versions…',
  summaryLabel: 'Assessment',
  causesTitle: 'Root causes',
  reasonLabel: 'Evidence',
  verifyLabel: 'How to verify',
  fixLabel: 'How to fix',
  nextSteps: 'Investigation steps',
  patchLabel: 'Fix example',
  copyPatch: 'Copy',
  followUpLabel: 'Follow-up',
  followUpPlaceholder: 'e.g. what if I cannot change the index?',
  ask: 'Ask',
  qaTitle: 'Follow-up history',
  noCauses: 'No root cause returned; try rephrasing the question',
  probability: 'Likelihood',
}

export default { zh, en }
