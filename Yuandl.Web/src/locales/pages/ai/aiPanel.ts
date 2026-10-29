/**
 * aiPanel 词条 —— 5 个 AI 工具页共用的外壳文案。
 *
 * 🔴 严重级别（blocker / major / minor / nit / high / medium / low）也放这里：
 *    代码审查用前四个、SQL 与诊断用后三个，两套都从这一份取，避免三个页面各译一遍。
 */
import type { PageMessages } from '../../catalog-types/types'

const zh = {
  run: '生成',
  stop: '停止',
  result: '结果',
  generating: '生成中…',
  waiting: '正在等待模型返回…',
  emptyHint: '填好左侧输入后点「生成」，结果会显示在这里',
  modelPlaceholder: '选择模型',
  refreshModels: '刷新模型列表',
  modelsFailed: '获取模型列表失败：{msg}',
  copy: '复制',
  copied: '已复制',
  clear: '清空',
  parseFailed: '模型没有按约定结构返回，以下是原始输出',
  metaElapsed: '耗时 {sec}s',
  metaTruncated: '输入已截断至 24000 字',
  metaPromptChars: '输入 {chars} 字',
  errors: {
    notConfigured: 'AI 平台还没配置：请到「设置 → AI 平台」填好 API Key 再试',
    rateLimited: '请求过于频繁被平台限流，请稍后重试',
    contentTooLong: '输入太长，超出单次请求上限，请精简后重试',
    invalidPayload: '请求无效（输入或模型为空），请检查后重试',
    upstreamError: '调用 AI 平台失败，请检查网络与模型名后重试',
  },
  severity: {
    blocker: '阻断',
    major: '严重',
    minor: '一般',
    nit: '建议',
    high: '高',
    medium: '中',
    low: '低',
  },
}

const en: PageMessages<typeof zh> = {
  run: 'Generate',
  stop: 'Stop',
  result: 'Result',
  generating: 'Generating…',
  waiting: 'Waiting for the model…',
  emptyHint: 'Fill in the input on the left, then click Generate',
  modelPlaceholder: 'Select model',
  refreshModels: 'Refresh model list',
  modelsFailed: 'Failed to load models: {msg}',
  copy: 'Copy',
  copied: 'Copied',
  clear: 'Clear',
  parseFailed: 'The model did not return the agreed structure; raw output below',
  metaElapsed: 'took {sec}s',
  metaTruncated: 'Input truncated to 24000 chars',
  metaPromptChars: '{chars} chars sent',
  errors: {
    notConfigured: 'AI platform is not configured: set an API key in Settings → AI platform',
    rateLimited: 'Rate limited by the platform, please retry later',
    contentTooLong: 'Input is too long for a single request; please shorten it',
    invalidPayload: 'Invalid request (empty input or model); please check and retry',
    upstreamError: 'AI platform call failed; check network and model name',
  },
  severity: {
    blocker: 'Blocker',
    major: 'Major',
    minor: 'Minor',
    nit: 'Nit',
    high: 'High',
    medium: 'Medium',
    low: 'Low',
  },
}

export default { zh, en }
