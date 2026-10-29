/**
 * aiRegex 词条 —— AI 正则生成页。
 */
import type { PageMessages } from '../../catalog-types/types'

const zh = {
  title: 'AI 正则生成',
  subtitle: '用一句话描述需求，生成正则 + 逐段解释 + 应匹配 / 不应匹配的用例，并在本页直接验一遍',
  requirementLabel: '需求描述',
  requirementPlaceholder: '例如：匹配 11 位中国大陆手机号，允许前面带 +86 或 86',
  sampleLabel: '示例文本（可选）',
  samplePlaceholder: '贴几行真实数据，帮助模型贴合实际格式',
  patternLabel: '正则',
  flagsLabel: '标志位',
  flavorLabel: '语法流派',
  explanationTitle: '逐段解释',
  partCol: '片段',
  meaningCol: '含义',
  casesTitle: '用例',
  caseInput: '输入',
  caseExpect: '期望',
  caseActual: '实际',
  casePass: '通过',
  caseFail: '不符',
  caseMatch: '匹配',
  caseNoMatch: '不匹配',
  caveatsTitle: '注意',
  copyPattern: '复制正则',
  openTester: '在正则测试页打开',
  invalidPattern: '生成的正则无法编译，请在测试页手工调整',
  noPattern: '模型没有给出可用的正则',
}

const en: PageMessages<typeof zh> = {
  title: 'AI Regex Builder',
  subtitle: 'Describe what to match; get a pattern, a walkthrough, and match / non-match cases verified right here',
  requirementLabel: 'Requirement',
  requirementPlaceholder: 'e.g. match an 11-digit CN mobile number, optionally prefixed with +86 or 86',
  sampleLabel: 'Sample text (optional)',
  samplePlaceholder: 'Paste a few real lines so the model matches your actual format',
  patternLabel: 'Pattern',
  flagsLabel: 'Flags',
  flavorLabel: 'Flavor',
  explanationTitle: 'Walkthrough',
  partCol: 'Part',
  meaningCol: 'Meaning',
  casesTitle: 'Cases',
  caseInput: 'Input',
  caseExpect: 'Expected',
  caseActual: 'Actual',
  casePass: 'ok',
  caseFail: 'mismatch',
  caseMatch: 'match',
  caseNoMatch: 'no match',
  caveatsTitle: 'Caveats',
  copyPattern: 'Copy pattern',
  openTester: 'Open in Regex Tester',
  invalidPattern: 'The generated pattern does not compile; adjust it in the tester',
  noPattern: 'The model did not return a usable pattern',
}

export default { zh, en }
